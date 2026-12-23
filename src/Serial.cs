// The COM port. Uses Windows directly: the SerialPort class of .NET can crash a program when a USB device is unplugged.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace SastryLabs
{
    class PortError : IOException
    {
        public PortError(string message) : base(message) { }
    }

    /// <summary>A serial port. The tests replace it with a pretend modem.</summary>
    interface IPort
    {
        /// <summary>With keep, what has already arrived stays: a restarted device talks at once.</summary>
        void Open(string name, int baud, string format, bool dtr, bool rts, bool keep);
        /// <summary>What has arrived. Waits up to 10 ms if there is nothing, then returns an empty array.</summary>
        byte[] Read();
        /// <summary>Throws TimeoutException if the device does not take the data.</summary>
        void Write(byte[] data, int from, int count);
        void SetLine(int baud, string format);
        void SetPins(bool dtr, bool rts);
        void Close();
    }

    class WindowsPort : IPort
    {
        SafeFileHandle handle;
        bool dtr, rts;
        readonly byte[] buffer = new byte[4096];

        public void Open(string name, int baud, string format, bool dtr, bool rts, bool keep)
        {
            this.dtr = dtr; this.rts = rts;
            handle = CreateFile(@"\\.\" + name, 0xC0000000, 0, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                int e = Marshal.GetLastWin32Error();
                throw new PortError(e == 5 ? "The port is in use by another program" :
                    e == 2 || e == 3 ? "The port was not found. Is the device plugged in?" :
                    e == 121 ? "The device does not answer" : "The port can't be opened: " + new Win32Exception(e).Message);
            }
            try
            {
                SetupComm(handle, 65536, 4096);
                SetLine(baud, format);
                if (!keep) PurgeComm(handle, 15);
            }
            catch { Close(); throw; }
        }

        public void SetLine(int baud, string format)
        {
            var d = new Dcb { Length = Marshal.SizeOf(typeof(Dcb)) };
            Check(GetCommState(handle, ref d));
            d.Baud = (uint)baud;
            d.Bits = (byte)(format[0] - '0');
            d.Parity = (byte)"NOE".IndexOf(format[1]);
            d.Stop = (byte)(format[2] == '2' ? 2 : 0);
            // Binary mode, parity check, no flow control. DTR and RTS are bits 4 and 12.
            d.Flags = 1u | (d.Parity != 0 ? 2u : 0) | (dtr ? 1u << 4 : 0) | (rts ? 1u << 12 : 0);
            if (!SetCommState(handle, ref d)) throw new PortError("The port does not support " + baud + " " + format);
            // Read returns at once with what is there, or after 10 ms with nothing.
            var t = new Timeouts { ReadInterval = uint.MaxValue, ReadMultiplier = uint.MaxValue, ReadConstant = 10,
                                   WriteConstant = (uint)(2000 + Link.Chunk * 12000L / baud) };
            Check(SetCommTimeouts(handle, ref t));
        }

        public void SetPins(bool dtr, bool rts)
        {
            this.dtr = dtr; this.rts = rts;
            Check(EscapeCommFunction(handle, dtr ? 5 : 6));
            Check(EscapeCommFunction(handle, rts ? 3 : 4));
        }

        public byte[] Read()
        {
            int n;
            Check(ReadFile(handle, buffer, buffer.Length, out n, IntPtr.Zero));
            if (n == 0)
            {
                uint errors;            // some drivers report an unplugged device only here
                Check(ClearCommError(handle, out errors, IntPtr.Zero));
            }
            var data = new byte[n];
            Array.Copy(buffer, data, n);
            return data;
        }

        public void Write(byte[] data, int from, int count)
        {
            var piece = new byte[count];
            Array.Copy(data, from, piece, 0, count);
            int n;
            Check(WriteFile(handle, piece, count, out n, IntPtr.Zero));
            if (n < count) throw new TimeoutException();
        }

        public void Close()
        {
            if (handle != null) handle.Dispose();
        }

        static void Check(bool ok)
        {
            if (!ok) throw new PortError(new Win32Exception(Marshal.GetLastWin32Error()).Message);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Dcb
        {
            public int Length;
            public uint Baud, Flags;
            public ushort Reserved, XonLimit, XoffLimit;
            public byte Bits, Parity, Stop, Xon, Xoff, ErrorChar, EofChar, EventChar;
            public ushort Reserved1;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Timeouts { public uint ReadInterval, ReadMultiplier, ReadConstant, WriteMultiplier, WriteConstant; }

        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern SafeFileHandle CreateFile(string name, uint access, int share, IntPtr security, int mode, int flags, IntPtr template);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool ReadFile(SafeFileHandle h, byte[] data, int count, out int done, IntPtr overlapped);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool WriteFile(SafeFileHandle h, byte[] data, int count, out int done, IntPtr overlapped);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool GetCommState(SafeFileHandle h, ref Dcb d);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool SetCommState(SafeFileHandle h, ref Dcb d);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool SetCommTimeouts(SafeFileHandle h, ref Timeouts t);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool SetupComm(SafeFileHandle h, int input, int output);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool PurgeComm(SafeFileHandle h, int what);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool EscapeCommFunction(SafeFileHandle h, int what);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool ClearCommError(SafeFileHandle h, out uint errors, IntPtr status);
    }

    enum Kind { Open, Failed, Lost, Closed, Rx, Tx, Note, Unsent, Ports, ScanFailed, Progress, Transferred }

    class Event
    {
        public Link Link;
        public Kind Kind;
        public DateTime Time;
        public byte[] Data;
        public bool Flag;           // Open: this is a reconnection. Tx: was typed as hex. Ports: asked by the user
        public string Text;
        public List<PortInfo> Ports;
        public Transfer Transfer;   // Transferred: Flag says if it worked, Text why not
    }

    /// <summary>One thread that owns the COM port. Everything it does arrives in the queue "events".</summary>
    class Link
    {
        public const int Chunk = 512;
        public readonly string Port;
        public volatile bool Reconnect;
        public int Retry = 25;        // ms; short, to catch the first messages of a restarted device
        public int Baud { get; private set; }
        public string Format { get; private set; }

        readonly Func<IPort> factory;
        readonly ConcurrentQueue<Event> events;
        readonly ConcurrentQueue<Action<IPort>> jobs = new ConcurrentQueue<Action<IPort>>();
        readonly ManualResetEvent closing = new ManualResetEvent(false);
        readonly Thread thread;
        readonly object gate = new object();        // guards the four settings below while the thread opens the port
        bool dtr, rts;

        public Link(string port, int baud, string format, bool dtr, bool rts, bool reconnect, Func<IPort> factory, ConcurrentQueue<Event> events)
        {
            Port = port; Baud = baud; Format = format; this.dtr = dtr; this.rts = rts;
            Reconnect = reconnect; this.factory = factory; this.events = events;
            thread = new Thread(Run) { IsBackground = true, Name = port };
        }

        // ---- called from the window
        public void Start() { thread.Start(); }
        public void Close() { closing.Set(); }
        public bool Wait(int ms) { return thread.Join(ms); }

        public void Write(byte[] data, bool hex) { jobs.Enqueue(p => Send(p, data, hex)); }

        /// <summary>First is a command that makes the device ready, or null.</summary>
        public void Start(Transfer t, byte[] first, bool hex)
        {
            jobs.Enqueue(p =>
            {
                if (first != null) Send(p, first, hex);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                string problem = "";
                try
                {
                    t.Run(p, () => Closing, d => Emit(new Event { Kind = Kind.Rx, Data = d }), () =>
                    {
                        if (clock.ElapsedMilliseconds < 50) return;
                        clock.Restart();
                        Emit(new Event { Kind = Kind.Progress, Transfer = t });
                    });
                }
                catch (TransferError e) { problem = e.Message; }
                Emit(new Event { Kind = Kind.Transferred, Transfer = t, Flag = problem == "", Text = problem });
            });
        }

        public void SetLine(int baud, string format)
        {
            lock (gate) { Baud = baud; Format = format; }
            jobs.Enqueue(p => Set(() => { p.SetLine(baud, format); Emit(new Event { Kind = Kind.Note, Text = "Changed to " + baud + " " + format }); }));
        }

        public void SetPins(bool dtr, bool rts)
        {
            lock (gate) { this.dtr = dtr; this.rts = rts; }
            jobs.Enqueue(p => Set(() => p.SetPins(dtr, rts)));
        }

        // ---- the thread
        void Emit(Event e)
        {
            e.Link = this;
            if (e.Time == default(DateTime)) e.Time = DateTime.Now;
            events.Enqueue(e);
        }
        bool Closing { get { return closing.WaitOne(0); } }

        void Run()
        {
            bool again = false;
            try
            {
                while (!Closing)
                {
                    IPort port = factory();
                    try
                    {
                        int baud; string format; bool d, r;
                        lock (gate) { baud = Baud; format = Format; d = dtr; r = rts; }
                        port.Open(Port, baud, format, d, r, again);
                    }
                    catch (IOException e)
                    {
                        if (!again) { Emit(new Event { Kind = Kind.Failed, Text = e.Message }); return; }
                        closing.WaitOne(Retry);
                        if (!Reconnect) return;
                        continue;
                    }
                    Action<IPort> old;
                    while (again && jobs.TryDequeue(out old)) { }       // what was waiting is not for the restarted device
                    Emit(new Event { Kind = Kind.Open, Flag = again });
                    again = true;
                    try { Serve(port); }
                    catch (IOException e) { Emit(new Event { Kind = Kind.Lost, Text = e.Message }); }
                    finally { port.Close(); }
                    if (!Reconnect) return;
                    closing.WaitOne(Retry);
                }
            }
            finally { Emit(new Event { Kind = Kind.Closed }); }
        }

        void Serve(IPort port)
        {
            while (!Closing)
            {
                Action<IPort> job;
                while (!Closing && jobs.TryDequeue(out job)) job(port);
                byte[] data = port.Read();
                if (data.Length > 0) Emit(new Event { Kind = Kind.Rx, Time = DateTime.Now, Data = data });
            }
        }

        void Send(IPort port, byte[] data, bool hex)
        {
            DateTime t = DateTime.Now;
            try
            {
                for (int i = 0; i < data.Length; i += Chunk) port.Write(data, i, Math.Min(Chunk, data.Length - i));
            }
            catch (TimeoutException)
            {
                Emit(new Event { Kind = Kind.Unsent, Text = "Not sent: the device is not accepting data" });
                return;
            }
            Emit(new Event { Kind = Kind.Tx, Time = t, Data = data, Flag = hex });
        }

        void Set(Action change)
        {
            try { change(); }
            catch (PortError e) { Emit(new Event { Kind = Kind.Note, Text = "The port refused the setting: " + e.Message }); }
        }
    }

    class PortInfo
    {
        public string Name, Label;
        public override string ToString() { return Label; }

        /// <summary>The COM ports with their device names, lowest number first.</summary>
        public static List<PortInfo> List()
        {
            var found = new Dictionary<string, PortInfo>(StringComparer.OrdinalIgnoreCase);
            Guid ports = new Guid("4d36e978-e325-11ce-bfc1-08002be10318"), modems = new Guid("4d36e96d-e325-11ce-bfc1-08002be10318");
            foreach (Guid kind in new[] { ports, modems })
            {
                Guid g = kind;
                IntPtr set = SetupDiGetClassDevs(ref g, null, IntPtr.Zero, 2);          // 2: only devices that are present
                if (set == new IntPtr(-1)) continue;
                try
                {
                    var dev = new DeviceInfo { Size = Marshal.SizeOf(typeof(DeviceInfo)) };
                    for (int i = 0; SetupDiEnumDeviceInfo(set, i, ref dev); i++)
                    {
                        string name = PortName(set, ref dev);
                        if (name == null || !name.StartsWith("COM", StringComparison.OrdinalIgnoreCase)) continue;
                        string text = (Property(set, ref dev, 12) ?? Property(set, ref dev, 0) ?? "").Replace("(" + name + ")", "").Trim();
                        Match id = Regex.Match(Property(set, ref dev, 1) ?? "", "VID_([0-9A-F]{4}).PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
                        found[name] = new PortInfo { Name = name, Label = name + (text == "" ? "" : "  " + text) +
                            (id.Success ? ("  (" + id.Groups[1].Value + ":" + id.Groups[2].Value + ")").ToUpperInvariant() : "") };
                    }
                }
                finally { SetupDiDestroyDeviceInfoList(set); }
            }
            // Virtual ports can be missing above; Windows keeps the names of all ports here.
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM"))
                if (key != null)
                    foreach (string value in key.GetValueNames())
                    {
                        string name = key.GetValue(value) as string;
                        if (!string.IsNullOrEmpty(name) && !found.ContainsKey(name)) found[name] = new PortInfo { Name = name, Label = name };
                    }
            var list = new List<PortInfo>(found.Values);
            list.Sort((a, b) => Number(a.Name) != Number(b.Name) ? Number(a.Name).CompareTo(Number(b.Name)) : string.CompareOrdinal(a.Name, b.Name));
            return list;
        }

        static int Number(string name)
        {
            int n;
            return int.TryParse(Regex.Replace(name, @"[^0-9]", ""), NumberStyles.None, CultureInfo.InvariantCulture, out n) ? n : 0;
        }

        static string PortName(IntPtr set, ref DeviceInfo dev)
        {
            IntPtr key = SetupDiOpenDevRegKey(set, ref dev, 1, 0, 1, 0x20019);
            if (key == new IntPtr(-1)) return null;
            using (var safe = new SafeRegistryHandle(key, true))
            using (RegistryKey k = RegistryKey.FromHandle(safe))
                return k.GetValue("PortName") as string;
        }

        static string Property(IntPtr set, ref DeviceInfo dev, int what)
        {
            var data = new byte[2048];
            int type, size;
            if (!SetupDiGetDeviceRegistryProperty(set, ref dev, what, out type, data, data.Length, out size)) return null;
            return Encoding.Unicode.GetString(data, 0, Math.Min(size, data.Length)).Split('\0')[0];
        }

        [StructLayout(LayoutKind.Sequential)]
        struct DeviceInfo { public int Size; public Guid Class; public int Instance; public IntPtr Reserved; }

        [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr SetupDiGetClassDevs(ref Guid g, string enumerator, IntPtr window, int flags);
        [DllImport("setupapi", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInfo(IntPtr set, int index, ref DeviceInfo dev);
        [DllImport("setupapi", SetLastError = true)]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("setupapi", SetLastError = true)]
        static extern IntPtr SetupDiOpenDevRegKey(IntPtr set, ref DeviceInfo dev, int scope, int profile, int type, int access);
        [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetDeviceRegistryPropertyW")]
        static extern bool SetupDiGetDeviceRegistryProperty(IntPtr set, ref DeviceInfo dev, int what, out int type, byte[] data, int size, out int needed);
    }
}
