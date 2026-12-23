// Everything except the window: lines, text, hex, logs, sequences and settings.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

[assembly: AssemblyTitle("Sastry Labs Serial Monitor")]
[assembly: AssemblyProduct("Sastry Labs Serial Monitor")]
[assembly: AssemblyCompany("Sastry Labs")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Sastry Labs, MIT License")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: AssemblyInformationalVersion("1.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace SastryLabs
{
    enum Tag { Time, Info, Tx, Rx, Special }

    struct Part
    {
        public string Text;
        public Tag Tag;
        public Part(string text, Tag tag) { Text = text; Tag = tag; }
    }

    struct ViewOptions
    {
        public bool Timestamp, Sent, CrLf, Hex;
    }

    /// <summary>One line on the screen. Kind is Rx, Tx or Info.</summary>
    class Line
    {
        public DateTime Time;
        public Tag Kind;
        public byte[] Raw;
        public bool Hex;
        public Line(DateTime time, Tag kind, byte[] raw, bool hex = false) { Time = time; Kind = kind; Raw = raw; Hex = hex; }
    }

    /// <summary>Collects received bytes into lines. The time of a line is the time of its first byte.
    /// A line ends at LF, CR or CR LF. In hex view a pause ends it instead, because binary data has no line ends.</summary>
    class Assembler
    {
        public const int Max = 2000;
        static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(30);
        public bool Hex;
        readonly List<byte> raw = new List<byte>();
        DateTime start, last;

        /// <summary>The line that is still being received, or null.</summary>
        public Line Open { get { return raw.Count == 0 ? null : new Line(start, Tag.Rx, raw.ToArray()); } }

        public void Receive(DateTime t, byte[] data, List<Line> done)
        {
            if (Hex && t - last > Gap) Flush(done);
            foreach (byte b in data)
            {
                // A CR may be the first half of a CR LF, so it ends the line only when something else follows.
                if (!Hex && raw.Count > 0 && raw[raw.Count - 1] == 13 && b != 13 && b != 10) Flush(done);
                if (raw.Count == Max) Flush(done);
                if (raw.Count == 0) start = t;
                raw.Add(b);
                if (!Hex && b == 10) Flush(done);
            }
            last = t;
        }

        public void Flush(List<Line> done)
        {
            Line line = Open;
            if (line != null) done.Add(line);
            raw.Clear();
        }
    }

    static class Core
    {
        public const string Name = "Sastry Labs Serial Monitor";
        public const string Version = "1.0.0";
        public const string Website = "https://sastry-labs.github.io/";
        public const string Source = "https://github.com/sastry-labs/sastry-labs-serial-monitor";
        public static readonly string[] Bauds = { "9600", "19200", "38400", "57600", "115200", "230400", "460800", "921600" };
        public static readonly string[] Formats = { "8N1", "8E1", "8O1", "8N2", "7E1", "7O1" };
        public static readonly string[] Endings = { "None", "LF", "CR", "CR+LF" };
        static readonly string[] EndingText = { "", "\n", "\r", "\r\n" };

        public static readonly string[][] LicensePoints = {
            new[] { "Free to use", "Use it at home, at work and in commercial projects. There is nothing to pay, register or link to." },
            new[] { "Free to change and share", "You may copy, change, share and sell it, also as part of your own product." },
            new[] { "One condition", "Keep the copyright notice and the license text below with every copy or substantial part of it." },
            new[] { "No warranty", "The software is provided \"as is\". Sastry Labs is not liable for any damage or loss of data from its use." },
            new[] { "Nothing else inside", "It uses only what Windows itself provides, so no other licenses apply." } };

        public static string Resource(string name)
        {
            using (var reader = new StreamReader(typeof(Core).Assembly.GetManifestResourceStream(name), Encoding.UTF8))
                return reader.ReadToEnd();
        }

        // ---- text

        public static string Stamp(DateTime t)
        {
            return t.ToString("dd-MM-yyyy, HH:mm:ss.ff", CultureInfo.InvariantCulture);
        }

        /// <summary>The pieces of one line without its line end, or null if it is hidden.</summary>
        public static List<Part> Render(Line line, ViewOptions o)
        {
            if (line.Kind == Tag.Tx && !o.Sent) return null;
            var parts = new List<Part>();
            if (o.Timestamp) parts.Add(new Part(Stamp(line.Time) + " ", Tag.Time));
            if (line.Kind == Tag.Info)
            {
                parts.Add(new Part("-- " + Encoding.UTF8.GetString(line.Raw), Tag.Info));
                return parts;
            }
            if (line.Kind == Tag.Tx) parts.Add(new Part("<- ", Tag.Tx));
            else if (o.Timestamp) parts.Add(new Part("-> ", Tag.Rx));
            if (o.Hex || line.Hex) parts.Add(new Part(BitConverter.ToString(line.Raw).Replace('-', ' '), line.Kind));
            else Readable(line.Raw, line.Kind, o.CrLf, parts);
            return parts;
        }

        public static string Plain(Line line, ViewOptions o)
        {
            List<Part> parts = Render(line, o);
            if (parts == null) return "";
            var s = new StringBuilder();
            foreach (Part p in parts) s.Append(p.Text);
            return s.Append("\r\n").ToString();
        }

        /// <summary>UTF-8 text. Control characters and bytes that are not text are shown as &lt;hex&gt;.
        /// Without "Show CR/LF" the line end and terminal colour codes are left out.</summary>
        static void Readable(byte[] raw, Tag kind, bool all, List<Part> parts)
        {
            int end = raw.Length, from = 0;
            if (!all) while (end > 0 && (raw[end - 1] == 10 || raw[end - 1] == 13)) end--;
            var special = new StringBuilder();
            Action<int> text = to =>
            {
                if (to > from) parts.Add(new Part(Encoding.UTF8.GetString(raw, from, to - from), kind));
            };
            int i = 0;
            while (i < end)
            {
                int skip = all ? 0 : ColourCode(raw, i, end);
                int n = skip > 0 ? 0 : Character(raw, i, end);
                if (n > 0) { i += n; continue; }
                text(i);
                special.Clear();
                if (skip > 0) i += skip;
                else
                    while (i < end && Character(raw, i, end) == 0 && (all || ColourCode(raw, i, end) == 0))
                    {
                        int bad = 1;
                        if (raw[i] == 13) special.Append("<CR>");
                        else if (raw[i] == 10) special.Append("<LF>");
                        else if (raw[i] == 0xC2 && i + 1 < end && raw[i + 1] >= 0x80 && raw[i + 1] < 0xA0) { special.AppendFormat("<{0:X2}>", raw[i + 1]); bad = 2; }
                        else special.AppendFormat("<{0:X2}>", raw[i]);
                        i += bad;
                    }
                if (special.Length > 0) parts.Add(new Part(special.ToString(), Tag.Special));
                from = i;
            }
            text(end);
        }

        /// <summary>Length of the printable UTF-8 character at i, or 0.</summary>
        static int Character(byte[] d, int i, int end)
        {
            byte a = d[i];
            if (a < 0x80) return a >= 32 && a != 127 || a == 9 ? 1 : 0;
            int n = a >= 0xC2 && a <= 0xDF ? 2 : a >= 0xE0 && a <= 0xEF ? 3 : a >= 0xF0 && a <= 0xF4 ? 4 : 0;
            if (n == 0 || i + n > end) return 0;
            for (int k = 1; k < n; k++) if ((d[i + k] & 0xC0) != 0x80) return 0;
            byte b = d[i + 1];
            if (a == 0xC2 && b < 0xA0 || a == 0xE0 && b < 0xA0 || a == 0xED && b > 0x9F || a == 0xF0 && b < 0x90 || a == 0xF4 && b > 0x8F) return 0;
            if (a == 0xE2 && b == 0x80 && (d[i + 2] == 0xA8 || d[i + 2] == 0xA9)) return 0;     // Unicode line breaks
            return n;
        }

        /// <summary>Length of a terminal code such as ESC [ 0 ; 3 2 m at i, or 0.</summary>
        static int ColourCode(byte[] d, int i, int end)
        {
            if (d[i] != 27 || i + 2 >= end || d[i + 1] != '[') return 0;
            int k = i + 2;
            while (k < end && (d[k] >= '0' && d[k] <= '9' || d[k] == ';' || d[k] == '?')) k++;
            while (k < end && d[k] >= ' ' && d[k] <= '/') k++;
            return k < end && d[k] >= '@' && d[k] <= '~' ? k + 1 - i : 0;
        }

        // ---- sending

        /// <summary>"01 03 0A", "01030A" and "0x01, 0x03" are all fine. Throws FormatException with a message for the user.</summary>
        public static byte[] ParseHex(string text)
        {
            var bytes = new List<byte>();
            foreach (string part in Regex.Split(text.Trim(), @"[\s,;:]+"))
            {
                string digits = Regex.Replace(part, "^0[xX]", "");
                if (digits == "") continue;
                if (!Regex.IsMatch(digits, @"\A[0-9a-fA-F]+\z")) throw new FormatException("\"" + part + "\" is not hex. Example: 01 03 00 0A");
                if (digits.Length == 1) digits = "0" + digits;
                if (digits.Length % 2 == 1) throw new FormatException("\"" + part + "\" has an odd number of hex digits");
                for (int i = 0; i < digits.Length; i += 2) bytes.Add(Convert.ToByte(digits.Substring(i, 2), 16));
            }
            if (bytes.Count == 0) throw new FormatException("Type the bytes to send. Example: 01 03 00 0A");
            return bytes.ToArray();
        }

        /// <summary>The bytes to send. Hex is sent exactly as typed, without a line ending.</summary>
        public static byte[] Encode(string text, string ending, bool hex)
        {
            if (hex) return ParseHex(text);
            byte[] data = Encoding.UTF8.GetBytes(text + EndingText[Array.IndexOf(Endings, ending)]);
            if (data.Length == 0) throw new FormatException("Nothing to send");
            return data;
        }

        // ---- files

        /// <summary>Next to the program, so that everything moves together. If that is write-protected: the user's AppData.</summary>
        public static string DataFolder()
        {
            string here = AppDomain.CurrentDomain.BaseDirectory;
            try
            {
                using (new FileStream(Path.Combine(here, ".write_test_" + Guid.NewGuid().ToString("N")), FileMode.CreateNew,
                                      FileAccess.Write, FileShare.None, 16, FileOptions.DeleteOnClose)) { }
                return here;
            }
            catch (Exception e)
            {
                if (!IsFileError(e)) throw;
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Name);
                Directory.CreateDirectory(folder);
                return folder;
            }
        }

        public static bool IsFileError(Exception e)
        {
            return e is IOException || e is UnauthorizedAccessException || e is NotSupportedException || e is ArgumentException
                || e is System.Security.SecurityException;
        }

        public static void Save(string path, string text)
        {
            string temp = path + ".tmp";
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
    }

    /// <summary>The automatic log: a new file at each connection.</summary>
    class AutoLog
    {
        public readonly string Path;
        readonly StreamWriter file;

        public AutoLog(string folder, string port)
        {
            Directory.CreateDirectory(folder);
            string name = port + "_" + DateTime.Now.ToString("dd-MM-yyyy_HH-mm-ss", CultureInfo.InvariantCulture);
            for (int n = 1; ; n++)
            {
                Path = System.IO.Path.Combine(folder, name + (n == 1 ? "" : "_" + n) + ".log");
                if (File.Exists(Path)) continue;
                file = new StreamWriter(new FileStream(Path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
                return;
            }
        }

        public void Write(string text) { file.Write(text); file.Flush(); }
        public void Close() { file.Dispose(); }
    }

    class Step
    {
        public bool On = true;
        public string Command = "", Delay = "1000";
    }

    class Sequence
    {
        public List<Step> Lines = new List<Step>();
        public bool Auto = true, RepeatOn, WaitOn;
        public string Repeat = "1", Wait = "OK", Timeout = "5000", Stop = "ERROR";
        public string Ending;       // null and no value: not in the file, leave as it is
        public bool? Hex;

        public Dictionary<string, object> ToJson()
        {
            var lines = new List<object>();
            foreach (Step s in Lines)
                lines.Add(new Dictionary<string, object> { { "on", s.On }, { "command", s.Command }, { "delay", s.Delay } });
            var d = new Dictionary<string, object> { { "lines", lines }, { "auto", Auto }, { "repeat_on", RepeatOn }, { "repeat", Repeat },
                { "wait_on", WaitOn }, { "wait", Wait }, { "timeout", Timeout }, { "stop", Stop } };
            if (Ending != null) d["ending"] = Ending;
            if (Hex != null) d["hex"] = Hex.Value;
            return d;
        }

        /// <summary>Throws FormatException if this is not a sequence.</summary>
        public static Sequence FromJson(object json)
        {
            var d = json as Dictionary<string, object>;
            object list;
            if (d == null || !d.TryGetValue("lines", out list) || !(list is ArrayList)) throw new FormatException("This is not a saved sequence");
            var q = new Sequence();
            foreach (object x in (ArrayList)list)
            {
                var line = x as Dictionary<string, object>;
                if (line == null) throw new FormatException("This is not a saved sequence");
                q.Lines.Add(new Step { On = Json.Bool(line, "on", true), Command = Json.Text(line, "command", ""), Delay = Json.Text(line, "delay", "1000") });
            }
            q.Auto = Json.Bool(d, "auto", true);
            q.RepeatOn = Json.Bool(d, "repeat_on", false);
            q.WaitOn = Json.Bool(d, "wait_on", false);
            q.Repeat = Json.Text(d, "repeat", q.Repeat);
            q.Wait = Json.Text(d, "wait", q.Wait);
            q.Timeout = Json.Text(d, "timeout", q.Timeout);
            q.Stop = Json.Text(d, "stop", q.Stop);
            string ending = Json.Text(d, "ending", null);
            if (Array.IndexOf(Core.Endings, ending) >= 0) q.Ending = ending;
            if (d.ContainsKey("hex") && d["hex"] is bool) q.Hex = (bool)d["hex"];
            return q;
        }

        /// <summary>A saved sequence, or a text file with one command per line.</summary>
        public static Sequence Load(string path)
        {
            string text = File.ReadAllText(path, Encoding.UTF8);
            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return FromJson(Json.Parse(text));
            var q = new Sequence();
            foreach (string s in Regex.Split(text, "\r\n|\r|\n"))
                if (s.Trim() != "") q.Lines.Add(new Step { Command = s });
            return q;
        }
    }

    /// <summary>What is remembered between starts. Never the port or its settings.</summary>
    class Settings
    {
        public const string File = "Sastry_Labs_Serial_Monitor_settings.json";
        public string Theme = "dark", LogFolder = "";
        public bool HideLicense;
        public Sequence Sequence;

        public static Settings Load(string folder)
        {
            var s = new Settings();
            try
            {
                var d = Json.Parse(System.IO.File.ReadAllText(Path.Combine(folder, File))) as Dictionary<string, object>;
                if (d == null) return s;
                if (Json.Text(d, "theme", "") == "light") s.Theme = "light";
                s.HideLicense = Json.Bool(d, "hide_license", false);
                s.LogFolder = Json.Text(d, "log_folder", "");
                if (d.ContainsKey("sequence")) s.Sequence = Sequence.FromJson(d["sequence"]);
            }
            catch (FormatException) { }
            catch (Exception e) { if (!Core.IsFileError(e)) throw; }
            return s;
        }

        public void Save(string folder)
        {
            var d = new Dictionary<string, object> { { "theme", Theme }, { "hide_license", HideLicense }, { "log_folder", LogFolder } };
            if (Sequence != null) d["sequence"] = Sequence.ToJson();
            try { Core.Save(Path.Combine(folder, File), Json.Write(d)); }
            catch (Exception e) { if (!Core.IsFileError(e)) throw; }     // a write-protected folder must not get in the way
        }
    }

    static class Json
    {
        static JavaScriptSerializer Tool() { return new JavaScriptSerializer { MaxJsonLength = 50000000 }; }

        public static string Write(object o) { return Tool().Serialize(o); }

        public static object Parse(string text)
        {
            try { return Tool().DeserializeObject(text) is object[] ? null : Normal(Tool().DeserializeObject(text)); }
            catch (Exception e)
            {
                if (e is ArgumentException || e is InvalidOperationException) throw new FormatException("This is not a valid JSON file");
                throw;
            }
        }

        /// <summary>Lists as ArrayList, whatever the serializer made of them.</summary>
        static object Normal(object o)
        {
            var d = o as Dictionary<string, object>;
            if (d != null)
            {
                foreach (string k in new List<string>(d.Keys)) d[k] = Normal(d[k]);
                return d;
            }
            var a = o as object[];
            if (a == null) return o;
            var list = new ArrayList();
            foreach (object x in a) list.Add(Normal(x));
            return list;
        }

        public static bool Bool(Dictionary<string, object> d, string key, bool other)
        {
            object x;
            return d.TryGetValue(key, out x) && x is bool ? (bool)x : other;
        }

        public static string Text(Dictionary<string, object> d, string key, string other)
        {
            object x;
            return d.TryGetValue(key, out x) && (x is string || x is int || x is long || x is decimal) ? Convert.ToString(x, CultureInfo.InvariantCulture) : other;
        }
    }
}
