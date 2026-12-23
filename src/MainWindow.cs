// The window. The layout is in MainWindow.xaml, the look of the controls in Theme.xaml.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace SastryLabs
{
    enum State { Off, Opening, On, Waiting, Closing }

    static class Program
    {
        public const int Needed = 528040;       // the release number of .NET Framework 4.8
        const string Download = "https://dotnet.microsoft.com/download/dotnet-framework/net48";

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int MessageBoxW(IntPtr owner, string text, string title, uint type);

        /// <summary>The release number of the installed .NET Framework 4.x, or 0.</summary>
        public static int Installed()
        {
            using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
            {
                object release = key == null ? null : key.GetValue("Release");
                return release is int ? (int)release : 0;
            }
        }

        // Main uses only what every .NET Framework 4 has, so that the message can appear on an old one too.
        [STAThread]
        static void Main()
        {
            if (Installed() < Needed)
            {
                int answer = MessageBoxW(IntPtr.Zero, "This app needs .NET Framework 4.8, a free part of Windows from Microsoft. It is not installed on this PC.\n\n"
                    + "Open the Microsoft download page now?\n\n"
                    + "Yes: open the page. Download the \"Runtime\", install it, then start this app again.\n"
                    + "No: try to start the app anyway.", "Sastry Labs Serial Monitor", 0x10034);      // yes and no, warning sign, in front
                if (answer == 6)
                {
                    try { Process.Start(Download); }
                    catch (System.ComponentModel.Win32Exception) { MessageBoxW(IntPtr.Zero, "The page could not be opened. Its address is:\n\n" + Download, "Sastry Labs Serial Monitor", 0x10040); }
                    return;
                }
            }
            try { Run(); }
            catch (Exception e)
            {
                MessageBoxW(IntPtr.Zero, "The app could not start or had to stop.\n\n" + e.GetBaseException().Message, "Sastry Labs Serial Monitor", 0x10010);
                Environment.Exit(1);
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Run()
        {
            var app = new Application();
            var window = new MainWindow(Core.DataFolder(), () => new WindowsPort(), PortInfo.List);
            app.DispatcherUnhandledException += (s, e) =>
            {
                window.Status("Internal error: " + e.Exception.Message, "Bad");
                e.Handled = true;
            };
            app.Run(window);
        }
    }

    static class Look
    {
        // name, light theme, dark theme
        static readonly string[][] Colours = {
            new[] { "Window", "#eef0f3", "#1b1d21" }, new[] { "Panel", "#f8f9fa", "#22252a" }, new[] { "Field", "#ffffff", "#141619" },
            new[] { "Line", "#c9ced6", "#3a3e45" }, new[] { "Text", "#22252a", "#e4e6ea" }, new[] { "Muted", "#5e646e", "#9ba1ab" },
            new[] { "Blue", "#1f6fb8", "#2670b5" }, new[] { "BlueHover", "#185a96", "#2f80ca" }, new[] { "Hover", "#e2e6eb", "#30343a" },
            new[] { "Good", "#3b6d11", "#97c459" }, new[] { "Warn", "#854f0b", "#ef9f27" }, new[] { "Bad", "#b3261e", "#f28b82" },
            new[] { "Tx", "#185fa5", "#85b7eb" }, new[] { "Selection", "#b5d4f4", "#1f4e79" } };

        public static void Apply(Window w, bool dark)
        {
            foreach (string[] c in Colours)
            {
                var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c[dark ? 2 : 1]));
                b.Freeze();
                w.Resources[c[0]] = b;
            }
            IntPtr handle = new WindowInteropHelper(w).Handle;
            int on = dark ? 1 : 0;
            if (handle != IntPtr.Zero) DwmSetWindowAttribute(handle, 20, ref on, 4);        // dark title bar
        }

        public static void Prepare(Window w, string title)
        {
            w.Title = title;
            using (Stream s = typeof(Look).Assembly.GetManifestResourceStream("icon.ico"))
                w.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            w.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(Core.Resource("Theme.xaml")));
            w.FontFamily = new FontFamily("Segoe UI");
            w.FontSize = 13;
            w.UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(w, TextFormattingMode.Display);
            w.SetResourceReference(Control.BackgroundProperty, "Window");
            w.SetResourceReference(Control.ForegroundProperty, "Text");
        }

        [DllImport("dwmapi")]
        static extern int DwmSetWindowAttribute(IntPtr window, int what, ref int value, int size);
    }

    /// <summary>Name, links and license, shown at the start until "Don't show again" is ticked.</summary>
    class AboutWindow : Window
    {
        public readonly CheckBox Hide0 = new CheckBox { Content = "Don't show again" };
        public readonly TextBlock Body = new TextBlock { TextWrapping = TextWrapping.Wrap };

        public AboutWindow(MainWindow main, bool dark)
        {
            Look.Prepare(this, "About " + Core.Name);
            Look.Apply(this, dark);
            SourceInitialized += (s, e) => Look.Apply(this, dark);
            Width = 620; Height = 480; MinWidth = 420; MinHeight = 260;
            Owner = main;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            Body.Inlines.Add(new System.Windows.Documents.Run(Core.Name + " " + Core.Version + "\n") { FontSize = 16, FontWeight = FontWeights.SemiBold });
            Body.Inlines.Add(new System.Windows.Documents.Run("By Sastry Labs:  "));
            AddLink(Core.Website);
            Body.Inlines.Add(new System.Windows.Documents.Run("\nSource code and new versions:  "));
            AddLink(Core.Source);
            Body.Inlines.Add(new System.Windows.Documents.Run("\n"));
            for (int i = 0; i < Core.LicensePoints.Length; i++)
            {
                Body.Inlines.Add(new System.Windows.Documents.Run("\n" + (i + 1) + ")  " + Core.LicensePoints[i][0] + "\n") { FontWeight = FontWeights.SemiBold });
                Body.Inlines.Add(new System.Windows.Documents.Run(Core.LicensePoints[i][1] + "\n"));
            }
            Body.Inlines.Add(new System.Windows.Documents.Run("\nLicense text\n") { FontWeight = FontWeights.SemiBold });
            Body.Inlines.Add(new System.Windows.Documents.Run(Core.Resource("LICENSE").Trim()));

            var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 10, 2, 10),
                Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = Body } };
            Body.Margin = new Thickness(0, 0, 10, 0);
            frame.SetResourceReference(Border.BorderBrushProperty, "Line");
            frame.SetResourceReference(Border.BackgroundProperty, "Field");
            var close = new Button { Content = "Close", Width = 90, IsDefault = true, IsCancel = true };
            close.SetResourceReference(StyleProperty, "Main");
            close.Click += (s, e) => Close();
            Hide0.IsChecked = main.Settings.HideLicense;
            var low = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(close, Dock.Right);
            low.Children.Add(close);
            low.Children.Add(Hide0);
            var all = new DockPanel { Margin = new Thickness(12) };
            DockPanel.SetDock(low, Dock.Bottom);
            all.Children.Add(low);
            all.Children.Add(frame);
            Content = all;
            Closing += (s, e) =>
            {
                main.Settings.HideLicense = Hide0.IsChecked == true;
                main.Settings.Save(main.Folder);
            };
        }

        void AddLink(string address)
        {
            var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(address.Replace("https://", "").TrimEnd('/'))) { ToolTip = address };
            link.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Tx");
            link.Click += (s, e) =>
            {
                try { Process.Start(address); }
                catch (System.ComponentModel.Win32Exception) { Clipboard.SetText(address); }       // no browser: at least it can be pasted
            };
            Body.Inlines.Add(link);
        }
    }

    /// <summary>One line of the command sequence.</summary>
    class Row
    {
        public readonly Grid Panel = new Grid { Margin = new Thickness(0, 2, 4, 2) };
        public readonly CheckBox On = new CheckBox();
        public readonly TextBox Command = new TextBox { FontFamily = new FontFamily("Consolas"), FontSize = 14 };
        public readonly TextBox Delay = new TextBox { Margin = new Thickness(4, 0, 4, 0) };

        public Row(MainWindow main, Step step)
        {
            var send = new Button { Content = "Send", Padding = new Thickness(0) };
            var delete = new Button { Content = "\u2715", Padding = new Thickness(0), Margin = new Thickness(4, 0, 0, 0) };
            AutomationProperties.SetName(On, "Send this line");
            AutomationProperties.SetName(Command, "Command of this line");
            AutomationProperties.SetName(Delay, "Delay after this line in ms");
            AutomationProperties.SetName(delete, "Delete this line");
            On.IsChecked = step.On;
            Command.Text = step.Command;
            Delay.Text = step.Delay;
            double[] widths = { 22, 0, 62, 46, 32 };
            UIElement[] parts = { On, Command, Delay, send, delete };
            for (int i = 0; i < 5; i++)
            {
                Panel.ColumnDefinitions.Add(new ColumnDefinition { Width = widths[i] == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(widths[i]) });
                Grid.SetColumn(parts[i], i);
                Panel.Children.Add(parts[i]);
            }
            send.Click += (s, e) => main.Send(Command.Text);
            delete.Click += (s, e) => main.RemoveRow(this);
            Command.KeyDown += (s, e) => { if (e.Key == Key.Enter) { main.Send(Command.Text); e.Handled = true; } };
        }

        public void Mark(bool on) { Command.SetResourceReference(Control.BorderBrushProperty, on ? "Tx" : "Line"); }
    }

    class MainWindow : Window
    {
        /// <summary>A sequence that is running.</summary>
        class Job
        {
            public struct Item { public Row Row; public string Text; public int Delay; }
            public List<Item> Steps = new List<Item>();
            public int At, Turn = 1, Passes, Timeout;
            public string Wait = "", Stop = "";
            public StringBuilder Reply;             // null: not waiting for a reply
            public Row Row;
            public Stopwatch Clock = Stopwatch.StartNew();
            public long Due;                        // the next step, or the end of the wait
        }

        public readonly Settings Settings;
        public readonly string Folder;
        public State State;
        public Link Link;
        public TextView View;
        public AboutWindow About;
        public long Sent, Received;
        public readonly List<Row> Rows = new List<Row>();
        public string LogFolderPath;

        readonly Func<IPort> factory;
        readonly Func<List<PortInfo>> listPorts;
        readonly ConcurrentQueue<Event> events = new ConcurrentQueue<Event>();
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Normal);
        readonly AutoResetEvent scanNow = new AutoResetEvent(false);
        volatile bool stopping, autoRefresh = true;
        bool asked;
        readonly Assembler assembler = new Assembler();
        List<Line> lines = new List<Line>();
        List<PortInfo> known;
        string port = "", failure = "";
        Tuple<int, string> usedLine = Tuple.Create(9600, "8N1");
        AutoLog autoLog;
        readonly List<string> history = new List<string>();
        int at;
        string draft = "";
        Job job;
        Transfer transfer;
        bool receiving;
        string sendPath = "";
        public string ReceiveFolder;
        Row nextRow;
        double sideWidth = 320;

#pragma warning disable 649              // filled by FindControls: each has the name of a control in MainWindow.xaml
        internal ComboBox PortBox, BaudBox, DataBox, ParityBox, StopBitsBox, EndingBox, ProtocolBox;
        internal Button ConnectButton, RefreshButton, SendButton, StartButton, NextButton, SideButton, ThemeButton, SequenceTab, FileTab, SendTab, ReceiveTab, BrowseButton, TransferButton;
        internal CheckBox AutoRefresh, SendHex, ShowTime, ShowSent, ShowCrLf, ShowHex, AutoScroll, Reconnect, Dtr, Rts, AutoLogBox, AutoSend, RepeatOn, WaitOn, OneK;
        internal TextBox CommandBox, RepeatBox, WaitBox, TimeoutBox, StopBox, FileBox, FirstBox;
        internal TextBlock StatusText, CountText, FileCaption, FileInfoText, ProgressText;
        internal ProgressBar Progress;
        internal DockPanel FilePanel;
        internal StackPanel RowList;
        internal Grid Body, SequencePanel;
        internal Border Side;
#pragma warning restore 649
        ColumnDefinition sideColumn;
        GridSplitter splitter;

        T Get<T>(string name) where T : class { return (T)((FrameworkElement)Content).FindName(name); }

        static bool On(ToggleButton b) { return b.IsChecked == true; }

        public MainWindow(string folder, Func<IPort> factory, Func<List<PortInfo>> listPorts)
        {
            Folder = folder; this.factory = factory; this.listPorts = listPorts;
            Settings = Settings.Load(folder);
            LogFolderPath = Settings.LogFolder != "" ? Settings.LogFolder : Path.Combine(folder, "logs");
            Look.Prepare(this, Core.Name);
            Width = 1140; Height = 700; MinWidth = 840; MinHeight = 500;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Content = XamlReader.Parse(Core.Resource("MainWindow.xaml"));
            FindControls();
            Colour();
            SourceInitialized += (s, e) => Colour();
            Connect();
            if (Settings.Sequence != null) PutSequence(Settings.Sequence);
            else for (int i = 0; i < 5; i++) AddRow(new Step());
            ShowState();
            ShowSequence();
            ReceiveFolder = Path.Combine(folder, "received");
            SetDirection(false);
            ShowSide();
            new Thread(ScanLoop) { IsBackground = true, Name = "COM port list" }.Start();
            timer.Interval = TimeSpan.FromMilliseconds(15);
            timer.Tick += (s, e) => Tick();
            timer.Start();
            ContentRendered += (s, e) => { if (!Settings.HideLicense) ShowAbout(); };
            Closing += (s, e) => Quit();
        }

        void FindControls()
        {
            foreach (var f in typeof(MainWindow).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                if (f.IsAssembly && typeof(FrameworkElement).IsAssignableFrom(f.FieldType)) f.SetValue(this, Get<object>(f.Name));
            sideColumn = Get<ColumnDefinition>("SideColumn");
            splitter = Get<GridSplitter>("Splitter");
            foreach (string b in Core.Bauds) BaudBox.Items.Add(b);
            foreach (string s in new[] { "8", "7" }) DataBox.Items.Add(s);
            foreach (string s in new[] { "None", "Even", "Odd" }) ParityBox.Items.Add(s);
            foreach (string s in new[] { "1", "2" }) StopBitsBox.Items.Add(s);
            foreach (string e in Core.Endings) EndingBox.Items.Add(e);
            BaudBox.Text = "9600";
            DataBox.SelectedIndex = ParityBox.SelectedIndex = StopBitsBox.SelectedIndex = 0;
            EndingBox.SelectedItem = "CR+LF";
            RepeatBox.Text = "1"; WaitBox.Text = "OK"; TimeoutBox.Text = "5000"; StopBox.Text = "ERROR";
            View = new TextView(Get<ScrollBar>("TextBar"));
            AutomationProperties.SetName(View, "Sent and received lines");
            Get<Grid>("TextHost").Children.Insert(0, View);
        }

        void Connect()
        {
            // connection
            PortBox.SelectionChanged += (s, e) => { var p = PortBox.SelectedItem as PortInfo; if (p != null) port = p.Name; };
            RefreshButton.Click += (s, e) => Refresh();
            AutoRefresh.Click += (s, e) => autoRefresh = On(AutoRefresh);
            BaudBox.DropDownClosed += (s, e) => LineChanged();
            BaudBox.LostKeyboardFocus += (s, e) => LineChanged();
            BaudBox.KeyDown += (s, e) => { if (e.Key == Key.Enter) LineChanged(); };
            foreach (ComboBox c in new[] { DataBox, ParityBox, StopBitsBox }) c.SelectionChanged += (s, e) => LineChanged();
            ConnectButton.Click += (s, e) => ConnectClick();
            Reconnect.Click += (s, e) => { if (Link != null) Link.Reconnect = On(Reconnect); };
            Dtr.Click += (s, e) => PinsChanged();
            Rts.Click += (s, e) => PinsChanged();
            // view
            foreach (CheckBox c in new[] { ShowTime, ShowSent, ShowCrLf }) c.Click += (s, e) => Redraw();
            ShowHex.Click += (s, e) => HexViewChanged();
            AutoScroll.Click += (s, e) => View.Stick = On(AutoScroll);
            ThemeButton.Click += (s, e) => { Settings.Theme = Settings.Theme == "dark" ? "light" : "dark"; Colour(); };
            SideButton.Click += (s, e) => ToggleSide();
            Get<Button>("AboutButton").Click += (s, e) => ShowAbout();
            Body.SizeChanged += (s, e) => FitSide();
            var menu = new ContextMenu();
            menu.Items.Add(new MenuItem { Header = "Copy", Command = ApplicationCommands.Copy, CommandTarget = View });
            menu.Items.Add(new MenuItem { Header = "Select all", Command = ApplicationCommands.SelectAll, CommandTarget = View });
            var clear = new MenuItem { Header = "Clear" };
            clear.Click += (s, e) => Clear();
            menu.Items.Add(clear);
            View.ContextMenu = menu;
            // logs
            Get<Button>("SaveLog").Click += (s, e) => SaveLog();
            Get<Button>("ClearButton").Click += (s, e) => Clear();
            Get<Button>("LogFolder").Click += (s, e) => ChooseFolder();
            Get<Button>("OpenFolder").Click += (s, e) => OpenFolder();
            AutoLogBox.Click += (s, e) => AutoLogChanged();
            // sending
            SendButton.Click += (s, e) => SendClick();
            SendHex.Click += (s, e) => EndingBox.IsEnabled = !On(SendHex);
            CommandBox.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) SendClick();
                else if (e.Key == Key.Up) Recall(-1);
                else if (e.Key == Key.Down) Recall(1);
                else return;
                e.Handled = true;
            };
            // sequence
            Get<Button>("AddLine").Click += (s, e) => { AddRow(new Step()); Get<ScrollViewer>("RowScroll").ScrollToEnd(); };
            Get<Button>("LoadButton").Click += (s, e) => LoadClick();
            Get<Button>("SaveButton").Click += (s, e) => SaveClick();
            AutoSend.Click += (s, e) => ShowSequence();
            StartButton.Click += (s, e) => StartClick();
            NextButton.Click += (s, e) => SendNext();
            // side bar and file transfer
            SequenceTab.Click += (s, e) => PickPanel(SequencePanel);
            FileTab.Click += (s, e) => PickPanel(FilePanel);
            SendTab.Click += (s, e) => SetDirection(false);
            ReceiveTab.Click += (s, e) => SetDirection(true);
            BrowseButton.Click += (s, e) => BrowseClick();
            FileBox.TextChanged += (s, e) => FileChanged();
            ProtocolBox.SelectionChanged += (s, e) => ProtocolChanged();
            TransferButton.Click += (s, e) => TransferClick();
            FilePanel.PreviewDragOver += (s, e) =>
            {
                e.Effects = transfer == null && Dropped(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            FilePanel.PreviewDrop += (s, e) =>
            {
                string file = Dropped(e);
                e.Handled = true;
                if (file == null || transfer != null) return;
                SetDirection(false);
                FileBox.Text = file;
            };
        }

        // ---- look
        public void Colour()
        {
            bool dark = Settings.Theme == "dark";
            Look.Apply(this, dark);
            if (About != null) Look.Apply(About, dark);
            View.Colours((Brush)Resources["Field"], (Brush)Resources["Selection"], new Dictionary<SastryLabs.Tag, Brush> {
                { SastryLabs.Tag.Time, (Brush)Resources["Muted"] }, { SastryLabs.Tag.Info, (Brush)Resources["Muted"] }, { SastryLabs.Tag.Tx, (Brush)Resources["Tx"] },
                { SastryLabs.Tag.Rx, (Brush)Resources["Text"] }, { SastryLabs.Tag.Special, (Brush)Resources["Warn"] } });
            ThemeButton.Content = dark ? "\uE706" : "\uE708";     // sun, moon
            Hint(ThemeButton, dark ? "Light theme" : "Dark theme");
        }

        static void Hint(Button b, string text)
        {
            b.ToolTip = text;
            AutomationProperties.SetName(b, text);
        }

        public void ToggleSide()
        {
            bool hide = Side.Visibility == Visibility.Visible;
            if (hide) sideWidth = sideColumn.ActualWidth;
            Side.Visibility = splitter.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
            Body.ColumnDefinitions[1].Width = new GridLength(hide ? 0 : 8);
            sideColumn.Width = new GridLength(hide ? 0 : sideWidth);
            ShowSide();
            FitSide();
        }

        /// <summary>The icons at the right: opens a panel, or hides it if it is already open.</summary>
        void PickPanel(FrameworkElement panel)
        {
            bool open = Side.Visibility == Visibility.Visible;
            if (open && panel.Visibility == Visibility.Visible) { ToggleSide(); return; }
            SequencePanel.Visibility = panel == SequencePanel ? Visibility.Visible : Visibility.Collapsed;
            FilePanel.Visibility = panel == FilePanel ? Visibility.Visible : Visibility.Collapsed;
            if (open) ShowSide();
            else ToggleSide();
        }

        void ShowSide()
        {
            bool open = Side.Visibility == Visibility.Visible;
            SideButton.Content = open ? "\uE76C" : "\uE76B";       // to the right, to the left
            Hint(SideButton, open ? "Hide the panel" : "Show the panel");
            Mark(SequenceTab, open && SequencePanel.Visibility == Visibility.Visible);
            Mark(FileTab, open && FilePanel.Visibility == Visibility.Visible);
        }

        static void Mark(Button b, bool chosen)
        {
            if (chosen)
            {
                b.SetResourceReference(BackgroundProperty, "Hover");
                b.SetResourceReference(ForegroundProperty, "Tx");
                b.SetResourceReference(BorderBrushProperty, "Tx");
            }
            else { b.ClearValue(BackgroundProperty); b.ClearValue(ForegroundProperty); b.ClearValue(BorderBrushProperty); }
            AutomationProperties.SetItemStatus(b, chosen ? "selected" : "");
        }

        /// <summary>Keeps both parts usable when the window shrinks or the divider is dragged.</summary>
        void FitSide()
        {
            if (Side.Visibility != Visibility.Visible) { sideColumn.MinWidth = 0; sideColumn.MaxWidth = double.PositiveInfinity; return; }
            double most = Math.Max(300, Body.ActualWidth - 8 - 46 - 420);
            sideColumn.MinWidth = 300;
            sideColumn.MaxWidth = most;
        }

        public void Status(string text, string colour = "Muted")
        {
            StatusText.Text = text;
            StatusText.ToolTip = text == "" ? null : text;
            StatusText.SetResourceReference(TextBlock.ForegroundProperty, colour);
        }

        public void ShowAbout()
        {
            if (About == null)
            {
                About = new AboutWindow(this, Settings.Theme == "dark");
                About.Closed += (s, e) => About = null;
                About.Show();
            }
            else About.Activate();
        }

        // ---- the port list

        /// <summary>Looks for ports in its own thread, because Windows can take a while to answer.</summary>
        void ScanLoop()
        {
            bool first = true;
            while (!stopping)
            {
                bool now = !first && scanNow.WaitOne(1000);
                if (now || first || autoRefresh)
                {
                    try { events.Enqueue(new Event { Kind = Kind.Ports, Ports = listPorts() }); }
                    catch (Exception e) { events.Enqueue(new Event { Kind = Kind.ScanFailed, Text = e.Message }); }     // a driver fault must not end the refresh
                }
                first = false;
            }
        }

        public void Refresh() { asked = true; scanNow.Set(); }

        void ShowPorts(List<PortInfo> found)
        {
            if (known != null)
            {
                string plugged = Missing(found, known), gone = Missing(known, found);
                if (plugged != "") Status("Plugged in: " + plugged, "Good");
                else if (gone != "") Status("Unplugged: " + gone, "Warn");
                else if (asked) Status(found.Count + " COM port" + (found.Count == 1 ? "" : "s") + " found");
            }
            asked = false;
            if (known != null && string.Join("\n", known) == string.Join("\n", found)) return;
            known = found;
            string keep = port;                 // changing the list clears the selection
            PortBox.Items.Clear();
            foreach (PortInfo p in found) PortBox.Items.Add(p);
            PortBox.Tag = keep == "" ? "Select a COM port" : keep + "  (not plugged in)";
            SelectPort(keep);
        }

        static string Missing(List<PortInfo> all, List<PortInfo> from)
        {
            var list = new List<string>();
            foreach (PortInfo p in all) if (!from.Exists(q => q.Name == p.Name)) list.Add(p.Label);
            return string.Join(", ", list);
        }

        public void SelectPort(string name)
        {
            foreach (PortInfo p in PortBox.Items) if (p.Name == name) PortBox.SelectedItem = p;
        }

        // ---- connection

        /// <summary>Data bits, parity and stop bits in the usual short form, such as 8N1.</summary>
        public string Format { get { return (string)DataBox.SelectedItem + ((string)ParityBox.SelectedItem)[0] + StopBitsBox.SelectedItem; } }

        Tuple<int, string> LineSettings()
        {
            int baud;
            if (int.TryParse(BaudBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out baud) && baud >= 50 && baud <= 20000000)
                return Tuple.Create(baud, Format);
            Status("The baud rate must be a number, for example 9600", "Bad");
            return null;
        }

        public void LineChanged()
        {
            if (Link == null || State != State.On && State != State.Waiting) return;
            var line = LineSettings();
            if (line == null || line.Equals(usedLine)) return;
            usedLine = line;
            Link.SetLine(line.Item1, line.Item2);
        }

        void PinsChanged() { if (Link != null) Link.SetPins(On(Dtr), On(Rts)); }

        public void ConnectClick()
        {
            if (Link != null)
            {
                SetState(State.Closing);
                Link.Close();
                return;
            }
            if (port == "") { Status("Select a COM port first", "Bad"); return; }
            var line = LineSettings();
            if (line == null) return;
            usedLine = line;
            Link = new Link(port, line.Item1, line.Item2, On(Dtr), On(Rts), On(Reconnect), factory, events);
            SetState(State.Opening);
            Link.Start();
        }

        void SetState(State s) { State = s; ShowState(); }

        void ShowState()
        {
            ConnectButton.Content = State == State.Off ? "Connect" : State == State.On ? "Disconnect" : State == State.Closing ? "Closing..." : "Cancel";
            ConnectButton.IsEnabled = State != State.Closing;
            PortBox.IsEnabled = State == State.Off;
            foreach (ComboBox c in new[] { BaudBox, DataBox, ParityBox, StopBitsBox }) c.IsEnabled = transfer == null;
            if (State == State.Off) Status("Not connected");
            else if (State == State.Opening) Status("Opening " + port + "...");
            else if (State == State.On) Status("Connected to " + port + ", " + usedLine.Item1 + " " + usedLine.Item2, "Good");
            else if (State == State.Waiting) Status(port + " was disconnected. Waiting for it to come back...", "Warn");
            else Status("Closing the port...");
        }

        // ---- events from the threads
        void Tick()
        {
            var done = new List<Line>();
            int size = 0;
            bool any = false;
            Event e;
            while (size < 262144 && events.TryDequeue(out e))       // then let the window breathe
            {
                if (e.Link != null && e.Link != Link) continue;     // from a connection that is already gone
                if (e.Kind == Kind.Ports) { ShowPorts(e.Ports); continue; }
                if (e.Kind == Kind.ScanFailed) { Status("The COM ports can't be listed: " + e.Text, "Bad"); continue; }
                any = true;
                if (e.Kind == Kind.Rx)
                {
                    size += e.Data.Length;
                    Received += e.Data.Length;
                    assembler.Receive(e.Time, e.Data, done);
                    SequenceReply(e.Data);
                }
                else if (e.Kind == Kind.Tx)
                {
                    Sent += e.Data.Length;
                    assembler.Flush(done);
                    done.Add(new Line(e.Time, SastryLabs.Tag.Tx, e.Data, e.Flag));
                }
                else PortEvent(e, done);
            }
            if (any)
            {
                Show(done);
                CountText.Text = string.Format(CultureInfo.InvariantCulture, "Sent {0:N0} bytes, received {1:N0} bytes", Sent, Received);
            }
            if (job != null && job.Clock.ElapsedMilliseconds >= job.Due) SequenceDue();
        }

        void Info(string text, DateTime time, List<Line> done)
        {
            assembler.Flush(done);
            done.Add(new Line(time, SastryLabs.Tag.Info, Encoding.UTF8.GetBytes(text)));
        }

        void PortEvent(Event e, List<Line> done)
        {
            switch (e.Kind)
            {
                case Kind.Open:
                    if (State != State.Closing) SetState(State.On);
                    if (On(AutoLogBox) && autoLog == null) OpenLog();
                    Info(port + (e.Flag ? " reconnected, " : " opened, ") + Link.Baud + " " + Link.Format, e.Time, done);
                    break;
                case Kind.Failed:
                    failure = e.Text;
                    break;
                case Kind.Progress:
                    if (e.Transfer == transfer) ShowProgress();
                    break;
                case Kind.Transferred:
                    if (e.Transfer == transfer) TransferEnded(e.Flag, e.Text, e.Time, done);
                    break;
                case Kind.Lost:
                    if (transfer != null) TransferEnded(false, "the port was disconnected", e.Time, done);
                    StopSequence("Sequence stopped: the port was disconnected");
                    if (Link.Reconnect && State != State.Closing) SetState(State.Waiting);
                    else failure = port + " was disconnected";
                    Info(port + " was disconnected", e.Time, done);
                    break;
                case Kind.Closed:
                    bool wasOpen = (State == State.On || State == State.Closing) && failure == "";
                    if (transfer != null) TransferEnded(false, "the port was closed", e.Time, done);
                    Link = null;
                    StopSequence("");
                    SetState(State.Off);
                    if (failure != "") Status(failure, "Bad");
                    failure = "";
                    if (wasOpen) Info(port + " closed", e.Time, done);
                    else assembler.Flush(done);
                    Show(done);
                    done.Clear();
                    CloseLog();
                    break;
                case Kind.Unsent:
                    StopSequence("");
                    Status(e.Text, "Bad");
                    Info(e.Text, e.Time, done);
                    break;
                case Kind.Note:
                    ShowState();
                    Info(e.Text, e.Time, done);
                    break;
            }
        }

        // ---- the big window
        ViewOptions Options()
        {
            return new ViewOptions { Timestamp = On(ShowTime), Sent = On(ShowSent), CrLf = On(ShowCrLf), Hex = On(ShowHex) };
        }

        /// <summary>Adds complete lines to the screen and the log, then shows the line that is still being received.</summary>
        void Show(List<Line> done)
        {
            Log(done);
            lines.AddRange(done);
            if (lines.Count > TextView.MaxLines + 1000) lines.RemoveRange(0, lines.Count - TextView.MaxLines);
            Draw(done);
        }

        void Draw(List<Line> list)
        {
            ViewOptions o = Options();
            var parts = new List<List<Part>>();
            foreach (Line line in list)
            {
                List<Part> p = Core.Render(line, o);
                if (p != null) parts.Add(p);
            }
            Line open = assembler.Open;
            View.Append(parts, open == null ? null : Core.Render(open, o));
        }

        public void Redraw()
        {
            View.Clear();
            Draw(lines);
        }

        void HexViewChanged()
        {
            var done = new List<Line>();
            assembler.Flush(done);
            assembler.Hex = On(ShowHex);
            Log(done);
            lines.AddRange(done);
            Redraw();
        }

        public void Clear()
        {
            var done = new List<Line>();
            assembler.Flush(done);
            Log(done);
            lines.Clear();
            View.Clear();
            Sent = Received = 0;
            CountText.Text = "";
        }

        // ---- logs
        void Log(List<Line> list)
        {
            if (autoLog == null || list.Count == 0) return;
            try { autoLog.Write(Text(list)); }
            catch (Exception e)
            {
                if (!Core.IsFileError(e)) throw;
                AutoLogBox.IsChecked = false;
                CloseLog();
                Status("Auto log stopped: " + e.Message, "Bad");
            }
        }

        string Text(List<Line> list)
        {
            ViewOptions o = Options();
            var s = new StringBuilder();
            foreach (Line line in list) s.Append(Core.Plain(line, o));
            return s.ToString();
        }

        void OpenLog()
        {
            try
            {
                autoLog = new AutoLog(LogFolderPath, port);
                Status("Logging to " + autoLog.Path, "Good");
            }
            catch (Exception e)
            {
                if (!Core.IsFileError(e)) throw;
                AutoLogBox.IsChecked = false;
                Status("The log file can't be created: " + e.Message, "Bad");
            }
        }

        void CloseLog()
        {
            if (autoLog == null) return;
            try { autoLog.Close(); }
            catch (IOException) { }
            autoLog = null;
        }

        public void AutoLogChanged()
        {
            if (!On(AutoLogBox))
            {
                if (autoLog != null) Status("Log saved: " + autoLog.Path, "Good");
                CloseLog();
            }
            else if (State == State.On || State == State.Waiting) OpenLog();
            else Status("A log file starts when you connect. Folder: " + LogFolderPath);
        }

        void ChooseFolder()
        {
            string folder = FolderPicker.Show(this, "Folder for the auto log files", Directory.Exists(LogFolderPath) ? LogFolderPath : Folder);
            if (folder == null) return;
            LogFolderPath = Settings.LogFolder = folder;
            Status("Auto log folder: " + folder);
            if (autoLog != null) { CloseLog(); OpenLog(); }
        }

        void OpenFolder()
        {
            try
            {
                Directory.CreateDirectory(LogFolderPath);
                Process.Start("explorer.exe", "\"" + LogFolderPath.TrimEnd('\\') + "\"");
            }
            catch (Exception e)
            {
                if (!Core.IsFileError(e) && !(e is System.ComponentModel.Win32Exception)) throw;
                Status("The folder can't be opened: " + e.Message, "Bad");
            }
        }

        void SaveLog()
        {
            var d = new SaveFileDialog { Title = "Save log", DefaultExt = ".log", Filter = "Log file|*.log|Text file|*.txt|All files|*.*",
                FileName = (port == "" ? "log" : port) + "_" + DateTime.Now.ToString("dd-MM-yyyy_HH-mm-ss", CultureInfo.InvariantCulture) + ".log" };
            if (d.ShowDialog(this) == true) WriteLog(d.FileName);
        }

        public void WriteLog(string path)
        {
            var all = new List<Line>(lines);
            if (assembler.Open != null) all.Add(assembler.Open);
            try
            {
                File.WriteAllText(path, Text(all), new UTF8Encoding(false));
                Status("Saved " + path, "Good");
            }
            catch (Exception e)
            {
                if (!Core.IsFileError(e)) throw;
                Status("The log can't be saved: " + e.Message, "Bad");
            }
        }

        // ---- sending

        /// <summary>True if the text was handed to the port.</summary>
        public bool Send(string text)
        {
            if (State != State.On) { Status("Connect to a COM port first", "Bad"); return false; }
            if (transfer != null) { Status("Wait until the file transfer has finished, or cancel it", "Bad"); return false; }
            try
            {
                Link.Write(Core.Encode(text, (string)EndingBox.SelectedItem, On(SendHex)), On(SendHex));
                return true;
            }
            catch (FormatException e)
            {
                Status(e.Message, "Bad");
                return false;
            }
        }

        public void SendClick()
        {
            string text = CommandBox.Text;
            if (!Send(text)) return;
            if (text != "" && (history.Count == 0 || history[history.Count - 1] != text)) history.Add(text);
            at = history.Count;
            draft = "";
            CommandBox.Clear();
            ShowState();
        }

        public void Recall(int step)
        {
            if (at == history.Count) draft = CommandBox.Text;
            int to = Math.Min(Math.Max(at + step, 0), history.Count);
            if (to != at)
            {
                at = to;
                CommandBox.Text = at < history.Count ? history[at] : draft;
            }
            CommandBox.CaretIndex = CommandBox.Text.Length;
        }

        // ---- command sequence
        public void AddRow(Step step)
        {
            var row = new Row(this, step);
            Rows.Add(row);
            RowList.Children.Add(row.Panel);
        }

        public void RemoveRow(Row row)
        {
            Rows.Remove(row);
            RowList.Children.Remove(row.Panel);
            if (nextRow == row) nextRow = null;
        }

        public Sequence GetSequence()
        {
            var q = new Sequence { Auto = On(AutoSend), RepeatOn = On(RepeatOn), Repeat = RepeatBox.Text, WaitOn = On(WaitOn), Wait = WaitBox.Text,
                                   Timeout = TimeoutBox.Text, Stop = StopBox.Text };
            foreach (Row r in Rows) q.Lines.Add(new Step { On = On(r.On), Command = r.Command.Text, Delay = r.Delay.Text });
            return q;
        }

        public void PutSequence(Sequence q)
        {
            while (Rows.Count > 0) RemoveRow(Rows[0]);
            foreach (Step s in q.Lines) AddRow(s);
            AutoSend.IsChecked = q.Auto; RepeatOn.IsChecked = q.RepeatOn; WaitOn.IsChecked = q.WaitOn;
            RepeatBox.Text = q.Repeat; WaitBox.Text = q.Wait; TimeoutBox.Text = q.Timeout; StopBox.Text = q.Stop;
            if (q.Ending != null) EndingBox.SelectedItem = q.Ending;
            if (q.Hex != null) { SendHex.IsChecked = q.Hex; EndingBox.IsEnabled = !q.Hex.Value; }
            ShowSequence();
        }

        void LoadClick()
        {
            if (job != null) { Status("Stop the sequence first", "Bad"); return; }
            var d = new OpenFileDialog { Title = "Load sequence", Filter = "Sequence or text file|*.json;*.txt|All files|*.*" };
            if (d.ShowDialog(this) != true) return;
            try
            {
                PutSequence(Sequence.Load(d.FileName));
                Status("Loaded " + d.FileName, "Good");
            }
            catch (Exception e)
            {
                if (!Core.IsFileError(e) && !(e is FormatException)) throw;
                Status("The sequence can't be loaded: " + e.Message, "Bad");
            }
        }

        void SaveClick()
        {
            var d = new SaveFileDialog { Title = "Save sequence", DefaultExt = ".json", Filter = "Sequence|*.json" };
            if (d.ShowDialog(this) != true) return;
            Sequence q = GetSequence();
            q.Ending = (string)EndingBox.SelectedItem;
            q.Hex = On(SendHex);
            try
            {
                Core.Save(d.FileName, Json.Write(q.ToJson()));
                Status("Saved " + d.FileName, "Good");
            }
            catch (Exception e)
            {
                if (!Core.IsFileError(e)) throw;
                Status("The sequence can't be saved: " + e.Message, "Bad");
            }
        }

        /// <summary>Start works with "Auto send all", Send next without it.</summary>
        public void ShowSequence()
        {
            bool auto = On(AutoSend);
            StartButton.Content = job != null ? "Stop" : "Start";
            StartButton.IsEnabled = auto || job != null;
            NextButton.IsEnabled = !auto && job == null;
            AutoSend.IsEnabled = job == null;
        }

        public bool Running { get { return job != null; } }

        List<Row> Ticked() { return Rows.FindAll(r => On(r.On) && r.Command.Text.Trim() != ""); }

        static int Number(TextBox box, string what, int low)
        {
            int n;
            if (int.TryParse(box.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out n) && n >= low && n <= 86400000) return n;
            throw new FormatException(what + " must be a whole number" + (low > 0 ? " from " + low : ""));
        }

        public void StartClick()
        {
            if (job != null) { StopSequence("Sequence stopped"); return; }
            if (State != State.On) { Status("Connect to a COM port first", "Bad"); return; }
            if (transfer != null) { Status("Wait until the file transfer has finished, or cancel it", "Bad"); return; }
            var j = new Job();
            try
            {
                foreach (Row r in Ticked())
                {
                    string text = r.Command.Text;
                    Core.Encode(text, (string)EndingBox.SelectedItem, On(SendHex));
                    j.Steps.Add(new Job.Item { Row = r, Text = text, Delay = Number(r.Delay, "The delay of \"" + text + "\"", 0) });
                }
                if (j.Steps.Count == 0) throw new FormatException("Tick at least one line that has a command");
                j.Passes = On(RepeatOn) ? Number(RepeatBox, "Repeat", 0) : 1;
                if (On(WaitOn))
                {
                    if (WaitBox.Text == "") throw new FormatException("Type the reply to wait for, for example \"OK\"");
                    j.Wait = WaitBox.Text;
                    j.Timeout = Number(TimeoutBox, "The longest wait", 1);
                    j.Stop = StopBox.Text;
                }
            }
            catch (FormatException e) { Status(e.Message, "Bad"); return; }
            job = j;
            ShowSequence();
            SequenceStep();
        }

        void SequenceStep()
        {
            Job j = job;
            if (j.At == j.Steps.Count) { j.At = 0; j.Turn++; }
            Job.Item step = j.Steps[j.At];
            if (j.Row != null) j.Row.Mark(false);
            j.Row = step.Row;
            j.Row.Mark(true);
            Status("Sequence: line " + (j.At + 1) + " of " + j.Steps.Count +
                   (j.Passes == 1 ? "" : ", turn " + j.Turn + (j.Passes == 0 ? "" : " of " + j.Passes)), "Good");
            j.Reply = j.Wait == "" ? null : new StringBuilder();
            if (!Send(step.Text)) { StopSequence(""); return; }
            j.At++;
            if (j.Reply != null) j.Due = j.Clock.ElapsedMilliseconds + j.Timeout;
            else SequenceContinue(step.Delay);
        }

        void SequenceContinue(int delay)
        {
            if (job.At == job.Steps.Count && job.Turn == job.Passes) StopSequence("Sequence finished", "Good");
            else job.Due = job.Clock.ElapsedMilliseconds + delay;
        }

        void SequenceDue()
        {
            if (job.Reply == null) SequenceStep();
            else StopSequence("Sequence stopped: no \"" + job.Wait + "\" after \"" + job.Steps[job.At - 1].Text + "\" within " + job.Timeout + " ms", "Bad");
        }

        void SequenceReply(byte[] data)
        {
            if (job == null || job.Reply == null) return;
            job.Reply.Append(Encoding.UTF8.GetString(data));
            if (job.Reply.Length > 100000) job.Reply.Remove(0, job.Reply.Length - 100000);
            string s = job.Reply.ToString();
            int good = s.IndexOf(job.Wait, StringComparison.Ordinal), bad = job.Stop == "" ? -1 : s.IndexOf(job.Stop, StringComparison.Ordinal);
            Job.Item step = job.Steps[job.At - 1];
            if (bad >= 0 && (good < 0 || bad < good)) StopSequence("Sequence stopped: \"" + job.Stop + "\" after \"" + step.Text + "\"", "Bad");
            else if (good >= 0)
            {
                job.Reply = null;
                SequenceContinue(step.Delay);
            }
        }

        void StopSequence(string text, string colour = "Muted")
        {
            if (job == null) return;
            if (job.Row != null) job.Row.Mark(false);
            job = null;
            ShowSequence();
            if (text != "") Status(text, colour);
        }

        /// <summary>Sends one ticked line and marks the one that follows.</summary>
        public void SendNext()
        {
            List<Row> rows = Ticked();
            if (rows.Count == 0) { Status("Tick at least one line that has a command", "Bad"); return; }
            int i = Math.Max(0, rows.IndexOf(nextRow));
            if (!Send(rows[i].Command.Text)) return;
            if (nextRow != null) nextRow.Mark(false);
            nextRow = rows[(i + 1) % rows.Count];
            nextRow.Mark(true);
            Status("Sent line " + (i + 1) + " of " + rows.Count + (i + 1 == rows.Count ? ". Next: the first line again" : ""), "Good");
        }

        // ---- file transfer
        static string Dropped(DragEventArgs e)
        {
            var files = e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;
            return files != null && files.Length == 1 && File.Exists(files[0]) ? files[0] : null;
        }

        static string Bytes(long n) { return n.ToString("N0", CultureInfo.InvariantCulture) + " bytes"; }

        void SetDirection(bool receive)
        {
            int keep = Math.Max(0, ProtocolBox.SelectedIndex);
            receiving = receive;
            Mark(SendTab, !receive);
            Mark(ReceiveTab, receive);
            FileCaption.Text = receive ? "Save in this folder" : "File";
            AutomationProperties.SetName(FileBox, FileCaption.Text);
            FileBox.Tag = receive ? "" : "Browse, or drop a file here";
            FileBox.Text = receive ? ReceiveFolder : sendPath;
            ProtocolBox.Items.Clear();
            ProtocolBox.Items.Add("XMODEM");
            ProtocolBox.Items.Add("YMODEM");
            if (!receive) ProtocolBox.Items.Add("None (raw bytes)");
            ProtocolBox.SelectedIndex = keep < ProtocolBox.Items.Count ? keep : 0;
            Progress.Visibility = Visibility.Collapsed;
            ProgressText.Text = "";
            FileChanged();
            ProtocolChanged();
            ShowTransfer();
        }

        void FileChanged()
        {
            string s = FileBox.Text.Trim().Trim('"');
            FileBox.ToolTip = s == "" ? null : s;
            if (receiving) { ReceiveFolder = s; FileInfoText.Text = "Existing files are never overwritten."; return; }
            sendPath = s;
            try { FileInfoText.Text = s == "" ? "" : File.Exists(s) ? Path.GetFileName(s) + ", " + Bytes(new FileInfo(s).Length) : "This file does not exist"; }
            catch (Exception e)
            {
                if (!Core.IsFileError(e)) throw;
                FileInfoText.Text = e.Message;
            }
        }

        void ProtocolChanged()
        {
            OneK.Visibility = !receiving && ProtocolBox.SelectedIndex != 2 ? Visibility.Visible : Visibility.Hidden;    // a receiver takes both sizes
        }

        void BrowseClick()
        {
            if (receiving)
            {
                string folder = FolderPicker.Show(this, "Folder for received files", Directory.Exists(ReceiveFolder) ? ReceiveFolder : Folder);
                if (folder != null) FileBox.Text = folder;
                return;
            }
            var d = new OpenFileDialog { Title = "File to send", Filter = "All files|*.*" };
            if (d.ShowDialog(this) == true) FileBox.Text = d.FileName;
        }

        public bool Transferring { get { return transfer != null; } }

        public void TransferClick()
        {
            if (transfer != null) { transfer.Cancel = true; return; }
            if (State != State.On) { Status("Connect to a COM port first", "Bad"); return; }
            if (job != null) { Status("Stop the command sequence first", "Bad"); return; }
            var t = new Transfer { Protocol = (Protocol)ProtocolBox.SelectedIndex, OneK = On(OneK), Receive = receiving, Path = receiving ? ReceiveFolder : sendPath };
            if (t.Protocol != Protocol.Raw && usedLine.Item2[0] != '8') { Status("A file transfer needs 8 data bits", "Bad"); return; }
            byte[] first = null;
            try
            {
                if (receiving) { if (t.Path == "" || !Path.IsPathRooted(t.Path)) throw new FormatException("Choose a folder for the received files"); }
                else if (t.Path == "") throw new FormatException("Choose a file to send");
                else if (!File.Exists(t.Path)) throw new FormatException("The file does not exist: " + t.Path);
                if (FirstBox.Text != "") first = Core.Encode(FirstBox.Text, (string)EndingBox.SelectedItem, On(SendHex));
            }
            catch (Exception e)
            {
                if (!(e is FormatException) && !Core.IsFileError(e)) throw;
                Status(e.Message, "Bad");
                return;
            }
            transfer = t;
            Progress.Value = 0;
            Progress.Visibility = Visibility.Visible;
            ShowTransfer();
            ShowProgress();
            Link.Start(t, first, On(SendHex));
        }

        void ShowTransfer()
        {
            bool idle = transfer == null;
            TransferButton.Content = !idle ? "Cancel" : receiving ? "Receive file" : "Send file";
            foreach (Control c in new Control[] { SendTab, ReceiveTab, FileBox, BrowseButton, ProtocolBox, OneK, FirstBox, BaudBox, DataBox, ParityBox, StopBitsBox }) c.IsEnabled = idle;
        }

        static string Speed(Transfer t)
        {
            double s = t.Clock.Elapsed.TotalSeconds;
            return s <= 0 ? "" : (t.Done / 1000.0 / s).ToString("0.0", CultureInfo.InvariantCulture) + " kB/s";
        }

        static string ProtocolName(Transfer t) { return t.Protocol == Protocol.Raw ? "raw" : (t.Protocol == Protocol.Ymodem ? "YMODEM" : "XMODEM") + (t.OneK && !t.Receive ? " 1K" : ""); }

        void ShowProgress()
        {
            Transfer t = transfer;
            string what = (receiving ? "Receiving " : "Sending ") + (t.Name == "" ? receiving ? "a file" : Path.GetFileName(t.Path) : t.Name);
            if (!t.Clock.IsRunning)
            {
                ProgressText.Text = "Waiting for the device...";
                Status(what + ": waiting for the device", "Good");
                return;
            }
            string part = Bytes(t.Done);
            if (t.Total > 0)
            {
                int percent = (int)(100 * Math.Min(t.Done, t.Total) / t.Total);
                Progress.Value = percent;
                part = percent + " %, " + t.Done.ToString("N0", CultureInfo.InvariantCulture) + " of " + Bytes(t.Total);
                Status(what + ": " + percent + " %", "Good");
            }
            else Status(what + ": " + part, "Good");
            string left = "";
            if (t.Total > 0 && t.Done > 0) left = ", " + Math.Ceiling(t.Clock.Elapsed.TotalSeconds * (t.Total - t.Done) / t.Done).ToString("0", CultureInfo.InvariantCulture) + " s left";
            ProgressText.Text = part + "\nBlock " + t.Blocks + ", " + Speed(t) + left + "\nRepeated: " + t.Repeats;
        }

        void TransferEnded(bool ok, string problem, DateTime time, List<Line> done)
        {
            Transfer t = transfer;
            transfer = null;
            ShowTransfer();
            string name = t.Name == "" ? receiving ? "file" : Path.GetFileName(t.Path) : t.Name, result;
            if (ok)
            {
                Progress.Value = 100;
                result = (receiving ? "Received " + (t.Saved.Count == 1 ? Path.GetFileName(t.Saved[0]) : t.Saved.Count + " files") : "Sent " + name)
                    + (t.Saved.Count > 1 ? "" : ", " + Bytes(t.Done) + " in " + t.Clock.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s")
                    + ", " + ProtocolName(t) + (t.Repeats > 0 ? ", repeated blocks: " + t.Repeats : "");
            }
            else
            {
                Progress.Visibility = Visibility.Collapsed;
                result = (receiving ? "Not received: " : "Not sent: ") + name + ". " + problem;
            }
            ProgressText.Text = result;
            Status(result, ok ? "Good" : "Bad");
            Info(result, time, done);
        }

        // ---- end
        void Quit()
        {
            stopping = true;
            timer.Stop();
            StopSequence("");
            Settings.Sequence = GetSequence();
            Settings.Save(Folder);
            if (Link != null)
            {
                Link.Close();
                Link.Wait(1000);
            }
            var done = new List<Line>();
            assembler.Flush(done);
            Log(done);
            CloseLog();
            if (About != null) About.Close();
        }
    }

    /// <summary>The normal Windows dialog, set to pick a folder.</summary>
    static class FolderPicker
    {
        public static string Show(Window owner, string title, string start)
        {
            var d = (IFileOpenDialog)new FileOpenDialogClass();
            try
            {
                d.SetOptions(0x20 | 0x40 | 0x800);          // folders, only real ones, that exist
                d.SetTitle(title);
                IShellItem item;
                Guid id = typeof(IShellItem).GUID;
                if (SHCreateItemFromParsingName(start.TrimEnd('\\') + "\\", IntPtr.Zero, ref id, out item) == 0) d.SetFolder(item);
                if (d.Show(new WindowInteropHelper(owner).Handle) != 0) return null;
                d.GetResult(out item);
                string path;
                item.GetDisplayName(0x80058000, out path);
                return path;
            }
            finally { Marshal.ReleaseComObject(d); }
        }

        [DllImport("shell32", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid id, out IShellItem item);

        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        class FileOpenDialogClass { }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler();
            void GetParent();
            void GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        }

        [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes(); void SetFileTypeIndex(); void GetFileTypeIndex(); void Advise(); void Unadvise();
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetResult(out IShellItem item);
        }
    }
}
