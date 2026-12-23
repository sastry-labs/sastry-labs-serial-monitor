// All tests, with a pretend modem on a pretend port. Run "build.bat test". Give words to run only the tests with these in their name.
// Set SHOTS to a folder to also save pictures of the window there.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SastryLabs
{
    /// <summary>A modem that answers a few AT commands.</summary>
    class Modem : IPort
    {
        public volatile bool Present = true, Stuck;
        public string Settings = "";
        public bool IsOpen;
        public readonly MemoryStream Written = new MemoryStream();
        readonly ConcurrentQueue<byte[]> buffer = new ConcurrentQueue<byte[]>();

        public bool Kept;
        public void Open(string name, int baud, string format, bool dtr, bool rts, bool keep)
        {
            if (!Present) throw new PortError("The port was not found. Is the device plugged in?");
            Settings = baud + " " + format + " " + dtr + " " + rts;
            IsOpen = true;
            Kept = keep;
        }
        public byte[] Read()
        {
            if (!Present) throw new PortError("gone");
            byte[] d;
            if (buffer.TryDequeue(out d)) return d;
            Thread.Sleep(5);
            return new byte[0];
        }
        public void Write(byte[] data, int from, int count)
        {
            if (Stuck) throw new TimeoutException();
            lock (Written) Written.Write(data, from, count);
            switch (Encoding.ASCII.GetString(data, from, count))
            {
                case "AT\r\n": Feed("OK\r\n"); break;
                case "ATI\r\n": Feed("Test modem 1.0\r\nOK\r\n"); break;
                case "AT+CSQ\r\n": Feed("+CSQ: 21,0\r\n\r\nOK\r\n"); break;
                case "BAD\r\n": Feed("ERROR\r\n"); break;
            }
        }
        public void Feed(string s) { buffer.Enqueue(Encoding.UTF8.GetBytes(s)); }
        public string Sent { get { lock (Written) return Encoding.ASCII.GetString(Written.ToArray()); } }
        public void SetLine(int baud, string format) { if (baud == 1234) throw new PortError("no"); Settings = baud + " " + format; }
        public void SetPins(bool dtr, bool rts) { Settings = dtr + " " + rts; }
        public void Close() { IsOpen = false; }
    }

    static partial class Tests
    {
        static string folder;

        [STAThread]
        static int Main(string[] words)
        {
            int failed = 0, count = 0;
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Exception inWindow = null;
            app.DispatcherUnhandledException += (s, e) => { inWindow = e.Exception; e.Handled = true; };
            foreach (MethodInfo m in typeof(Tests).GetMethods(BindingFlags.Static | BindingFlags.Public))
            {
                if (words.Length > 0 && !Array.Exists(words, w => m.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                count++;
                folder = Path.Combine(Path.GetTempPath(), "slsm_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                var clock = Stopwatch.StartNew();
                Exception error = null;
                modem = new Modem();
                inWindow = null;
                try { m.Invoke(null, null); }
                catch (TargetInvocationException e) { error = e.InnerException; }
                if (window != null) { window.Close(); window = null; }
                error = error ?? inWindow;
                if (error != null) failed++;
                Console.WriteLine("{0,-6}{1} ({2} ms){3}", error == null ? "ok" : "FAILED", m.Name, clock.ElapsedMilliseconds, error == null ? "" : "\n" + error);
                Directory.Delete(folder, true);
            }
            Console.WriteLine("{0} tests, {1} failed", count, failed);
            return failed == 0 && count > 0 ? 0 : 1;
        }

        static void Same(object expected, object got)
        {
            if (!Equals(expected, got)) throw new Exception("expected: " + expected + "\n     got: " + got);
        }
        static void True(bool ok, string what = "not true") { if (!ok) throw new Exception(what); }
        static void Refuses(Action a)
        {
            try { a(); }
            catch (FormatException) { return; }
            throw new Exception("was accepted");
        }
        static byte[] B(string latin1) { return Encoding.GetEncoding(28591).GetBytes(latin1); }

        // ---- lines and text

        static string Feed(bool hex, params string[] chunks)
        {
            var a = new Assembler { Hex = hex };
            var done = new List<Line>();
            for (int i = 0; i < chunks.Length; i++) a.Receive(new DateTime(2026, 1, 1, 0, 0, i), B(chunks[i]), done);
            var s = new StringBuilder();
            foreach (Line l in done) s.Append(BitConverter.ToString(l.Raw)).Append("|");
            return s + (a.Open == null ? "" : BitConverter.ToString(a.Open.Raw));
        }
        static string X(params string[] lines) { return string.Join("|", Array.ConvertAll(lines, l => BitConverter.ToString(B(l)))); }

        public static void Lines_end_at_cr_lf_or_both()
        {
            Same(X("a\r\n", "b\n", "c\r", "d"), Feed(false, "a\r\nb\nc\rd"));
            Same(X("a\r\n", "b"), Feed(false, "a\r", "\nb"));
            Same(X("AT\r\r\n", "OK\r\n", ""), Feed(false, "AT\r\r\nOK\r\n"));
            Same(X("a\n", "\n", "b"), Feed(false, "a\n\nb"));
        }

        public static void Lines_do_not_depend_on_the_chunks()
        {
            string data = "one\r\ntwo\n\r\nthree\rfour\r\r\nfive", whole = Feed(false, data);
            for (int i = 0; i < data.Length; i++)
                for (int j = i; j < data.Length; j++) Same(whole, Feed(false, data.Substring(0, i), data.Substring(i, j - i), data.Substring(j)));
        }

        public static void Line_time_is_the_first_byte()
        {
            var a = new Assembler();
            var done = new List<Line>();
            var t = new DateTime(2026, 1, 1);
            a.Receive(t, B("he"), done);
            a.Receive(t.AddSeconds(5), B("llo\n"), done);
            Same(t, done[0].Time);
        }

        public static void Lines_without_end_are_cut()
        {
            string[] got = Feed(false, new string('x', 4500)).Split('|');
            Same("2000 2000 500", string.Join(" ", Array.ConvertAll(got, g => ((g.Length + 1) / 3).ToString())));
        }

        public static void Lines_in_hex_view_end_at_a_pause()
        {
            Same(X("\x01\n\r", "\x02"), Feed(true, "\x01\n\r", "\x02"));
            var a = new Assembler { Hex = true };
            var done = new List<Line>();
            var t = new DateTime(2026, 1, 1);
            a.Receive(t, B("\x01"), done);
            a.Receive(t.AddMilliseconds(10), B("\x02"), done);
            Same(0, done.Count);
            Same(2, a.Open.Raw.Length);
        }

        static string Show(byte[] raw, string on, Tag kind = Tag.Rx, bool hex = false)
        {
            var line = new Line(new DateTime(2026, 12, 23, 14, 32, 7, 430), kind, raw, hex);
            return Core.Plain(line, new ViewOptions { Timestamp = on.Contains("t"), Sent = on.Contains("s"), CrLf = on.Contains("c"), Hex = on.Contains("h") }).Replace("\r\n", "");
        }

        public static void Text_timestamps_and_arrows()
        {
            var culture = Thread.CurrentThread.CurrentCulture;
            foreach (string c in new[] { "en-IN", "de-DE", "ar-SA", "th-TH" })
            {
                Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo(c);
                Same("23-12-2026, 14:32:07.43 -> OK", Show(B("OK\r\n"), "ts"));
            }
            Thread.CurrentThread.CurrentCulture = culture;
            Same("23-12-2026, 14:32:07.43 <- AT", Show(B("AT\r\n"), "ts", Tag.Tx));
            Same("23-12-2026, 14:32:07.43 -- hello", Show(B("hello"), "ts", Tag.Info));
            Same("OK", Show(B("OK\r\n"), "s"));
            Same("<- AT", Show(B("AT\r\n"), "s", Tag.Tx));
            Same("", Show(B("AT\r\n"), "t", Tag.Tx));
        }

        public static void Text_special_characters()
        {
            Same("OK<CR><LF>", Show(B("OK\r\n"), "c"));
            Same("a<00><FF>b\tc", Show(B("a\0\xff" + "b\tc"), ""));
            Same("25 °C ü 日 😀", Show(Encoding.UTF8.GetBytes("25 °C ü 日 😀"), ""));
            Same("I (31) boot", Show(B("\x1b[0;32mI (31) boot\x1b[0m\r\n"), ""));
            Same("<1B>[0mx", Show(B("\x1b[0mx"), "c"));
            Same("01 0A", Show(B("\x01\n"), "h"));
            Same("<- 01 03", Show(B("\x01\x03"), "s", Tag.Tx, true));
            Same("<E2><82>", Show(B("\xe2\x82"), ""));                  // half a character
            Same("<C0><80><ED><A0><80>", Show(B("\xc0\x80\xed\xa0\x80"), ""));      // not allowed in UTF-8
            Same("<85><E2><80><A8>", Show(Encoding.UTF8.GetBytes("\u0085\u2028"), ""));
            var random = new Random(1);
            for (int i = 0; i < 20000; i++)
            {
                var d = new byte[random.Next(12)];
                random.NextBytes(d);
                foreach (string on in new[] { "", "c", "h" }) True(!Show(d, on).Contains("\uFFFD") && !Show(d, on).Contains("\0"));
            }
        }

        public static void Hex_input()
        {
            foreach (string s in new[] { "01 03 0a", "01030A", "0x01, 0x03,0x0A", " 1 3 A " }) Same("01-03-0A", BitConverter.ToString(Core.ParseHex(s)));
            foreach (string s in new[] { "", "xyz", "123", "01 G0", "0x" }) Refuses(() => Core.ParseHex(s));
        }

        public static void Encode_line_endings()
        {
            Same("AT|AT\n|AT\r|AT\r\n", string.Join("|", Array.ConvertAll(Core.Endings, e => Encoding.ASCII.GetString(Core.Encode("AT", e, false)))));
            Same("41", BitConverter.ToString(Core.Encode("41", "CR+LF", true)).Replace("41", "41"));
            Same(1, Core.Encode("41", "CR+LF", true).Length);
            Same(1, Core.Encode("", "CR", false).Length);
            Refuses(() => Core.Encode("", "None", false));
        }

        // ---- files

        public static void Log_files_are_never_overwritten()
        {
            AutoLog a = new AutoLog(folder + "\\logs", "COM7"), b = new AutoLog(folder + "\\logs", "COM7");
            a.Write("25 °C\r\n");
            a.Close(); b.Close();
            True(a.Path != b.Path);
            True(Regex.IsMatch(Path.GetFileName(a.Path), @"^COM7_\d\d-\d\d-\d{4}_\d\d-\d\d-\d\d(_2)?\.log$"), a.Path);
            Same("25 °C\r\n", File.ReadAllText(a.Path));
        }

        public static void Settings_survive_a_damaged_file()
        {
            string f = Path.Combine(folder, Settings.File);
            Same("dark", Settings.Load(folder).Theme);
            foreach (string bad in new[] { "", "[]", "{", "{\"theme\": 5}", "null", "{\"sequence\": 3}", "\0\0\0" })
            {
                File.WriteAllText(f, bad);
                Same("dark", Settings.Load(folder).Theme);
            }
            // as the first version (in Python) wrote it
            File.WriteAllText(f, "{\n \"theme\": \"light\",\n \"hide_license\": true,\n \"log_folder\": \"D:\\\\x\",\n \"sequence\": {\"lines\": [{\"on\": false, \"command\": \"AT\", \"delay\": 250}], \"wait\": \"é\"}}");
            for (int i = 0; i < 2; i++)
            {
                Settings s = Settings.Load(folder);
                Same("light True D:\\x False AT 250 é", s.Theme + " " + s.HideLicense + " " + s.LogFolder + " " + s.Sequence.Lines[0].On + " " +
                     s.Sequence.Lines[0].Command + " " + s.Sequence.Lines[0].Delay + " " + s.Sequence.Wait);
                s.Save(folder);
            }
        }

        public static void Sequence_files()
        {
            string t = Path.Combine(folder, "a.txt"), j = Path.Combine(folder, "a.json");
            File.WriteAllText(t, "AT\n\r\nAT+CSQ\r\n");
            Same("AT,AT+CSQ", string.Join(",", Sequence.Load(t).Lines.ConvertAll(l => l.Command)));
            foreach (string bad in new[] { "[]", "{}", "{\"lines\": [1]}", "{" })
            {
                File.WriteAllText(j, bad);
                Refuses(() => Sequence.Load(j));
            }
            var q = new Sequence { Ending = "LF", Hex = true, Wait = "<ok> \"é\"" };
            q.Lines.Add(new Step { Command = "01 02", Delay = "5", On = false });
            Core.Save(j, Json.Write(q.ToJson()));
            Same(Json.Write(q.ToJson()), Json.Write(Sequence.Load(j).ToJson()));
        }

        public static void Real_port_list()
        {
            foreach (PortInfo p in PortInfo.List()) { Console.WriteLine("      " + p); True(p.Label.StartsWith(p.Name)); }
        }

        public static void Real_port_that_does_not_exist()
        {
            try { new WindowsPort().Open("COM255", 9600, "8N1", true, true, false); }
            catch (PortError e) { True(e.Message.Contains("not found"), e.Message); return; }
            True(false, "COM255 opened");
        }

        // ---- the port thread
        static Modem modem;
        static Cable cable;             // instead of the modem, for the file transfer

        static Link Start(ConcurrentQueue<Event> q, bool reconnect = false)
        {
            var link = new Link("COM7", 115200, "8E1", false, false, reconnect, () => modem, q) { Retry = 20 };
            link.Start();
            return link;
        }
        static Event Next(ConcurrentQueue<Event> q, Kind kind)
        {
            var clock = Stopwatch.StartNew();
            Event e;
            while (clock.ElapsedMilliseconds < 3000)
                if (!q.TryDequeue(out e)) Thread.Sleep(2);
                else if (e.Kind == kind) return e;
            throw new Exception("no event " + kind);
        }

        public static void Link_sends_receives_and_closes()
        {
            var q = new ConcurrentQueue<Event>();
            Link link = Start(q);
            Same(false, Next(q, Kind.Open).Flag);
            Same("115200 8E1 False False", modem.Settings);
            link.Write(B("AT\r\n"), false);
            Event tx = Next(q, Kind.Tx), rx = Next(q, Kind.Rx);
            True(tx.Time <= rx.Time);
            Same("OK\r\n", Encoding.ASCII.GetString(rx.Data));
            link.SetLine(9600, "8N1");
            Next(q, Kind.Note);
            Same("9600 8N1", modem.Settings);
            link.SetLine(1234, "8N1");
            True(Next(q, Kind.Note).Text.Contains("refused"));
            link.Close();
            Next(q, Kind.Closed);
            Same(false, modem.IsOpen);
        }

        public static void Link_reports_a_missing_port()
        {
            var q = new ConcurrentQueue<Event>();
            modem.Present = false;
            Start(q, true);
            True(Next(q, Kind.Failed).Text.Contains("not found"));
            Next(q, Kind.Closed);
        }

        public static void Link_reconnects()
        {
            var q = new ConcurrentQueue<Event>();
            Link link = Start(q, true);
            Next(q, Kind.Open);
            Same(false, modem.Kept);
            modem.Present = false;
            Next(q, Kind.Lost);
            link.Write(B("old"), false);
            Thread.Sleep(80);
            modem.Feed("hello");                    // the device talks before the port is open
            modem.Present = true;
            Event back = Next(q, Kind.Open), first = Next(q, Kind.Rx);
            Same(true, back.Flag);
            Same(true, modem.Kept);
            Same("hello", Encoding.ASCII.GetString(first.Data));
            True(back.Time > default(DateTime) && back.Time <= first.Time);
            link.Write(B("new"), false);
            Next(q, Kind.Tx);
            Same("new", modem.Sent);
            link.Reconnect = false;
            modem.Present = false;
            Next(q, Kind.Lost);
            Next(q, Kind.Closed);
        }

        public static void Link_survives_a_device_that_does_not_listen()
        {
            var q = new ConcurrentQueue<Event>();
            Link link = Start(q);
            modem.Stuck = true;
            link.Write(B("x"), false);
            Next(q, Kind.Unsent);
            modem.Stuck = false;
            var data = new byte[2560];
            new Random(1).NextBytes(data);
            link.Write(data, false);
            Next(q, Kind.Tx);
            Same(BitConverter.ToString(data), BitConverter.ToString(modem.Written.ToArray()));
            link.Close();
        }

        // ---- the window
        static MainWindow window;
        static List<PortInfo> ports;
        static readonly PortInfo Com3 = new PortInfo { Name = "COM3", Label = "COM3  Bluetooth link" },
            Com7 = new PortInfo { Name = "COM7", Label = "COM7  USB-SERIAL CH340  (1A86:7523)" };

        static MainWindow Make(bool license = false)
        {
            if (!license && !File.Exists(Path.Combine(folder, Settings.File))) new Settings { HideLicense = true }.Save(folder);
            ports = ports ?? new List<PortInfo>();
            ports.Clear();
            ports.Add(Com3); ports.Add(Com7);
            window = new MainWindow(folder, () => (IPort)cable ?? modem, () => new List<PortInfo>(ports)) { WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -5000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            Until(() => window.PortBox.Items.Count == 2);
            return window;
        }

        static void Pump()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(2);
        }
        static void Until(Func<bool> test, int seconds = 5)
        {
            var clock = Stopwatch.StartNew();
            while (!test())
            {
                True(clock.Elapsed.TotalSeconds < seconds, "waited too long. Status: " + (window == null ? "" : window.StatusText.Text + "\n" + (window.View.Text.Length < 2000 ? window.View.Text : "")));
                Pump();
            }
        }
        static void Pause(int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) Pump(); }

        static void Online()
        {
            window.SelectPort("COM7");
            window.ConnectClick();
            Until(() => window.State == State.On);
        }
        static string Screen { get { return window.View.Text; } }
        static string Status { get { return window.StatusText.Text; } }
        static void Click(System.Windows.Controls.Primitives.ButtonBase b)
        {
            True(b.IsEnabled, b.Content + " is disabled");
            var c = b as CheckBox;
            if (c != null) c.IsChecked = c.IsChecked != true;
            b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }
        static void Type(string s) { window.CommandBox.Text = s; Click(window.SendButton); }
        static void Fill(string delay, params string[] commands)
        {
            var q = new Sequence();
            foreach (string c in commands) q.Lines.Add(new Step { Command = c, Delay = delay });
            window.PutSequence(q);
        }

        public static void Window_starts_clean()
        {
            Make();
            Action clean = () => Same("-1 9600 8N1 CR+LF Off True False", window.PortBox.SelectedIndex + " " + window.BaudBox.Text + " " + window.Format + " " +
                window.EndingBox.SelectedItem + " " + window.State + " " + window.StartButton.IsEnabled + " " + window.NextButton.IsEnabled);
            clean();
            Click(window.ConnectButton);
            Same("Select a COM port first", Status);
            Online();
            window.BaudBox.Text = "115200";
            window.LineChanged();
            Until(() => modem.Settings == "115200 8N1");
            window.ParityBox.SelectedItem = "Even";
            Until(() => modem.Settings == "115200 8E1");
            window.DataBox.SelectedItem = "7"; window.ParityBox.SelectedItem = "Odd"; window.StopBitsBox.SelectedItem = "2";
            Until(() => modem.Settings == "115200 7O2");
            window.Close();
            string saved = File.ReadAllText(Path.Combine(folder, Settings.File));
            True(!saved.Contains("COM7") && !saved.Contains("115200"), saved);
            Same(false, modem.IsOpen);
            Make();
            clean();
        }

        public static void Window_send_receive_and_view()
        {
            Make();
            Online();
            Type("AT");
            Until(() => Screen.Contains("OK"));
            string time = @"\d\d-\d\d-\d{4}, \d\d:\d\d:\d\d\.\d\d ";
            True(Regex.IsMatch(Screen, time + "<- AT\n" + time + "-> OK\n$"), Screen);
            Same("", window.CommandBox.Text);
            Click(window.ShowTime);
            True(Screen.EndsWith("<- AT\nOK\n"));
            Click(window.ShowCrLf);
            True(Screen.EndsWith("<- AT<CR><LF>\nOK<CR><LF>\n"));
            Click(window.ShowSent);
            True(!Screen.Contains("AT"));
            Click(window.ShowHex);
            True(Screen.EndsWith("4F 4B 0D 0A\n"));
            window.Clear();
            Same("", Screen);
        }

        public static void Window_unfinished_line_shows_at_once()
        {
            Make();
            Online();
            Click(window.ShowTime);
            window.Clear();
            modem.Feed("log");
            Until(() => Screen == "log");
            modem.Feed("in: ");
            Until(() => Screen == "login: ");
            modem.Feed("ok\r\nnext");
            Until(() => Screen == "login: ok\nnext");
            window.Redraw();
            Same("login: ok\nnext", Screen);
            Type("x");
            Until(() => Screen == "login: ok\nnext\n<- x\n");
        }

        public static void Window_messages_for_mistakes()
        {
            Make();
            Click(window.SendButton);
            Same("Connect to a COM port first", Status);
            Online();
            Click(window.SendHex);
            Same(false, window.EndingBox.IsEnabled);
            Type("zz");
            True(Status.Contains("not hex"));
            Same("zz", window.CommandBox.Text);
            Type("01 03");
            Until(() => Screen.Contains("<- 01 03"));
            Same("\x01\x03", modem.Sent);
            window.BaudBox.Text = "fast";
            window.LineChanged();
            True(Status.Contains("baud rate"));
        }

        public static void Window_pins()
        {
            Make();
            Click(window.Rts);
            Online();
            Same("9600 8N1 True False", modem.Settings);
            Click(window.Dtr);
            Until(() => modem.Settings == "False False");
        }

        public static void Window_unplug_and_reconnect()
        {
            Make();
            modem.Present = false;
            window.SelectPort("COM7");
            window.ConnectClick();
            Until(() => window.State == State.Off && Status.Contains("not found"));
            modem.Present = true;
            Same(true, window.Reconnect.IsChecked);         // on from the start
            Online();
            modem.Present = false;
            Until(() => window.State == State.Waiting);
            modem.Present = true;
            Until(() => window.State == State.On);
            True(Screen.Contains("COM7 reconnected"));
            modem.Present = false;                          // Cancel while waiting: it stays closed
            Until(() => window.State == State.Waiting);
            Click(window.ConnectButton);
            Until(() => window.State == State.Off);
            modem.Present = true;
            Pause(400);
            Same(State.Off, window.State);
            Same(false, modem.IsOpen);
            Online();
            Click(window.Reconnect);
            modem.Present = false;
            Until(() => window.State == State.Off);
            Same("COM7 was disconnected", Status);
            modem.Present = true;
            Online();
            Click(window.ConnectButton);
            Until(() => window.State == State.Off);
            True(Screen.EndsWith("COM7 closed\n"));
        }

        public static void Window_port_list_keeps_the_choice()
        {
            Make();
            window.SelectPort("COM7");
            ports.Add(new PortInfo { Name = "COM12", Label = "COM12  CP210x" });
            window.Refresh();
            Until(() => Status == "Plugged in: COM12  CP210x");
            Same(Com7, window.PortBox.SelectedItem);
            ports.Remove(Com7);
            window.Refresh();
            Until(() => window.PortBox.SelectedIndex == -1);
            Same("COM7  (not plugged in)", window.PortBox.Tag);
            ports.Add(Com7);
            Until(() => window.PortBox.SelectedItem == Com7);        // by the automatic refresh
            window.Refresh();
            Until(() => Status == "3 COM ports found");
        }

        public static void Window_command_history()
        {
            Make();
            Online();
            foreach (string c in new[] { "one", "two", "two" }) Type(c);
            window.CommandBox.Text = "dra";
            var got = new List<string>();
            foreach (int step in new[] { -1, -1, -1, 1, 1, 1 }) { window.Recall(step); got.Add(window.CommandBox.Text); }
            Same("two one one two dra dra", string.Join(" ", got));
        }

        public static void Window_logs()
        {
            Make();
            Click(window.AutoLogBox);
            Online();
            Type("AT");
            Until(() => Screen.Contains("OK"));
            modem.Feed("no line end");
            Until(() => Screen.Contains("no line end"));
            string saved = Path.Combine(folder, "saved.log");
            window.WriteLog(saved);
            Same(Screen + "\n", File.ReadAllText(saved).Replace("\r\n", "\n"));
            Click(window.ConnectButton);
            Until(() => window.State == State.Off);
            string[] logs = Directory.GetFiles(Path.Combine(folder, "logs"), "COM7_*.log");
            Same(1, logs.Length);
            Same(Screen, File.ReadAllText(logs[0]).Replace("\r\n", "\n"));
        }

        public static void Flood()
        {
            Make();
            Click(window.AutoLogBox);
            Online();
            const int n = 120000;
            var s = new StringBuilder();
            for (int i = 0; i < n; i++) s.AppendFormat("line {0:000000} abcdefghijklmnopqrstuvwxyz\r\n", i);
            string all = s.ToString();
            for (int i = 0; i < all.Length; i += 4096) modem.Feed(all.Substring(i, Math.Min(4096, all.Length - i)));
            var clock = Stopwatch.StartNew();
            Until(() => window.Received == all.Length, 40);
            double speed = all.Length / clock.Elapsed.TotalSeconds;
            Console.WriteLine("      {0:0} kB/s, {1:0} MB of memory", speed / 1000, Process.GetCurrentProcess().WorkingSet64 / 1e6);
            True(speed > 500000, "slow");
            string[] shown = Screen.TrimEnd('\n').Split('\n');
            True(shown.Length >= 100000 && shown.Length <= 101001, shown.Length + " lines");
            for (int i = 0; i < shown.Length; i++) True(shown[i].EndsWith(string.Format("line {0:000000} abcdefghijklmnopqrstuvwxyz", n - shown.Length + i)), shown[i]);
            clock.Restart();
            Click(window.ShowTime);
            Pump();
            Console.WriteLine("      {0} ms to change the view of {1} lines", clock.ElapsedMilliseconds, shown.Length);
            clock.Restart();
            window.Width = 900;
            Pause(1);
            Console.WriteLine("      {0} ms to wrap them again", clock.ElapsedMilliseconds);
            Click(window.ConnectButton);
            Until(() => window.State == State.Off);
            string log = File.ReadAllText(Directory.GetFiles(Path.Combine(folder, "logs"))[0]);
            Same(n, Regex.Matches(log, "line \\d{6} abcdefghijklmnopqrstuvwxyz\r\n").Count);
        }

        public static void Framework_is_found()
        {
            True(Program.Installed() >= Program.Needed, "release " + Program.Installed());
        }

        public static void Window_autoscroll()
        {
            Make();
            Online();
            var bar = (System.Windows.Controls.Primitives.ScrollBar)((FrameworkElement)window.Content).FindName("TextBar");
            Action<int> more = n =>
            {
                long before = window.Received;
                for (int i = 0; i < n; i++) modem.Feed("line\r\n");
                Until(() => window.Received == before + 6 * n);
            };
            Action<int> wheel = d => window.View.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, d) { RoutedEvent = UIElement.MouseWheelEvent });
            more(100);
            True(bar.Maximum > 50 && bar.Value == bar.Maximum, "not at the end");
            window.Height = 900;
            Pause(50);
            Same(bar.Maximum, bar.Value);
            wheel(120);
            Same(bar.Maximum - 3, bar.Value);       // scrolling back is possible ...
            more(1);
            Same(bar.Maximum, bar.Value);           // ... until the next line arrives
            Click(window.AutoScroll);
            wheel(120);
            double at = bar.Value;
            more(20);
            Same(at, bar.Value);                    // without autoscroll the view stays
            Click(window.AutoScroll);
            Same(bar.Maximum, bar.Value);
        }

        public static void Window_select_and_copy()
        {
            Make();
            Online();
            Click(window.ShowTime);
            window.Clear();
            modem.Feed("first line\r\nsecond 日本 line\r\n" + new string('w', 300) + "\r\n");
            Until(() => window.View.Lines == 3);
            window.View.SelectAll();
            Same("first line\r\nsecond 日本 line\r\n" + new string('w', 300), window.View.SelectedText);
            FormattedText t = new FormattedText("0", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Consolas"), 14, Brushes.Black, null, TextFormattingMode.Display, 1);
            double cell = t.Width, row = Math.Ceiling(t.Height) + 1;
            window.View.Select(new Point(8 + 6 * cell, 10), new Point(8 + 11 * cell, 10 + row));     // 日 is two cells wide
            Same("line\r\nsecond 日本", window.View.SelectedText);
            window.View.Select(new Point(8 + 11 * cell, 10 + row), new Point(8 + 6 * cell, 10));     // backwards
            Same("line\r\nsecond 日本", window.View.SelectedText);
            window.View.Select(new Point(8, 10 + 2 * row), new Point(8 + 3 * cell, 10 + 3 * row));   // across a wrapped line
            True(Regex.IsMatch(window.View.SelectedText, "^w{50,}$"), window.View.SelectedText);
            window.Clear();
            Same("", window.View.SelectedText);
        }

        public static void Sequence_all_and_repeat()
        {
            Make();
            Online();
            Fill("10", "AT", "", "AT+CSQ");
            window.RepeatOn.IsChecked = true;
            window.RepeatBox.Text = "3";
            Click(window.StartButton);
            Same("Stop", window.StartButton.Content);
            Until(() => !window.Running);
            Same("Sequence finished", Status);
            Until(() => modem.Sent == "AT\r\nAT+CSQ\r\nAT\r\nAT+CSQ\r\nAT\r\nAT+CSQ\r\n");
        }

        public static void Sequence_delay()
        {
            Make();
            Online();
            Fill("200", "AT", "AT", "AT");
            var clock = Stopwatch.StartNew();
            Click(window.StartButton);
            Until(() => !window.Running);
            True(clock.ElapsedMilliseconds >= 400 && clock.ElapsedMilliseconds < 600, clock.ElapsedMilliseconds + " ms");
        }

        public static void Sequence_waits_for_the_reply()
        {
            Make();
            Online();
            Fill("10", "AT", "BAD", "AT");
            window.WaitOn.IsChecked = true;
            Click(window.StartButton);
            Until(() => !window.Running);
            Same("Sequence stopped: \"ERROR\" after \"BAD\"", Status);
            Same("AT\r\nBAD\r\n", modem.Sent);
            Fill("10", "SILENT", "AT");
            window.WaitOn.IsChecked = true;
            window.TimeoutBox.Text = "100";
            Click(window.StartButton);
            Until(() => !window.Running);
            Same("Sequence stopped: no \"OK\" after \"SILENT\" within 100 ms", Status);
            window.TimeoutBox.Text = "x";
            Click(window.StartButton);
            Same("The longest wait must be a whole number from 1", Status);
        }

        public static void Sequence_stop_and_unplug()
        {
            Make();
            Online();
            Fill("10", "AT");
            window.RepeatOn.IsChecked = true;
            window.RepeatBox.Text = "0";
            Click(window.StartButton);
            Pause(200);
            True(window.Running);
            Click(window.StartButton);
            True(!window.Running);
            Click(window.StartButton);
            window.RemoveRow(window.Rows[0]);       // deleting the active line must not break the run
            Pause(100);
            True(window.Running);
            modem.Present = false;
            Until(() => window.State == State.Waiting);
            True(!window.Running);
            modem.Present = true;
            Until(() => window.State == State.On);
            Pause(100);
            True(!window.Running);                  // the port comes back, the sequence does not go on by itself
        }

        public static void Sequence_one_by_one()
        {
            Make();
            Online();
            Fill("10", "A", "B", "C");
            window.Rows[1].On.IsChecked = false;
            Click(window.AutoSend);
            Same(false, window.StartButton.IsEnabled);
            foreach (string expected in new[] { "A\r\n", "A\r\nC\r\n", "A\r\nC\r\nA\r\n" })
            {
                Click(window.NextButton);
                Until(() => modem.Sent == expected);
            }
        }

        public static void Sequence_is_remembered()
        {
            Make();
            Fill("250", "AT", "ATI");
            Click(window.ThemeButton);
            window.Close();
            Make();
            Same("light", window.Settings.Theme);
            Same("AT 250, ATI 250", string.Join(", ", window.Rows.ConvertAll(r => r.Command.Text + " " + r.Delay.Text)));
        }

        public static void About_window()
        {
            Make(true);
            Until(() => window.About != null);
            string text = new System.Windows.Documents.TextRange(window.About.Body.ContentStart, window.About.Body.ContentEnd).Text;
            foreach (string part in new[] { Core.Version, "Free to use", "sastry-labs.github.io", "Copyright (c) 2026 Sastry Labs", "WITHOUT WARRANTY OF ANY KIND" }) True(text.Contains(part), part);
            Shoot(window.About, "about_dark");
            window.About.Close();                 // not ticked: comes back
            window.Close();
            Make(true);
            Until(() => window.About != null);
            window.About.Hide0.IsChecked = true;
            window.About.Close();
            window.Close();
            Make(true);
            Pause(300);
            True(window.About == null, "shown again");
            window.ShowAbout();                   // the button still opens it
            AboutWindow first = window.About;
            Same(true, first.Hide0.IsChecked);
            window.ShowAbout();
            Same(first, window.About);
        }

        // ---- sizes
        static void Shoot(Window w, string name)
        {
            string to = Environment.GetEnvironmentVariable("SHOTS");
            if (string.IsNullOrEmpty(to)) return;
            Pause(100);
            var root = (FrameworkElement)VisualTreeHelper.GetChild(w, 0);
            var b = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            b.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(b));
            using (var f = File.Create(Path.Combine(to, name + ".png"))) png.Save(f);
        }

        /// <summary>Every visible control must be inside the window and must not touch another one.</summary>
        static void CheckLayout(string size)
        {
            var root = (FrameworkElement)window.Content;
            var found = new List<KeyValuePair<string, Rect>>();
            Action<DependencyObject> walk = null;
            walk = o =>
            {
                var e = o as FrameworkElement;
                if (e != null && !e.IsVisible) return;
                if (e != null && e.Name == "RowScroll") return;         // its content scrolls
                if (e is Button || e is CheckBox || e is TextBox || e is ComboBox || e is TextView)
                {
                    found.Add(new KeyValuePair<string, Rect>(e.GetType().Name + " " + e.Name, e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize))));
                    True(e.ActualWidth >= e.DesiredSize.Width - e.Margin.Left - e.Margin.Right - 0.6, size + ": " + e.Name + " is squeezed");
                    return;
                }
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) walk(VisualTreeHelper.GetChild(o, i));
            };
            walk(root);
            True(found.Count > 25 || window.Side.Visibility != Visibility.Visible, "only " + found.Count + " controls");
            var all = new Rect(-0.5, -0.5, root.ActualWidth + 1, root.ActualHeight + 1);
            for (int i = 0; i < found.Count; i++)
            {
                True(all.Contains(found[i].Value), size + ": " + found[i].Key + " is outside: " + found[i].Value + " of " + all);
                for (int j = 0; j < i; j++)
                {
                    Rect r = Rect.Intersect(found[i].Value, found[j].Value);
                    True(r.IsEmpty || r.Width < 1 || r.Height < 1, size + ": " + found[i].Key + " covers " + found[j].Key);
                }
            }
        }

        public static void Sizes_of_the_window()
        {
            Make();
            Online();
            Fill("1000", "AT", "AT+CSQ", "AT+CREG?", "AT+CGATT=1", "AT+CIFSR");
            foreach (string c in new[] { "ATI", "AT+CSQ", "AT" }) { Type(c); Pause(60); }
            var got = new List<Size>();
            foreach (var size in new[] { new Size(1140, 700), new Size(840, 500), new Size(900, 600), new Size(1700, 950), new Size(2560, 1400), new Size(840, 1000), new Size(1600, 500) })
            {
                window.Width = size.Width; window.Height = size.Height;
                Pause(80);
                CheckLayout(size.ToString());
                got.Add(window.View.RenderSize);
                Shoot(window, "dark_" + size.Width + "x" + size.Height);
            }
            True(got[1].Height > 120 && got[3].Width > got[0].Width + 500 && got[3].Height > got[0].Height + 200, string.Join("; ", got));
            window.Width = 1140; window.Height = 700;
            Click(window.ThemeButton);
            Shoot(window, "light_1140x700");
            Pause(50);
            double before = window.View.ActualWidth;
            Click(window.SideButton);
            Pause(50);
            True(window.View.ActualWidth > before + 250);
            CheckLayout("no side");
            Click(window.SideButton);
            Pause(50);
            Same(before, window.View.ActualWidth);
            window.Body.ColumnDefinitions[2].Width = new GridLength(600);       // divider dragged, then the window shrinks
            Pause(50);
            True(window.Side.ActualWidth > 500);
            window.Width = 840;
            Pause(50);
            CheckLayout("dragged, small");
        }
    }
}
