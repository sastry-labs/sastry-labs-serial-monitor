// Tests of the file transfer. The other side is a small, separate receiver or sender that follows the XMODEM/YMODEM description.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;

namespace SastryLabs
{
    /// <summary>One end of a cable between two programs. Spoil can change or drop what is sent.</summary>
    class Cable : IPort
    {
        public Cable Other;
        public Func<byte[], byte[]> Spoil = d => d;
        public volatile bool Broken;
        readonly BlockingCollection<byte[]> arrived = new BlockingCollection<byte[]>();
        public readonly MemoryStream Written = new MemoryStream();

        public static Cable Pair()
        {
            Cable a = new Cable(), b = new Cable { Other = a };
            a.Other = b;
            return a;
        }
        public void Open(string name, int baud, string format, bool dtr, bool rts, bool keep) { if (Broken) throw new PortError("gone"); }
        public byte[] Read()
        {
            if (Broken) throw new PortError("gone");
            byte[] d;
            return arrived.TryTake(out d, 10) ? d : new byte[0];
        }
        public void Write(byte[] data, int from, int count)
        {
            var d = new byte[count];
            Array.Copy(data, from, d, 0, count);
            lock (Written) Written.Write(d, 0, count);
            d = Spoil(d);
            if (d != null) Other.arrived.Add(d);
        }
        public void Say(string s) { byte[] d = Encoding.GetEncoding(28591).GetBytes(s); Write(d, 0, d.Length); }
        public void SetLine(int baud, string format) { }
        public void SetPins(bool dtr, bool rts) { }
        public void Close() { }
    }

    static partial class Tests
    {
        /// <summary>A receiver written from the protocol description, with nothing from Transfer.cs.</summary>
        class Receiver
        {
            readonly Cable c;
            readonly bool crc, y;
            readonly Queue<byte> q = new Queue<byte>();
            public readonly MemoryStream Got = new MemoryStream();
            public readonly List<int> Sizes = new List<int>();
            public byte[] Head;
            public string Problem = "";
            public int DropAck = -1, NakAt = -1;
            public Thread Thread;

            public Receiver(Cable c, bool crc, bool y) { this.c = c; this.crc = crc; this.y = y; Thread = new Thread(Go) { IsBackground = true }; }
            int Byte(int ms)
            {
                for (int t = Environment.TickCount; q.Count == 0;)
                {
                    foreach (byte b in c.Read()) q.Enqueue(b);
                    if (q.Count == 0 && Environment.TickCount - t > ms) return -1;
                }
                return q.Dequeue();
            }
            // the CRC bit by bit through a register, with 16 zero bits at the end
            static int Crc(byte[] d)
            {
                int r = 0;
                for (int i = 0; i < (d.Length + 2) * 8; i++)
                {
                    int bit = i < d.Length * 8 ? d[i / 8] >> (7 - i % 8) & 1 : 0, top = r >> 15 & 1;
                    r = (r << 1 | bit) & 0xFFFF;
                    if (top == 1) r ^= 0x1021;
                }
                return r;
            }
            void Go()
            {
                try
                {
                    if (y)
                    {
                        Head = Block(0, true);
                        c.Say("\x06");
                    }
                    int number = 1, blocks = 0;
                    bool ask = true;
                    byte[] d;
                    while ((d = Block(number & 255, ask)) != null)
                    {
                        ask = false;
                        blocks++;
                        if (blocks == NakAt) { NakAt = -1; blocks--; c.Say("\x15"); continue; }
                        Got.Write(d, 0, d.Length);
                        Sizes.Add(d.Length);
                        number++;
                        if (blocks == DropAck) { if (Block((number - 1) & 255, false) == null) throw new Exception("not sent again"); }
                        c.Say("\x06");
                    }
                    if (y)
                    {
                        c.Say("\x15");                          // many YMODEM receivers want the end twice
                        if (Byte(3000) != 4) throw new Exception("no second EOT");
                    }
                    c.Say("\x06");
                    if (!y) return;
                    byte[] last = Block(0, true);
                    if (last.Length != 128 || Array.Exists(last, b => b != 0)) throw new Exception("the last header is not empty");
                    c.Say("\x06");
                }
                catch (Exception e) { Problem = e.Message; }
            }
            byte[] Block(int number, bool ask)
            {
                int h = -1;
                for (int i = 0; i < 50 && h == -1; i++)
                {
                    if (ask) c.Say(crc ? "C" : "\x15");
                    h = Byte(ask ? 100 : 3000);
                }
                if (h == 4) return null;
                if (h != 1 && h != 2) throw new Exception("header " + h);
                int n = Byte(1000), m = Byte(1000);
                if (n != number || n + m != 255) throw new Exception("number " + n + " " + m + ", not " + number);
                var d = new byte[h == 2 ? 1024 : 128];
                int sum = 0;
                for (int i = 0; i < d.Length; i++) { d[i] = (byte)Byte(1000); sum += d[i]; }
                if (crc ? (Byte(1000) << 8 | Byte(1000)) != Crc(d) : Byte(1000) != (sum & 255)) throw new Exception("damaged");
                return d;
            }
        }

        static byte[] Noise(int size)
        {
            var d = new byte[size];
            new Random(size).NextBytes(d);
            return d;
        }
        static string TempFile(string name, byte[] data)
        {
            string p = Path.Combine(folder, name);
            File.WriteAllBytes(p, data);
            return p;
        }
        static string Run(Transfer t, Cable c, StringBuilder said = null)
        {
            try { t.Run(c, () => false, d => { if (said != null) said.Append(Encoding.GetEncoding(28591).GetString(d)); }, () => { }); return ""; }
            catch (TransferError e) { return e.Message; }
        }
        static bool Equal(byte[] a, byte[] b, int count)
        {
            if (a.Length < count || b.Length < count) return false;
            for (int i = 0; i < count; i++) if (a[i] != b[i]) return false;
            return true;
        }

        public static void Transfer_crc_of_the_standard()
        {
            Same((ushort)0x31C3, Transfer.Crc16(B("123456789"), 0, 9));
        }

        public static void Transfer_exact_bytes()
        {
            // "123456789", then 119 times 1A, as one XMODEM block
            foreach (bool crc in new[] { true, false })
            {
                Cable c = Cable.Pair();
                var r = new Receiver(c.Other, crc, false);
                r.Thread.Start();
                Same("", Run(new Transfer { Path = TempFile("a.bin", B("123456789")) }, c));
                r.Thread.Join();
                Same("", r.Problem);
                byte[] w = c.Written.ToArray();
                Same(crc ? 134 : 133, w.Length);                // 3 + 128 + 2 or 1, and EOT
                Same("01-01-FE-31-32-33-34-35-36-37-38-39-1A-1A", BitConverter.ToString(w, 0, 14));
                Same((byte)0x1A, w[130]);
                if (!crc) Same((byte)((477 + 119 * 26) & 255), w[131]);
                Same((byte)4, w[w.Length - 1]);
            }
            byte[] h = Transfer.Header("foo.c", 6347, new DateTime(1970, 1, 1, 0, 0, 8, DateTimeKind.Utc));
            Same(128, h.Length);
            Same("foo.c\0" + "6347 10\0", Encoding.ASCII.GetString(h, 0, 14));
        }

        public static void Transfer_to_a_standard_receiver()
        {
            foreach (int size in new[] { 0, 1, 128, 129, 1024, 1025, 3000, 40000 })      // 40000: the block number passes 255
                for (int way = 0; way < 5; way++)
                {
                    bool y = way > 2, oneK = way == 1 || way == 3 || way == 2, crc = way != 2;
                    byte[] data = Noise(size);
                    Cable c = Cable.Pair();
                    var r = new Receiver(c.Other, crc, y) { NakAt = 2 };
                    if (size >= 1025) r.DropAck = 1;
                    var t = new Transfer { Protocol = y ? Protocol.Ymodem : Protocol.Xmodem, OneK = oneK, Path = TempFile("send me.bin", data), Second = size >= 1025 ? 20 : 1000 };
                    r.Thread.Start();
                    string what = size + " bytes, way " + way + ": ", problem = Run(t, c);
                    r.Thread.Join();
                    Same(what, what + problem + r.Problem);
                    byte[] got = r.Got.ToArray();
                    True(Equal(data, got, size) && got.Length - size < 1024, what + "wrong data");
                    True(Array.TrueForAll(Tail(got, size), b => b == 0x1A), what + "filling");
                    Same(size, (int)t.Done);
                    True(r.Sizes.Contains(1024) == (oneK && crc && size > 128), what + "block size");
                    if (y) True(Encoding.ASCII.GetString(r.Head).StartsWith("send me.bin\0" + size + " "), what + "header");
                }
        }
        static byte[] Tail(byte[] d, int from)
        {
            var t = new byte[d.Length - from];
            Array.Copy(d, from, t, 0, t.Length);
            return t;
        }

        public static void Transfer_both_ways_over_a_bad_cable()
        {
            foreach (Protocol p in new[] { Protocol.Xmodem, Protocol.Ymodem })
                foreach (int size in new[] { 0, 5, 1024, 30000 })
                {
                    byte[] data = Noise(size);
                    Cable c = Cable.Pair();
                    int n = 0, m = 0;
                    c.Spoil = d => { if (d.Length > 50 && ++n % 7 == 3) d[d.Length / 2] ^= 0x10; return d; };       // a wrong bit
                    c.Other.Spoil = d => d[0] == 6 && ++m % 9 == 4 ? null : d;                                       // a lost ACK
                    string to = Path.Combine(folder, "in_" + p + size);
                    var get = new Transfer { Protocol = p, Receive = true, Path = to, Second = 25 };
                    string there = null;
                    var other = new Thread(() => there = Run(get, c.Other)) { IsBackground = true };
                    other.Start();
                    var put = new Transfer { Protocol = p, OneK = true, Path = TempFile("data.bin", data), Second = 25 };
                    string here = Run(put, c), what = p + " " + size + ": ";
                    True(other.Join(8000), what + "receiver hangs");
                    Same(what, what + here + there);
                    Same(1, get.Saved.Count);
                    byte[] got = File.ReadAllBytes(get.Saved[0]);
                    True(Equal(data, got, size), what + "wrong data");
                    if (p == Protocol.Ymodem) { Same(size, got.Length); Same("data.bin", Path.GetFileName(get.Saved[0])); }
                    else Same(0, got.Length % 128);
                    if (size == 30000) True(put.Repeats > 2, what + put.Repeats + " repeats");
                    Same(1, Directory.GetFiles(to).Length);
                }
        }

        public static void Transfer_starts_only_when_asked()
        {
            Cable c = Cable.Pair();
            var said = new StringBuilder();
            var t = new Transfer { Path = TempFile("a.bin", B("abc")) };
            string result = null;
            var run = new Thread(() => result = Run(t, c, said)) { IsBackground = true };
            run.Start();
            c.Other.Say("Time to C");                       // a C at the end of one piece of text
            c.Other.Say("ompletion: 45s\r\n");
            Thread.Sleep(60);
            Same(0L, c.Written.Length);
            var r = new Receiver(c.Other, true, false);
            r.Thread.Start();
            True(run.Join(5000), "hangs");
            Same("", result + r.Problem);
            Same("Time to Completion: 45s\r\n", said.ToString());
            Same("abc", Encoding.ASCII.GetString(r.Got.ToArray(), 0, 3));
        }

        public static void Transfer_ends_when_it_must()
        {
            string file = TempFile("a.bin", Noise(5000));
            // nobody asks
            Same("The device did not ask for the file within 60 s. Is it waiting for XMODEM?", Run(new Transfer { Path = file, Second = 2 }, Cable.Pair()));
            // the device cancels
            Cable c = Cable.Pair();
            c.Other.Say("C");
            c.Spoil = d => { if (d.Length > 50) c.Other.Say("\x18\x18"); return d; };
            Same("The device cancelled", Run(new Transfer { Path = file, Second = 100 }, c));
            // the user cancels: the device hears it
            c = Cable.Pair();
            c.Other.Say("C");
            var t = new Transfer { Path = file };
            c.Spoil = d => { t.Cancel = true; return d; };
            Same("Cancelled", Run(t, c));
            byte[] w = c.Written.ToArray();
            Same("18-18", BitConverter.ToString(w, w.Length - 2));
            // no answer
            c = Cable.Pair();
            c.Other.Say("C");
            t = new Transfer { Path = file, Second = 3 };
            Same("The device did not confirm a block after 10 tries", Run(t, c));
            // a file that stops in the middle leaves nothing behind
            c = Cable.Pair();
            string to = Path.Combine(folder, "in");
            Cable far = c.Other;
            int blocks = 0;
            far.Spoil = d => { if (d.Length > 50 && ++blocks > 2) return null; return d; };
            var send = new Thread(() => Run(new Transfer { Path = file, Second = 5 }, far)) { IsBackground = true };
            send.Start();
            True(Run(new Transfer { Receive = true, Path = to, Second = 20 }, c) != "");
            Same(0, Directory.GetFiles(to).Length);
        }

        public static void Transfer_names_stay_in_the_folder()
        {
            Same("passwd|x.txt|a_b.txt|received.bin|received.bin|_CON.txt|_com1|common.txt|file", string.Join("|",
                Array.ConvertAll(new[] { "../../etc/passwd", @"C:\Windows\x.txt", "a:b.txt", "..", "dir/", "CON.txt", "com1", "common.txt", "file. " }, Transfer.SafeName)));
            string to = Path.Combine(folder, "in");
            for (int i = 0; i < 3; i++)
            {
                Cable c = Cable.Pair();
                Cable far = c.Other;
                string file = TempFile("same.txt", B("number " + i));
                var send = new Thread(() => Run(new Transfer { Protocol = Protocol.Ymodem, Path = file }, far)) { IsBackground = true };
                send.Start();
                Same("", Run(new Transfer { Protocol = Protocol.Ymodem, Receive = true, Path = to }, c));
                send.Join();
            }
            Same("number 0|number 1|number 2", File.ReadAllText(Path.Combine(to, "same.txt")) + "|" + File.ReadAllText(Path.Combine(to, "same_2.txt")) + "|" + File.ReadAllText(Path.Combine(to, "same_3.txt")));
        }

        public static void Window_file_transfer()
        {
            Cable c = Cable.Pair();
            cable = c;
            try
            {
                Make();
                Click(window.FileTab);
                True(window.FilePanel.IsVisible && !window.SequencePanel.IsVisible);
                Click(window.TransferButton);
                Same("Connect to a COM port first", Status);
                Online();
                Click(window.TransferButton);
                Same("Choose a file to send", Status);
                byte[] data = Noise(20000);
                window.FileBox.Text = TempFile("firmware.bin", data);
                Same("firmware.bin, 20,000 bytes", window.FileInfoText.Text);
                Same(true, window.OneK.IsChecked);
                window.DataBox.SelectedItem = "7";
                Click(window.TransferButton);
                Same("A file transfer needs 8 data bits", Status);
                window.DataBox.SelectedItem = "8";
                window.FirstBox.Text = "@UPDATE";
                Click(window.TransferButton);
                True(window.Transferring);
                Same("Cancel", window.TransferButton.Content);
                Until(() => Screen.Contains("<- @UPDATE"));
                c.Other.Say("Ready\r\n");
                Until(() => Screen.Contains("-> Ready"));           // text from the device still shows
                Same(false, window.Send("AT"));                     // nothing may get in between
                Click(window.StartButton);
                True(!window.Running);
                c.Spoil = d => { Thread.Sleep(15); return d; };
                var r = new Receiver(c.Other, true, false);
                Until(() => c.Other.Read().Length == 0);
                r.Thread.Start();
                Until(() => window.Progress.Value > 30);
                CheckLayout("transfer");
                Shoot(window, "transfer_running");
                Until(() => !window.Transferring);
                Same("", r.Problem);
                True(Equal(data, r.Got.ToArray(), data.Length));
                True(r.Sizes.Contains(1024));
                True(Status.StartsWith("Sent firmware.bin, 20,000 bytes in "), Status);
                True(Screen.Contains("-- Sent firmware.bin") && !Screen.Contains("CCC"));
                True(Status.EndsWith("XMODEM 1K"), Status);
                Shoot(window, "transfer_done");
                // receive with YMODEM, then cancel one, then lose the port
                c.Spoil = d => d;
                Click(window.ReceiveTab);
                window.FirstBox.Text = "";
                window.ProtocolBox.SelectedItem = "YMODEM";
                True(!window.OneK.IsVisible);
                Cable far = c.Other;
                Click(window.TransferButton);
                var send = new Thread(() => Run(new Transfer { Protocol = Protocol.Ymodem, OneK = true, Path = Path.Combine(folder, "firmware.bin") }, far)) { IsBackground = true };
                send.Start();
                Until(() => !window.Transferring);
                True(Status.StartsWith("Received firmware.bin, 20,000 bytes"), Status);
                True(Equal(data, File.ReadAllBytes(Path.Combine(folder, "received", "firmware.bin")), data.Length));
                Shoot(window, "transfer_received");
                Click(window.TransferButton);
                Pause(50);
                Click(window.TransferButton);
                Until(() => !window.Transferring);
                Same("Not received: file. Cancelled", Status);
                Same(State.On, window.State);
                Click(window.TransferButton);
                c.Broken = true;
                Until(() => window.State == State.Waiting);
                True(!window.Transferring && window.BaudBox.IsEnabled);
                c.Broken = false;
                Until(() => window.State == State.On);
                // raw
                Click(window.SendTab);
                window.ProtocolBox.SelectedIndex = 2;
                c.Written.SetLength(0);
                Click(window.TransferButton);
                Until(() => !window.Transferring);
                True(c.Written.Length == data.Length && Equal(data, c.Written.ToArray(), data.Length));
            }
            finally { cable = null; }
        }

        public static void Window_side_bar()
        {
            Make();
            double wide = window.View.ActualWidth;
            Click(window.SequenceTab);                              // the icon of the open panel hides it
            Pause(30);
            True(window.Side.Visibility == Visibility.Collapsed && window.View.ActualWidth > wide + 250);
            Click(window.FileTab);
            Pause(30);
            True(window.FilePanel.IsVisible);
            Same(wide, window.View.ActualWidth);
            Click(window.SequenceTab);
            True(window.SequencePanel.IsVisible && !window.FilePanel.IsVisible);
            Click(window.SideButton);
            Click(window.SideButton);
            True(window.SequencePanel.IsVisible);                   // the same panel comes back
            Click(window.FileTab);
            foreach (bool receive in new[] { false, true })
            {
                Click(receive ? window.ReceiveTab : window.SendTab);
                foreach (int w in new[] { 1140, 840 })
                {
                    window.Width = w; window.Height = w == 840 ? 500 : 700;
                    Pause(60);
                    CheckLayout("file transfer " + w);
                    Shoot(window, "file_" + (receive ? "receive_" : "send_") + w);
                }
            }
        }
    }
}
