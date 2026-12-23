// The big window. It draws only the rows that are visible, so 100,000 lines are as fast as ten.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SastryLabs
{
    class TextView : FrameworkElement
    {
        class Item
        {
            public string Text;
            public Tag[] Tags;
            public int[] Ends;          // Tags[i] is the colour up to the character Ends[i]
            public bool Simple;         // every character is one cell wide
            public int[] Starts;        // first character of each row; null if Simple
            public int Rows;
            public long Top;            // number of rows above this line
        }

        struct Place
        {
            public long Line;
            public int At;
            public Place(long line, int at) { Line = line; At = at; }
            public static bool operator <(Place a, Place b) { return a.Line < b.Line || a.Line == b.Line && a.At < b.At; }
            public static bool operator >(Place a, Place b) { return b < a; }
        }

        public const int MaxLines = 100000;
        const double Margin0 = 8, FontSize = 14;
        static readonly Typeface Face = new Typeface("Consolas");

        readonly List<Item> items = new List<Item>();
        long firstLine;                 // number of items[0], counted from the start
        bool open;                      // the last item is still being received
        int columns = 80;
        double cell = 8, row = 17;
        long top;                       // first visible row, counted like Item.Top
        bool stick = true, ownScroll;
        Place anchor, caret;
        readonly ScrollBar bar;
        readonly Dictionary<SastryLabs.Tag, Brush> brushes = new Dictionary<SastryLabs.Tag, Brush>();
        Brush back, selection;

        public TextView(ScrollBar bar)
        {
            this.bar = bar;
            Focusable = true;
            ClipToBounds = true;
            Cursor = Cursors.IBeam;
            FocusVisualStyle = null;
            bar.ValueChanged += (s, e) => { if (!ownScroll) { top = Base + (long)Math.Round(bar.Value); InvalidateVisual(); } };
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (s, e) => Copy(), (s, e) => e.CanExecute = SelectedText != ""));
            CommandBindings.Add(new CommandBinding(ApplicationCommands.SelectAll, (s, e) => SelectAll()));
        }

        // ---- content

        /// <summary>Autoscroll: always show the newest line.</summary>
        public bool Stick { get { return stick; } set { stick = value; Scroll(); } }

        public void Append(List<List<Part>> done, List<Part> current)
        {
            if (open) items.RemoveAt(items.Count - 1);
            foreach (List<Part> parts in done) Add(parts);
            open = current != null;
            if (open) Add(current);
            if (items.Count > MaxLines + 1000)
            {
                int n = items.Count - MaxLines;
                items.RemoveRange(0, n);
                firstLine += n;
            }
            Scroll();
        }

        public void Clear()
        {
            firstLine += items.Count;       // so that an old selection never points at a new line
            items.Clear();
            open = false;
            top = 0;
            anchor = caret = new Place(-1, 0);
            Scroll();
        }

        void Add(List<Part> parts)
        {
            var s = new StringBuilder();
            var item = new Item { Tags = new Tag[parts.Count], Ends = new int[parts.Count], Simple = true };
            for (int i = 0; i < parts.Count; i++)
            {
                foreach (char c in parts[i].Text)
                {
                    if (c == '\t') s.Append(' ', 8 - s.Length % 8);
                    else s.Append(c);
                    if (c > 126) item.Simple = false;
                }
                item.Tags[i] = parts[i].Tag;
                item.Ends[i] = s.Length;
            }
            item.Text = s.ToString();
            Wrap(item);
            item.Top = Total;
            items.Add(item);
        }

        /// <summary>All text, as on the screen but without the wrapping.</summary>
        public string Text
        {
            get
            {
                var s = new StringBuilder();
                for (int i = 0; i < items.Count; i++)
                {
                    s.Append(items[i].Text);
                    if (!open || i < items.Count - 1) s.Append('\n');
                }
                return s.ToString();
            }
        }

        public int Lines { get { return items.Count; } }

        // ---- rows and cells
        long Base { get { return items.Count == 0 ? 0 : items[0].Top; } }
        long Total { get { return items.Count == 0 ? 0 : items[items.Count - 1].Top + items[items.Count - 1].Rows; } }
        int VisibleRows { get { return Math.Max(1, (int)((ActualHeight - Margin0) / row)); } }

        /// <summary>Width of a character in cells: 0 if it belongs to the one before it.</summary>
        static int Cells(string s, int i)
        {
            char c = s[i];
            if (c < 0x300) return 1;
            if (char.IsLowSurrogate(c)) return 0;
            if (char.IsHighSurrogate(c)) return 2;
            UnicodeCategory k = char.GetUnicodeCategory(c);
            if (k == UnicodeCategory.NonSpacingMark || k == UnicodeCategory.EnclosingMark || k == UnicodeCategory.Format) return 0;
            return c >= 0x1100 && c <= 0x115F || c >= 0x2E80 && c <= 0xA4CF || c >= 0xAC00 && c <= 0xD7A3 || c >= 0xF900 && c <= 0xFAFF
                || c >= 0xFE30 && c <= 0xFE6F || c >= 0xFF00 && c <= 0xFF60 || c >= 0xFFE0 && c <= 0xFFE6 ? 2 : 1;
        }

        void Wrap(Item item)
        {
            if (item.Simple)
            {
                item.Rows = Math.Max(1, (item.Text.Length + columns - 1) / columns);
                return;
            }
            var starts = new List<int> { 0 };
            int x = 0;
            for (int i = 0; i < item.Text.Length; i++)
            {
                int w = Cells(item.Text, i);
                if (x + w > columns) { starts.Add(i); x = 0; }
                x += w;
            }
            item.Starts = starts.ToArray();
            item.Rows = starts.Count;
        }

        int Start(Item item, int r) { return r >= item.Rows ? item.Text.Length : item.Simple ? Math.Min(r * columns, item.Text.Length) : item.Starts[r]; }

        /// <summary>Index of the item that holds this row.</summary>
        int Find(long r)
        {
            int low = 0, high = items.Count - 1;
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                if (items[mid].Top <= r) low = mid; else high = mid - 1;
            }
            return low;
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            Measure0();
        }

        protected override void OnDpiChanged(DpiScale old, DpiScale now)
        {
            base.OnDpiChanged(old, now);
            Measure0();
        }

        void Measure0()
        {
            FormattedText t = Format(new string('0', 100), Brushes.Black);
            cell = t.WidthIncludingTrailingWhitespace / 100;
            row = Math.Ceiling(t.Height) + 1;
            int now = Math.Max(10, (int)((ActualWidth - 2 * Margin0) / cell));
            if (now != columns && items.Count > 0)
            {
                columns = now;
                Item keep = items[Find(top)];       // the line at the top stays at the top
                long sum = 0;
                foreach (Item item in items)
                {
                    Wrap(item);
                    item.Top = sum;
                    sum += item.Rows;
                }
                top = keep.Top;
            }
            columns = now;
            Scroll();
        }

        void Scroll()
        {
            long last = Math.Max(Base, Total - VisibleRows);
            if (stick && !IsMouseCaptured) top = last;
            top = Math.Max(Base, Math.Min(top, last));
            ownScroll = true;
            bar.Maximum = last - Base;
            bar.ViewportSize = bar.LargeChange = VisibleRows;
            bar.SmallChange = 1;
            bar.Value = top - Base;
            ownScroll = false;
            bar.Visibility = last > Base ? Visibility.Visible : Visibility.Hidden;
            InvalidateVisual();
        }

        void ScrollBy(long rows)
        {
            top += rows;
            bool s = stick;
            stick = false;
            Scroll();
            stick = s;
        }

        // ---- drawing
        public void Colours(Brush back, Brush selection, Dictionary<SastryLabs.Tag, Brush> text)
        {
            this.back = back; this.selection = selection;
            foreach (var p in text) brushes[p.Key] = p.Value;
            InvalidateVisual();
        }

        FormattedText Format(string s, Brush brush)
        {
            return new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, FontSize, brush, null,
                                     TextFormattingMode.Display, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }

        protected override void OnRender(DrawingContext d)
        {
            d.DrawRectangle(back, null, new Rect(RenderSize));
            if (items.Count == 0 || back == null) return;
            Place a = anchor < caret ? anchor : caret, b = anchor < caret ? caret : anchor;
            int i = Find(top), r = (int)(top - items[i].Top);
            for (double y = Margin0 / 2; y < ActualHeight && i < items.Count; y += row)
            {
                Item item = items[i];
                int from = Start(item, r), to = Start(item, r + 1);
                long line = firstLine + i;
                if (anchor.Line >= 0 && line >= a.Line && line <= b.Line)
                {
                    int s = line == a.Line ? Math.Max(from, Math.Min(a.At, to)) : from, e = line == b.Line ? Math.Min(to, Math.Max(b.At, from)) : to;
                    double x0 = X(item, from, s), x1 = X(item, from, e);
                    if (line < b.Line && r == item.Rows - 1) x1 += cell / 2;       // shows that the line end is included
                    if (x1 > x0) d.DrawRectangle(selection, null, new Rect(x0, y, x1 - x0, row));
                }
                DrawRow(d, item, from, to, y);
                if (++r == item.Rows) { r = 0; i++; }
            }
        }

        double X(Item item, int from, int at)
        {
            int cells = at - from;
            if (!item.Simple)
            {
                cells = 0;
                for (int i = from; i < at; i++) cells += Cells(item.Text, i);
            }
            return Margin0 + cells * cell;
        }

        void DrawRow(DrawingContext d, Item item, int from, int to, double y)
        {
            int k = 0;
            double x = Margin0;
            while (from < to)
            {
                while (item.Ends[k] <= from) k++;
                int end = Math.Min(to, item.Ends[k]), n = from + 1, cells = 1;
                if (item.Simple) { n = end; cells = end - from; }
                else if (item.Text[from] < 0x300)
                    while (n < end && item.Text[n] < 0x300) { n++; cells++; }
                else
                {                       // other scripts come from other fonts: one by one, so that the columns stay aligned
                    cells = Cells(item.Text, from);
                    while (n < end && item.Text[n] >= 0x300 && Cells(item.Text, n) == 0) n++;
                }
                d.DrawText(Format(item.Text.Substring(from, n - from), brushes[item.Tags[k]]), new Point(x, y));
                x += cells * cell;
                from = n;
            }
        }

        // ---- selection
        Place At(Point p)
        {
            if (items.Count == 0) return new Place(-1, 0);
            long r = Math.Max(Base, top + (long)Math.Floor((p.Y - Margin0 / 2) / row));
            if (r >= Total) return new Place(firstLine + items.Count - 1, items[items.Count - 1].Text.Length);
            int i = Find(r);
            Item item = items[i];
            int from = Start(item, (int)(r - item.Top)), to = Start(item, (int)(r - item.Top) + 1);
            double x = Margin0;
            while (from < to)
            {
                double w = cell * (item.Simple ? 1 : Cells(item.Text, from));
                if (w > 0 && p.X < x + w / 2) break;
                x += w;
                from++;
            }
            return new Place(firstLine + i, from);
        }

        public string SelectedText
        {
            get
            {
                Place a = anchor < caret ? anchor : caret, b = anchor < caret ? caret : anchor;
                var s = new StringBuilder();
                for (long n = Math.Max(a.Line, firstLine); a.Line >= 0 && n <= b.Line && n - firstLine < items.Count; n++)
                {
                    string t = items[(int)(n - firstLine)].Text;
                    int from = n == a.Line ? Math.Min(a.At, t.Length) : 0, to = n == b.Line ? Math.Min(b.At, t.Length) : t.Length;
                    s.Append(t, from, Math.Max(0, to - from));
                    if (n < b.Line) s.Append("\r\n");
                }
                return s.ToString();
            }
        }

        public void SelectAll()
        {
            if (items.Count == 0) return;
            anchor = new Place(firstLine, 0);
            caret = new Place(firstLine + items.Count - 1, items[items.Count - 1].Text.Length);
            InvalidateVisual();
        }

        public void Copy()
        {
            string s = SelectedText;
            if (s == "") return;
            try { Clipboard.SetDataObject(s, true); }
            catch (System.Runtime.InteropServices.ExternalException) { }        // another program holds the clipboard
        }

        /// <summary>Drag from one point to another; also used by the tests.</summary>
        public void Select(Point from, Point to)
        {
            anchor = At(from);
            caret = At(to);
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus();
            caret = At(e.GetPosition(this));
            if (e.ClickCount == 2 && caret.Line >= 0)
            {
                string t = items[(int)(caret.Line - firstLine)].Text;
                int a = Math.Min(caret.At, t.Length), b = a;
                while (a > 0 && t[a - 1] != ' ') a--;
                while (b < t.Length && t[b] != ' ') b++;
                anchor = new Place(caret.Line, a);
                caret.At = b;
            }
            else
            {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0 || anchor.Line < firstLine) anchor = caret;
                CaptureMouse();
            }
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!IsMouseCaptured) return;
            Point p = e.GetPosition(this);
            if (p.Y < 0) ScrollBy(-2);
            else if (p.Y > ActualHeight) ScrollBy(2);
            caret = At(p);
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); }
        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e) { Focus(); }
        protected override void OnMouseWheel(MouseWheelEventArgs e) { ScrollBy(-Math.Sign(e.Delta) * 3); e.Handled = true; }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            long page = VisibleRows - 1;
            long by = e.Key == Key.PageUp ? -page : e.Key == Key.PageDown ? page : e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 :
                      e.Key == Key.Home ? -Total : e.Key == Key.End ? Total : 0;
            if (by == 0) return;
            ScrollBy(by);
            e.Handled = true;
        }
    }
}
