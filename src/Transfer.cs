// File transfer with the standard protocols XMODEM (128 bytes, 1K, checksum and CRC-16) and YMODEM, and raw sending.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace SastryLabs
{
    enum Protocol { Xmodem, Ymodem, Raw }

    /// <summary>Ends a transfer. Tell: the other side does not know it yet.</summary>
    class TransferError : Exception
    {
        public readonly bool Tell;
        public TransferError(string message, bool tell = true) : base(message) { Tell = tell; }
    }

    /// <summary>One file transfer. Runs in the thread of the port; the window only reads the progress and sets Cancel.</summary>
    class Transfer
    {
        const byte Soh = 1, Stx = 2, Eot = 4, Ack = 6, Nak = 0x15, Can = 0x18, Pad = 0x1A, C = (byte)'C';
        const int Tries = 10;

        public Protocol Protocol;
        public bool OneK, Receive;
        public string Path;                             // the file to send, or the folder for received files
        public volatile bool Cancel;
        public int Second = 1000;                       // ms; the tests use shorter seconds

        // progress
        public string Name = "";
        public long Done, Total = -1;                   // bytes; -1: not known
        public int Blocks, Repeats;
        public readonly Stopwatch Clock = new Stopwatch();      // runs from the first block
        public readonly List<string> Saved = new List<string>();

        IPort port;
        Func<bool> closing;
        Action<byte[]> text;
        Action changed;
        readonly Queue<byte> inbox = new Queue<byte>();
        bool crc = true;

        /// <summary>Text gets what the device says before the transfer starts. Throws TransferError, or PortError if the port is gone.</summary>
        public void Run(IPort port, Func<bool> closing, Action<byte[]> text, Action changed)
        {
            this.port = port; this.closing = closing; this.text = text; this.changed = changed;
            try
            {
                if (Receive) ReceiveFiles();
                else SendFile();
                Clock.Stop();
            }
            catch (TransferError e)
            {
                Clock.Stop();
                if (e.Tell && Protocol != Protocol.Raw)
                    try { port.Write(new[] { Can, Can, Can, Can, Can }, 0, 5); }
                    catch (TimeoutException) { }
                throw;
            }
        }

        // ---- the wire
        void Stopped()
        {
            if (Cancel || closing()) throw new TransferError("Cancelled");
        }

        /// <summary>The next byte, or -1 after the time.</summary>
        int Get(int ms)
        {
            var clock = Stopwatch.StartNew();
            while (inbox.Count == 0)
            {
                Stopped();
                foreach (byte b in port.Read()) inbox.Enqueue(b);
                if (inbox.Count == 0 && clock.ElapsedMilliseconds >= ms) return -1;
            }
            return inbox.Dequeue();
        }

        void Put(params byte[] data)
        {
            try
            {
                for (int i = 0; i < data.Length; i += Link.Chunk) port.Write(data, i, Math.Min(Link.Chunk, data.Length - i));
            }
            catch (TimeoutException) { throw new TransferError("The device is not accepting data", false); }
        }

        /// <summary>Forgets what has arrived, until the line is quiet for the time.</summary>
        void Drain(int ms)
        {
            inbox.Clear();
            var clock = Stopwatch.StartNew();
            do
            {
                Stopped();
                if (port.Read().Length > 0) clock.Restart();
            }
            while (clock.ElapsedMilliseconds < ms);
        }

        static T Disk<T>(Func<T> action)
        {
            try { return action(); }
            catch (Exception e)
            {
                if (!Core.IsFileError(e)) throw;
                throw new TransferError(e.Message);
            }
        }

        public static ushort Crc16(byte[] data, int from, int count)
        {
            int c = 0;
            for (int i = from; i < from + count; i++)
            {
                c ^= data[i] << 8;
                for (int bit = 0; bit < 8; bit++) c = (c & 0x8000) != 0 ? c << 1 ^ 0x1021 : c << 1;
                c &= 0xFFFF;
            }
            return (ushort)c;
        }

        static byte Sum(byte[] data, int from, int count)
        {
            int s = 0;
            for (int i = from; i < from + count; i++) s += data[i];
            return (byte)s;
        }

        // ---- sending
        void SendFile()
        {
            using (FileStream file = Disk(() => new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
            {
                Name = System.IO.Path.GetFileName(Path);
                Total = file.Length;
                if (Protocol == Protocol.Raw) { SendRaw(file); return; }
                WaitForStart();
                Clock.Start();
                if (Protocol == Protocol.Ymodem)
                {
                    SendBlock(0, Header(Name, Total, File.GetLastWriteTimeUtc(Path)));
                    if (!Asked(60)) throw new TransferError("The device did not ask for the data");
                }
                int number = 1;
                while (true)
                {
                    // 1K needs the CRC. The end goes in a small block if it fits, so that less is filled up.
                    byte[] data = new byte[OneK && crc && Total - Done > 128 ? 1024 : 128];
                    int n = 0, got;
                    while (n < data.Length && (got = Disk(() => file.Read(data, n, data.Length - n))) > 0) n += got;
                    if (n == 0) break;
                    for (int i = n; i < data.Length; i++) data[i] = Pad;
                    SendBlock(number++, data);
                    Blocks++;
                    Done += n;
                    changed();
                }
                Reliably(new[] { Eot }, 0);
                if (Protocol == Protocol.Ymodem && Asked(10))       // no more files. All data has arrived, so a problem here does not matter
                    try { SendBlock(0, new byte[128]); }
                    catch (TransferError) { }
            }
        }

        void SendRaw(FileStream file)
        {
            var data = new byte[Link.Chunk];
            int n;
            Clock.Start();
            while ((n = Disk(() => file.Read(data, 0, data.Length))) > 0)
            {
                Stopped();
                try { port.Write(data, 0, n); }
                catch (TimeoutException) { throw new TransferError("The device is not accepting data"); }
                Done += n;
                Blocks++;
                changed();
                byte[] said = port.Read();
                if (said.Length > 0) text(said);
            }
        }

        /// <summary>Waits until the receiver asks: C for blocks with a CRC, NAK for a checksum.
        /// Only counts if it stands alone, because a C can also be part of a text.</summary>
        void WaitForStart()
        {
            var clock = Stopwatch.StartNew();
            byte[] ask = null;
            bool quiet = true;
            while (clock.ElapsedMilliseconds < 60L * Second)
            {
                Stopped();
                byte[] d = port.Read();
                if (d.Length == 0)
                {
                    if (ask != null) { crc = ask[ask.Length - 1] == C; return; }
                    quiet = true;
                    continue;
                }
                if ((quiet || ask != null) && Array.TrueForAll(d, b => b == C || b == Nak)) ask = d;
                else
                {
                    if (quiet && d.Length > 1 && Array.TrueForAll(d, b => b == Can)) throw new TransferError("The device cancelled", false);
                    if (ask != null) text(ask);
                    ask = null;
                    text(d);
                }
                quiet = false;
            }
            throw new TransferError("The device did not ask for the file within 60 s. Is it waiting for " + (Protocol == Protocol.Ymodem ? "YMODEM" : "XMODEM") + "?", false);
        }

        /// <summary>In YMODEM the receiver asks again after the header and after each file.</summary>
        bool Asked(int seconds)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < (long)seconds * Second)
            {
                int b = Get(Second);
                if (b == C || b == Nak) { crc = b == C; return true; }
                if (b == Can) Cancelled();
            }
            return false;
        }

        /// <summary>One CAN can be noise on the line, two are meant.</summary>
        void Cancelled()
        {
            if (Get(Second) == Can) throw new TransferError("The device cancelled", false);
        }

        public static byte[] Header(string name, long size, DateTime changedUtc)
        {
            long time = Math.Max(0, (long)(changedUtc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds);
            byte[] n = new UTF8Encoding(false).GetBytes(name), rest = Encoding.ASCII.GetBytes(size.ToString(CultureInfo.InvariantCulture) + " " + Convert.ToString(time, 8));
            int length = n.Length + 1 + rest.Length + 1;
            if (length > 1024) throw new TransferError("The file name is too long");
            var data = new byte[length > 128 ? 1024 : 128];
            n.CopyTo(data, 0);
            rest.CopyTo(data, n.Length + 1);
            return data;
        }

        void SendBlock(int number, byte[] data)
        {
            var b = new byte[3 + data.Length + (crc ? 2 : 1)];
            b[0] = data.Length == 1024 ? Stx : Soh;
            b[1] = (byte)number;
            b[2] = (byte)~number;
            data.CopyTo(b, 3);
            if (crc)
            {
                ushort c = Crc16(data, 0, data.Length);
                b[b.Length - 2] = (byte)(c >> 8);
                b[b.Length - 1] = (byte)c;
            }
            else b[b.Length - 1] = Sum(data, 0, data.Length);
            Reliably(b, Blocks == 0 ? 1 : 0);
        }

        /// <summary>Sends until the receiver confirms it.</summary>
        void Reliably(byte[] b, int drain)
        {
            for (int i = 0; i < Tries; i++)
            {
                Stopped();
                if (i > 0) { Repeats++; changed(); }
                if (i > 0 || drain > 0) Drain(0);           // for example more than one C at the start
                Put(b);
                var clock = Stopwatch.StartNew();
                while (true)
                {
                    int left = (int)(10L * Second - clock.ElapsedMilliseconds), r = left <= 0 ? -1 : Get(left);
                    if (r == Ack) return;
                    if (r == Can) Cancelled();
                    if (r == Nak || r == -1) break;
                }
            }
            throw new TransferError("The device did not confirm a block after " + Tries + " tries");
        }

        // ---- receiving
        int want;                   // the number of the next block
        bool started;

        void ReceiveFiles()
        {
            Disk(() => Directory.CreateDirectory(Path));
            if (Protocol == Protocol.Xmodem)
            {
                ReceiveFile("received_" + DateTime.Now.ToString("dd-MM-yyyy_HH-mm-ss", CultureInfo.InvariantCulture) + ".bin");
                return;
            }
            while (true)
            {
                want = 0; started = false;
                byte[] h = Block(true);
                if (h == null) continue;                    // the end of the last file, sent again
                if (h[0] == 0) return;                      // an empty name: no more files
                int end = Array.IndexOf(h, (byte)0);
                if (end < 0) throw new TransferError("The file name is damaged");
                string[] rest = Encoding.ASCII.GetString(h, end + 1, h.Length - end - 1).Split('\0')[0].Split(' ');
                long size;
                Total = long.TryParse(rest[0], NumberStyles.None, CultureInfo.InvariantCulture, out size) ? size : -1;
                Done = 0; Blocks = 0;
                ReceiveFile(SafeName(Encoding.UTF8.GetString(h, 0, end)));
            }
        }

        /// <summary>The name comes from the device: it must not lead to another folder.</summary>
        public static string SafeName(string name)
        {
            name = name.Substring(name.LastIndexOfAny(new[] { '/', '\\' }) + 1);
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim(' ', '.');
            if (name.Length > 150) name = name.Substring(name.Length - 150);
            string stem = name.Split('.')[0].Trim().ToUpperInvariant();
            bool device = stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" || stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]);
            return name == "" ? "received.bin" : device ? "_" + name : name;
        }

        void ReceiveFile(string name)
        {
            Name = name;
            string part = System.IO.Path.Combine(Path, name + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".part");
            bool complete = false;
            try
            {
                using (FileStream file = Disk(() => new FileStream(part, FileMode.CreateNew)))
                {
                    want = 1; started = false;
                    byte[] data;
                    while ((data = Block(Blocks == 0)) != null)
                    {
                        int n = Total < 0 ? data.Length : (int)Math.Min(data.Length, Total - Done);     // YMODEM knows the size, so the filling goes
                        Disk(() => { file.Write(data, 0, n); return 0; });
                        Done += n;
                        Blocks++;
                        changed();
                    }
                    Disk(() => { file.Flush(); return 0; });
                }
                if (Total >= 0 && Done < Total) throw new TransferError("The file is not complete: " + Done + " of " + Total + " bytes", false);
                Disk(() =>
                {
                    string to = System.IO.Path.Combine(Path, name), stem = System.IO.Path.GetFileNameWithoutExtension(name), ending = System.IO.Path.GetExtension(name);
                    for (int i = 2; File.Exists(to); i++) to = System.IO.Path.Combine(Path, stem + "_" + i + ending);
                    File.Move(part, to);
                    Saved.Add(to);
                    return 0;
                });
                complete = true;
            }
            finally
            {
                if (!complete)
                    try { File.Delete(part); }
                    catch (Exception e) { if (!Core.IsFileError(e)) throw; }
            }
        }

        /// <summary>The next good block, already confirmed, or null at the end of the file.</summary>
        byte[] Block(bool ask)
        {
            int bad = 0, asked = 0;
            if (ask) { crc = true; Put(C); }
            while (true)
            {
                int h = Get((started ? 10 : 3) * Second);
                if (h == Eot) { Put(Ack); return null; }
                if (h == Can) { Cancelled(); continue; }
                if (h == -1)
                {
                    if (started) { Again(ref bad); continue; }
                    if (++asked >= 20) throw new TransferError("The device did not send anything within 60 s", false);
                    crc = Protocol == Protocol.Ymodem || asked < 4;         // an old XMODEM sender only knows the checksum
                    Put(crc ? C : Nak);
                    continue;
                }
                if (h != Soh && h != Stx)
                {
                    if (!started && !Clock.IsRunning) text(new[] { (byte)h });
                    continue;
                }
                var b = new byte[2 + (h == Stx ? 1024 : 128) + (crc ? 2 : 1)];
                int n = 0, got;
                while (n < b.Length && (got = Get(Second)) >= 0) b[n++] = (byte)got;
                int size = b.Length - (crc ? 4 : 3);
                bool ok = n == b.Length && b[0] + b[1] == 255 &&
                          (crc ? Crc16(b, 2, size) == (b[n - 2] << 8 | b[n - 1]) : Sum(b, 2, size) == b[n - 1]);
                if (!ok) { Drain(Second / 5); Again(ref bad); continue; }
                if (!Clock.IsRunning) Clock.Start();
                if (b[0] == (byte)(want - 1) && (Blocks > 0 || Protocol == Protocol.Ymodem && want == 1))
                {
                    Put(Ack);                               // our confirmation got lost
                    if (Blocks == 0) Put(C);
                    continue;
                }
                if (b[0] != (byte)want) throw new TransferError("A block is missing");
                started = true;
                want++;
                Put(Ack);
                var data = new byte[size];
                Array.Copy(b, 2, data, 0, size);
                return data;
            }
        }

        void Again(ref int bad)
        {
            Repeats++;
            changed();
            if (++bad >= Tries) throw new TransferError("Too many damaged blocks");
            Put(Nak);
        }
    }
}
