using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Playnite.SDK;

namespace KippixHelper
{
    internal sealed class FilterGlyphs
    {
        public GlyphRun[] Runs;
        public double Width, Height;
    }

    internal sealed class FilterTextCache
    {
        private const int Most = 4000, MostNumber = 1000;

        private struct Key : IEquatable<Key>
        {
            public string Text;
            public double Size, Max;
            public bool Bold;
            public bool Equals(Key o) { return Size == o.Size && Max == o.Max && Bold == o.Bold && string.Equals(Text, o.Text); }
            public override bool Equals(object o) { return o is Key && Equals((Key)o); }
            public override int GetHashCode() { return Text.GetHashCode() ^ ((int)(Size * 8) << 20) ^ ((int)Max << 4) ^ (Bold ? 1 : 0); }
        }

        private readonly Dictionary<Key, FilterGlyphs> kept = new Dictionary<Key, FilterGlyphs>();
        private readonly List<GlyphRun> runs = new List<GlyphRun>();
        private FilterGlyphs[] plain = new FilterGlyphs[MostNumber], more = new FilterGlyphs[MostNumber];
        private Typeface regular, bold;
        private FontFamily family, boldFamily;
        private double pixelsPerDip = 1, numberSize;

        public void SetFonts(FontFamily family, double pixelsPerDip) { SetFonts(family, family, pixelsPerDip); }

        public void SetFonts(FontFamily family, FontFamily boldFamily, double pixelsPerDip)
        {
            boldFamily = boldFamily ?? family;
            pixelsPerDip = pixelsPerDip > 0 ? pixelsPerDip : 1;
            if (Equals(family, this.family) && Equals(boldFamily, this.boldFamily) && pixelsPerDip == this.pixelsPerDip) return;
            this.family = family; this.boldFamily = boldFamily; this.pixelsPerDip = pixelsPerDip;
            regular = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            bold = new Typeface(boldFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            Clear();
        }

        public void Clear()
        {
            kept.Clear();
            Array.Clear(plain, 0, plain.Length);
            Array.Clear(more, 0, more.Length);
        }

        public FilterGlyphs Get(string text, double size, bool isBold, double maxWidth)
        {
            var key = new Key { Text = text ?? "", Size = size, Max = maxWidth > 0 ? Math.Floor(maxWidth) : 0, Bold = isBold };
            FilterGlyphs g;
            if (kept.TryGetValue(key, out g)) return g;
            if (kept.Count >= Most) Clear();
            g = Make(key.Text, size, isBold, key.Max);
            kept[key] = g;
            return g;
        }

        public FilterGlyphs Number(string text, double size)
        {
            int len = text.Length, i = len > 0 && text[0] == '+' ? 1 : 0, n = 0;
            bool adds = i == 1;
            if (len - i < 1 || len - i > 3 || (len - i > 1 && text[i] == '0')) return Get(text, size, false, 0);
            for (; i < len; i++)
            {
                int d = text[i] - '0';
                if (d < 0 || d > 9) return Get(text, size, false, 0);
                n = n * 10 + d;
            }
            if (size != numberSize) { Array.Clear(plain, 0, plain.Length); Array.Clear(more, 0, more.Length); numberSize = size; }
            var list = adds ? more : plain;
            return list[n] ?? (list[n] = Make(text, size, false, 0));
        }

        public FilterGlyphs Make(string text, double size, bool isBold, double maxWidth)
        {
            var ft = new FormattedText(text ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, isBold ? bold : regular, size, Brushes.White, null, TextFormattingMode.Ideal, pixelsPerDip);
            ft.MaxLineCount = 1;
            if (maxWidth > 0) { ft.MaxTextWidth = Math.Max(1, maxWidth); ft.Trimming = TextTrimming.CharacterEllipsis; }
            var group = new DrawingGroup();
            using (var dc = group.Open()) dc.DrawText(ft, new Point(0, 0));
            runs.Clear();
            Collect(group, runs);
            return new FilterGlyphs { Runs = runs.ToArray(), Width = ft.WidthIncludingTrailingWhitespace, Height = ft.Height };
        }

        private static void Collect(Drawing d, List<GlyphRun> into)
        {
            var grp = d as DrawingGroup;
            if (grp != null) { foreach (Drawing c in grp.Children) Collect(c, into); return; }
            var gr = d as GlyphRunDrawing;
            if (gr != null && gr.GlyphRun != null) into.Add(gr.GlyphRun);
        }

        public static void Draw(DrawingContext dc, FilterGlyphs g, Brush brush, double x, double y)
        {
            dc.PushTransform(FilterLook.Frozen(new TranslateTransform(x, y)));
            for (int i = 0; i < g.Runs.Length; i++) dc.DrawGlyphRun(brush, g.Runs[i]);
            dc.Pop();
        }

        public static void DrawMiddle(DrawingContext dc, FilterGlyphs g, Brush brush, double x, double height)
        {
            Draw(dc, g, brush, x, Math.Round((height - g.Height) / 2));
        }
    }

    internal sealed class FilterTextVisual : DrawingVisual
    {
        public FilterTextVisual()
        {
            VisualTextRenderingMode = TextRenderingMode.Grayscale;
            VisualTextHintingMode = TextHintingMode.Fixed;
        }
    }

    internal class FilterVisualHost : FrameworkElement
    {
        private readonly VisualCollection kids;
        public FilterVisualHost() { kids = new VisualCollection(this); }
        public void Add(Visual v) { kids.Add(v); }
        protected override int VisualChildrenCount { get { return kids.Count; } }
        protected override Visual GetVisualChild(int index) { return kids[index]; }
        protected override HitTestResult HitTestCore(PointHitTestParameters p)
        {
            return new Rect(0, 0, ActualWidth, ActualHeight).Contains(p.HitPoint) ? new PointHitTestResult(this, p.HitPoint) : null;
        }
    }

    internal struct FilterHit
    {
        public FilterTapKind Kind;
        public int Index;
        public FilterHit(FilterTapKind kind, int index) { Kind = kind; Index = index; }
    }

    internal sealed class FilterLook
    {
        public Brush Panel, Lift, FocusFill, Ink, Sub, InkDim, SubDim, DarkInk, ChipFill, PillFocus, Bar, Line;
        public Pen Edge, FocusRing, Box, BoxLit, BoxSet, BoxDim, Tick, Minus, Cross, CrossDark, ChipEdge, Funnel;
        public FontFamily Font, BoldFont;
        public double PanelCorner = 22, RowCorner = 14, PillCorner = 26, NameSize = 30, CountSize = 28, SmallSize = 27, ChipSize = 29, TotalSize = 36, HintSize = 27;
        private string sign = "";

        public static readonly Geometry TickShape = Frozen(Geometry.Parse("M5,12.5 L9.6,17.1 L19,7.5"));
        public static readonly Geometry MinusShape = Frozen(Geometry.Parse("M6,12 L18,12"));
        public static readonly Geometry CrossShape = Scaled("M6.5,6.5 L17.5,17.5 M17.5,6.5 L6.5,17.5", 26 / 24.0);
        public static readonly Geometry FunnelShape = Scaled("M3,5 L21,5 L14,13.5 L14,20 L10,17.5 L10,13.5 Z", 32 / 24.0);

        public static T Frozen<T>(T f) where T : Freezable { if (f.CanFreeze) f.Freeze(); return f; }

        private static Geometry Scaled(string path, double by)
        {
            var g = Geometry.Parse(path).Clone();
            g.Transform = new ScaleTransform(by, by);
            return Frozen(g);
        }

        private static Pen Round(Brush b, double width)
        {
            return Frozen(new Pen(b, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round });
        }

        private static Brush Solid(uint argb)
        {
            return Frozen(new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)));
        }

        private static object Find(FrameworkElement from, string key)
        {
            if (from != null) return from.TryFindResource(key);
            return Application.Current != null ? Application.Current.TryFindResource(key) : null;
        }

        private static Brush Paint(FrameworkElement from, string key, uint otherwise, StringBuilder sign)
        {
            return Paint(Find(from, key) as Brush ?? Solid(otherwise), sign);
        }

        private static Brush Paint(Brush b, StringBuilder sign)
        {
            if (!b.IsFrozen) b = Frozen(b.CloneCurrentValue());
            var solid = b as SolidColorBrush;
            var grad = b as GradientBrush;
            if (solid != null) sign.Append(solid.Color).Append('*').Append(solid.Opacity.ToString(CultureInfo.InvariantCulture));
            else if (grad != null) foreach (GradientStop s in grad.GradientStops) sign.Append(s.Color).Append('@').Append(s.Offset.ToString(CultureInfo.InvariantCulture));
            else sign.Append(RuntimeHelpers.GetHashCode(b));
            sign.Append(';');
            return b;
        }

        private static Brush Faded(Brush b, double by)
        {
            var c = b.Clone();
            c.Opacity = b.Opacity * by;
            return Frozen(c);
        }

        public static FilterLook Read(FrameworkElement from)
        {
            var l = new FilterLook();
            var s = new StringBuilder(256);
            l.Panel = Paint(Find(from, "KX_PanelBrush") as Brush ?? new LinearGradientBrush(Color.FromArgb(0xF0, 0x1B, 0x1E, 0x24), Color.FromArgb(0xF0, 0x0D, 0x0F, 0x12), 90), s);
            l.Line = Paint(from, "KX_HairlineBrush", 0x33FFFFFF, s);
            l.FocusFill = Paint(from, "KX_FocusFillBrush", 0x2EFFFFFF, s);
            var ring = Paint(from, "KX_FocusRingBrush", 0xE9FFFFFF, s);
            l.Lift = Paint(from, "KX_CardBrush", 0x14FFFFFF, s);
            l.Ink = Paint(from, "KX_TextBrush", 0xFFF4F6FA, s);
            l.Sub = Paint(from, "KX_TextSubBrush", 0xCCE4E8EF, s);
            l.PillFocus = Paint(from, "KX_PillFocusBrush", 0xFFFFFFFF, s);

            object o = Find(from, "KX_FocusRingThickness");
            double ringWidth = o is Thickness ? Math.Max(1, ((Thickness)o).Left) : 1.5;
            o = Find(from, "KX_PanelCorner"); if (o is CornerRadius) l.PanelCorner = ((CornerRadius)o).TopLeft;
            o = Find(from, "KX_RowCorner"); if (o is CornerRadius) l.RowCorner = ((CornerRadius)o).TopLeft;
            o = Find(from, "KX_PillCorner"); if (o is CornerRadius) l.PillCorner = Math.Min(26, ((CornerRadius)o).TopLeft);
            o = Find(from, "KX_FontText");
            double name = Math.Max(26, Math.Min(34, Math.Round(26 * (o is double ? (double)o : 22.0) / 22)));
            l.NameSize = name; l.CountSize = name - 2; l.SmallSize = name - 3; l.ChipSize = name - 1; l.TotalSize = name + 6; l.HintSize = name - 3;
            l.Font = Find(from, "FontTitilliumWeb") as FontFamily ?? new FontFamily("Segoe UI");
            l.BoldFont = Find(from, "FontTitilliumWebBold") as FontFamily ?? l.Font;
            s.Append(ringWidth).Append(';').Append(l.PanelCorner).Append(';').Append(l.RowCorner).Append(';').Append(l.PillCorner).Append(';').Append(name).Append(';').Append(l.Font).Append(';').Append(l.BoldFont);
            l.sign = s.ToString();

            l.InkDim = Faded(l.Ink, 0.45); l.SubDim = Faded(l.Sub, 0.45);
            l.DarkInk = Solid(0xFF0D0F12);
            l.ChipFill = Solid(0x1FFFFFFF);
            l.Bar = Solid(0x66FFFFFF);
            l.Edge = Frozen(new Pen(l.Line, 1));
            l.FocusRing = Frozen(new Pen(ring, ringWidth));
            l.Box = Frozen(new Pen(Solid(0x80FFFFFF), 2));
            l.BoxDim = Frozen(new Pen(Solid(0x3AFFFFFF), 2));
            l.BoxLit = Frozen(new Pen(Solid(0xFFFFFFFF), 2));
            l.BoxSet = Frozen(new Pen(l.Ink, 2));
            l.Tick = Round(Solid(0xFF14171C), 3);
            l.Minus = Round(l.Ink, 3);
            l.Cross = Round(l.Sub, 2 * 26 / 24.0);
            l.CrossDark = Round(l.DarkInk, 2 * 26 / 24.0);
            l.ChipEdge = Frozen(new Pen(Solid(0x40FFFFFF), 1.5));
            l.Funnel = Round(l.Ink, 2 * 32 / 24.0);
            return l;
        }

        public bool SameAs(FilterLook other) { return other != null && sign == other.sign; }
    }

    internal sealed class FilterList
    {
        public const double Step = 63, RowHeight = 59, GroupWidth = 297, OpenWidth = 309;
        public readonly ContainerVisual Root = new ContainerVisual();
        private readonly FilterTextCache text;
        private readonly bool groups;
        private readonly DrawingVisual highlight = new DrawingVisual();
        private DrawingVisual[] slot = new DrawingVisual[0], over = new DrawingVisual[0];
        private bool[] old = new bool[0];
        private FilterRow[] drawn = new FilterRow[0];
        private byte[] state = new byte[0];
        private Geometry openRow;
        private FilterLook look;
        private double width;
        private int count, top, rows, litSlot = -1;

        public FilterList(FilterTextCache text, bool groups) { this.text = text; this.groups = groups; }

        public int Count { get { return count; } }
        public int Top { get { return top; } }
        public int Rows { get { return rows; } }

        public void SetLook(FilterLook l, double width, int slots)
        {
            look = l; this.width = width;
            double half = l.FocusRing.Thickness / 2, corner = Math.Max(0, l.RowCorner - half);
            using (var dc = highlight.RenderOpen())
                dc.DrawRoundedRectangle(l.FocusFill, l.FocusRing, new Rect(half, half, width - 2 * half, RowHeight - 2 * half), corner, corner);
            if (groups)
            {
                var g = new StreamGeometry();
                double c = l.RowCorner;
                using (var p = g.Open())
                {
                    p.BeginFigure(new Point(c, 0), true, true);
                    p.LineTo(new Point(OpenWidth, 0), true, false);
                    p.LineTo(new Point(OpenWidth, RowHeight), true, false);
                    p.LineTo(new Point(c, RowHeight), true, false);
                    p.ArcTo(new Point(0, RowHeight - c), new Size(c, c), 0, false, SweepDirection.Clockwise, true, false);
                    p.LineTo(new Point(0, c), true, false);
                    p.ArcTo(new Point(c, 0), new Size(c, c), 0, false, SweepDirection.Clockwise, true, false);
                }
                openRow = FilterLook.Frozen(g);
            }
            Size(slots);
        }

        private void Size(int slots)
        {
            Root.Children.Clear();
            Root.Children.Add(highlight);
            slot = new DrawingVisual[slots]; drawn = new FilterRow[slots]; state = new byte[slots];
            over = new DrawingVisual[groups ? 0 : slots];
            old = new bool[over.Length];
            for (int i = 0; i < slots; i++) { slot[i] = new FilterTextVisual(); Root.Children.Add(slot[i]); }
            for (int i = 0; i < over.Length; i++) { over[i] = new FilterTextVisual { Opacity = 0 }; Root.Children.Add(over[i]); }
            litSlot = -1; count = 0;
            highlight.Opacity = 0;
        }

        private double Place(int row) { return groups ? (row == 0 ? 0 : (row + 1) * Step) : (row - top) * Step; }

        public void Show(FilterMenu m, int count, int top, int lit, bool away, int rows)
        {
            if (look == null) return;
            if (groups && count > slot.Length) Size(count);
            int n = slot.Length;
            this.count = count; this.top = top; this.rows = Math.Min(rows, n);
            for (int k = 0; k < n; k++)
            {
                int i = top + k, s = i % n;
                if (i >= count || k >= this.rows)
                {
                    if (state[s] != 0)
                    {
                        state[s] = 0;
                        using (slot[s].RenderOpen()) { }
                    }
                    continue;
                }
                FilterRow r = groups ? m.GroupRow(i) : m.RowAt(i);
                byte f = (byte)(1 | (away ? 2 : 0) | (groups && i == lit ? 4 : 0) | (groups && i == 0 ? 8 : 0));
                if (state[s] != f || !Same(ref drawn[s], ref r))
                {
                    drawn[s] = r; state[s] = f;
                    using (var dc = slot[s].RenderOpen()) Row(dc, ref r, f, false);
                    if (over.Length > 0) old[s] = true;
                }
                var at = new Vector(0, Place(i));
                if (slot[s].Offset != at) slot[s].Offset = at;
            }
            bool on = lit >= 0 && lit < count && lit >= top && lit - top < this.rows;
            if (on) { var at = new Vector(0, Place(lit)); if (highlight.Offset != at) highlight.Offset = at; }
            if (highlight.Opacity != (on ? 1 : 0)) highlight.Opacity = on ? 1 : 0;
            int now = on && over.Length > 0 ? lit % n : -1;
            if (now != litSlot && litSlot >= 0) over[litSlot].Opacity = 0;
            if (now >= 0)
            {
                if (old[now])
                {
                    using (var dc = over[now].RenderOpen()) Row(dc, ref drawn[now], state[now], true);
                    old[now] = false;
                }
                if (over[now].Offset != slot[now].Offset) over[now].Offset = slot[now].Offset;
                if (now != litSlot) over[now].Opacity = 1;
            }
            litSlot = now;
        }

        private static bool Same(ref FilterRow a, ref FilterRow b)
        {
            return a.State == b.State && a.Box == b.Box && a.Dot == b.Dot && a.Under == b.Under && a.Lit == b.Lit && a.Dim == b.Dim && a.Small == b.Small
                && string.Equals(a.Name, b.Name) && string.Equals(a.Count, b.Count);
        }

        private void Row(DrawingContext dc, ref FilterRow r, byte f, bool lit)
        {
            bool on = (f & 4) != 0, away = (f & 2) != 0, first = (f & 8) != 0, dim = r.Dim && !on;
            double x = !groups && r.Under ? 66 : 20, right = (groups ? GroupWidth : width) - 20, gap = first ? 8 : 14;
            if (groups && r.Lit && !on) dc.DrawGeometry(look.Lift, null, openRow);
            if (r.Box || r.Dot)
            {
                Pen edge = lit ? look.BoxLit : r.State == 1 ? look.BoxSet : dim ? look.BoxDim : look.Box;
                if (r.Dot)
                {
                    dc.DrawEllipse(null, edge, new Point(x + 15, 30), 14, 14);
                    if (r.State == 1 && !lit) dc.DrawEllipse(look.Ink, null, new Point(x + 15, 30), 8, 8);
                }
                else dc.DrawRoundedRectangle(r.State == 1 && !lit ? look.Ink : null, edge, new Rect(x + 1, 16, 28, 28), 6, 6);
                if (!lit && (r.State == 2 || (r.State == 1 && r.Box)))
                {
                    dc.PushTransform(FilterLook.Frozen(new TranslateTransform(x + 3, 18)));
                    dc.DrawGeometry(null, r.State == 1 ? look.Tick : look.Minus, r.State == 1 ? FilterLook.TickShape : FilterLook.MinusShape);
                    dc.Pop();
                }
                x += 44;
            }
            string label = r.Name ?? "";
            bool bold = r.State == 1 || (groups && (r.Lit || on));
            double size = r.Small ? look.SmallSize : look.NameSize;
            FilterGlyphs num = string.IsNullOrEmpty(r.Count) ? null : text.Number(r.Count, look.CountSize), name = text.Get(label, size, bold, 0);
            if (num != null && r.Count.Length > 4 && x + name.Width + gap + num.Width > right)
            {
                for (double less = look.CountSize - 2; less >= 22 && x + name.Width + gap + num.Width > right; less -= 2) num = text.Get(r.Count, less, false, 0);
                if (x + name.Width + gap + num.Width > right) num = text.Get(r.Count, 22, false, Math.Max(20, right - x - gap - name.Width));
            }
            double room = right - x - (num != null ? num.Width + gap : 0);
            if (name.Width > room) name = text.Get(label, size, bold, Math.Max(20, room));
            if (lit)
            {
                if (r.Dim) FilterTextCache.DrawMiddle(dc, name, look.Ink, x, RowHeight);
                if (num != null) FilterTextCache.DrawMiddle(dc, num, look.Ink, right - num.Width, RowHeight);
                return;
            }
            Brush ink = dim ? look.InkDim : groups && away && !r.Lit && !on ? look.Sub : look.Ink;
            FilterTextCache.DrawMiddle(dc, name, ink, x, RowHeight);
            if (r.State == 2) dc.DrawRectangle(ink, null, new Rect(x, 30, name.Width, 3));
            if (num != null) FilterTextCache.DrawMiddle(dc, num, on ? look.Ink : dim ? look.SubDim : look.Sub, right - num.Width, RowHeight);
        }
    }

    internal sealed class FilterPanel : FilterVisualHost
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        public const double PanelWidth = 808, ListsTop = 12, GroupsLeft = 12, ValuesLeft = 321, RowsLeft = 333, RowsWidth = 462;
        public string Ask = "Search tags", NoTags = "No tags found";

        private readonly FilterTextCache text;
        private readonly DrawingVisual box = new DrawingVisual(), bar = new DrawingVisual();
        private readonly DrawingVisual field = new FilterTextVisual(), none = new FilterTextVisual();
        private readonly FilterList groups, values;
        private FilterLook look;
        private double height, barLength = -1;
        private int fit;
        private string fieldText;
        private bool fieldOn, fieldTyping, finding, noneDrawn, typing;

        public FilterPanel(FilterTextCache text)
        {
            this.text = text;
            groups = new FilterList(text, true);
            values = new FilterList(text, false);
            Width = PanelWidth;
            Add(box); Add(groups.Root); Add(values.Root); Add(field); Add(none); Add(bar);
            groups.Root.Offset = new Vector(GroupsLeft, ListsTop);
            values.Root.Offset = new Vector(RowsLeft, ListsTop);
            field.Offset = new Vector(RowsLeft, ListsTop);
            none.Offset = new Vector(RowsLeft, ListsTop + FilterList.Step);
            field.Opacity = 0; none.Opacity = 0; bar.Opacity = 0;
        }

        public int RowsOnScreen { get { return fit; } }

        public void SetLook(FilterLook look, double height)
        {
            try
            {
                this.look = look; this.height = height;
                Height = height;
                fit = Math.Max(1, (int)Math.Floor((height - 20) / FilterList.Step));
                double c = Math.Max(0, look.PanelCorner - 1), r = PanelWidth - 1, b = height - 1;
                var lift = new StreamGeometry();
                using (var p = lift.Open())
                {
                    p.BeginFigure(new Point(ValuesLeft, 1), true, true);
                    p.LineTo(new Point(r - c, 1), true, false);
                    p.ArcTo(new Point(r, 1 + c), new Size(c, c), 0, false, SweepDirection.Clockwise, true, false);
                    p.LineTo(new Point(r, b - c), true, false);
                    p.ArcTo(new Point(r - c, b), new Size(c, c), 0, false, SweepDirection.Clockwise, true, false);
                    p.LineTo(new Point(ValuesLeft, b), true, false);
                }
                lift.Freeze();
                using (var dc = box.RenderOpen())
                {
                    dc.DrawRoundedRectangle(look.Panel, look.Edge, new Rect(0.5, 0.5, PanelWidth - 1, height - 1), look.PanelCorner - 0.5, look.PanelCorner - 0.5);
                    dc.DrawGeometry(look.Lift, null, lift);
                    dc.DrawRectangle(look.Line, null, new Rect(GroupsLeft + 20, 104, 257, 1));
                }
                groups.Root.Clip = FilterLook.Frozen(new RectangleGeometry(new Rect(-GroupsLeft, -ListsTop, ValuesLeft, height - 1)));
                groups.SetLook(look, FilterList.GroupWidth, 14);
                values.SetLook(look, RowsWidth, fit);
                fieldText = null; fieldOn = false; noneDrawn = false; barLength = -1;
                field.Opacity = 0; none.Opacity = 0; bar.Opacity = 0;
            }
            catch (Exception ex) { logger.Warn("Kippix: filter panel look: " + ex.Message); }
        }

        public void Show(FilterMenu m)
        {
            try
            {
                if (look == null || m == null) return;
                typing = m.Typing;
                bool here = !m.Line && !typing, find = m.Text != null, inGroups = here && !find && m.Zone == FilterZone.Groups;
                if (find != finding)
                {
                    finding = find;
                    values.Root.Offset = new Vector(RowsLeft, ListsTop + (find ? FilterList.Step : 0));
                }
                int rows = Math.Max(1, fit - (find ? 1 : 0)), count = m.RowCount, top = Math.Max(0, m.Top);
                groups.Show(m, m.GroupCount, 0, inGroups ? m.GroupSpot : -1, !inGroups, int.MaxValue);
                values.Show(m, count, top, here && m.Zone == FilterZone.Values ? m.Spot : -1, false, rows);
                Field(find ? m.Text : null);
                bool empty = find && m.Text.Length > 0 && count == 0;
                if (empty && !noneDrawn)
                {
                    noneDrawn = true;
                    using (var dc = none.RenderOpen()) FilterTextCache.DrawMiddle(dc, text.Get(NoTags, look.NameSize, false, RowsWidth - 40), look.Ink, 20, FilterList.RowHeight);
                }
                if (none.Opacity != (empty ? 1 : 0)) none.Opacity = empty ? 1 : 0;
                Bar(count, top, find);
            }
            catch (Exception ex) { logger.Warn("Kippix: filter panel: " + ex.Message); }
        }

        private void Field(string typed)
        {
            bool on = typed != null;
            if (field.Opacity != (on ? 1 : 0)) field.Opacity = on ? 1 : 0;
            if (!on || (fieldOn && fieldTyping == typing && string.Equals(typed, fieldText))) { fieldOn = on; return; }
            fieldOn = true; fieldText = typed; fieldTyping = typing;
            using (var dc = field.RenderOpen())
            {
                double h = FilterList.RowHeight, room = RowsWidth - 39 - (typing ? 7 : 0);
                dc.DrawRoundedRectangle(look.ChipFill, look.ChipEdge, new Rect(0.75, 0.75, RowsWidth - 1.5, h - 1.5), look.RowCorner, look.RowCorner);
                var t = typed.Length > 0 ? text.Make(typed, look.NameSize, false, 0) : text.Get(Ask, look.NameSize, false, room);
                double x = 19.5, shift = Math.Max(0, t.Width - room);
                dc.PushClip(FilterLook.Frozen(new RectangleGeometry(new Rect(x, 0, room, h))));
                FilterTextCache.DrawMiddle(dc, t, typed.Length > 0 ? look.Ink : look.Sub, x - shift, h);
                dc.Pop();
                if (typing) dc.DrawRectangle(look.Ink, null, new Rect(Math.Round(x + t.Width - shift + 4), Math.Round((h - 34) / 2), 3, 34));
            }
        }

        private void Bar(int count, int top, bool find)
        {
            double seen = height - 2 - (find ? 70 : 0), track = seen - 36, all = (find ? 15 : 22) + count * FilterList.Step;
            bool on = all > seen + 2;
            if (bar.Opacity != (on ? 1 : 0)) bar.Opacity = on ? 1 : 0;
            if (!on) return;
            double length = Math.Round(Math.Max(60, track * seen / all)), at = Math.Min(1, top * FilterList.Step / (all - seen));
            if (length != barLength)
            {
                barLength = length;
                using (var dc = bar.RenderOpen()) dc.DrawRoundedRectangle(look.Bar, null, new Rect(0, 0, 4, length), 2, 2);
            }
            var to = new Vector(PanelWidth - 9, Math.Round(1 + (find ? 70 : 0) + 18 + (track - length) * at));
            if (bar.Offset != to) bar.Offset = to;
        }

        public FilterHit HitAt(Point p)
        {
            try
            {
                if (look == null || p.X < 0 || p.X >= PanelWidth || p.Y < ListsTop || p.Y >= height) return new FilterHit(FilterTapKind.None, -1);
                double y = p.Y - ListsTop;
                if (p.X < ValuesLeft)
                {
                    int v = (int)Math.Floor(y / FilterList.Step), i = v == 0 ? 0 : v - 1;
                    return v != 1 && i < groups.Count ? new FilterHit(FilterTapKind.Group, i) : new FilterHit(FilterTapKind.None, -1);
                }
                if (finding)
                {
                    if (y < FilterList.Step) return new FilterHit(FilterTapKind.Field, 0);
                    y -= FilterList.Step;
                }
                int k = (int)Math.Floor(y / FilterList.Step);
                if (k < values.Rows && values.Top + k < values.Count) return new FilterHit(FilterTapKind.Row, values.Top + k);
            }
            catch (Exception ex) { logger.Warn("Kippix: filter panel tap: " + ex.Message); }
            return new FilterHit(FilterTapKind.None, -1);
        }
    }

    internal sealed class FilterTopLine : FilterVisualHost
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        public const double LineHeight = 56, ChipHeight = 52;
        public string ClearAll = "Clear all", More = "{0} more";

        private sealed class Chip
        {
            public readonly DrawingVisual Visual = new FilterTextVisual();
            public string Text;
            public bool Lit, Drawn;
            public double Width, Left;
        }

        private readonly FilterTextCache text;
        private readonly DrawingVisual icon = new DrawingVisual(), total = new FilterTextVisual(), info = new FilterTextVisual(), sort = new FilterTextVisual();
        private readonly Chip clear = new Chip(), before = new Chip(), after = new Chip();
        private readonly List<Chip> chips = new List<Chip>();
        private readonly List<string> moreText = new List<string>();
        private FilterLook look;
        private string totalDrawn, gameDrawn, aboutDrawn, sortDrawn;
        private FilterGlyphs gameGlyphs, platGlyphs, aboutGlyphs;
        private double totalWidth, infoKey = -1, countLeft, countRight;
        private int seenA, seenB, shownA, shownB, labelCount, moreTo = -1;
        private bool moreBack;

        public FilterTopLine(FilterTextCache text)
        {
            this.text = text;
            Height = LineHeight;
            IsHitTestVisible = false;
            Add(icon); Add(total); Add(clear.Visual); Add(before.Visual); Add(after.Visual); Add(info); Add(sort);
        }

        public void SetLook(FilterLook look)
        {
            try
            {
                this.look = look;
                using (var dc = icon.RenderOpen()) dc.DrawGeometry(null, look.Funnel, FilterLook.FunnelShape);
                totalDrawn = null; gameDrawn = null; aboutDrawn = null; sortDrawn = null; infoKey = -1;
                clear.Drawn = false; before.Drawn = false; after.Drawn = false;
                for (int i = 0; i < chips.Count; i++) chips[i].Drawn = false;
            }
            catch (Exception ex) { logger.Warn("Kippix: filter line look: " + ex.Message); }
        }

        public void Show(FilterMenu m, string game, string about, double left, double right)
        {
            try
            {
                if (look == null || m == null) return;
                var at = new Vector(left - 3, 12);
                if (icon.Offset != at) icon.Offset = at;
                string count = m.CountText ?? "";
                if (!string.Equals(count, totalDrawn))
                {
                    totalDrawn = count;
                    var t = text.Get(count, look.TotalSize, true, 0);
                    totalWidth = t.Width;
                    using (var dc = total.RenderOpen()) FilterTextCache.DrawMiddle(dc, t, look.Ink, 0, LineHeight);
                }
                at = new Vector(left + 49, 0);
                if (total.Offset != at) total.Offset = at;
                countLeft = left - 23;
                double end = left + 49 + Math.Max(180, totalWidth);
                countRight = end + 7;

                var labels = m.Labels;
                int n = labels == null ? 0 : labels.Count, lit = m.Line ? m.P - 1 : -2;
                labelCount = n;
                while (chips.Count < n) { var c = new Chip(); chips.Add(c); Add(c.Visual); }
                for (int i = n; i < chips.Count; i++) Hide(chips[i]);
                if (n == 0) { Hide(clear); Hide(before); Hide(after); seenA = seenB = shownA = shownB = 0; }
                else
                {
                    double x = end + 14, reserve = Math.Round(130 * look.ChipSize / 29);
                    Draw(clear, ClearAll, lit == -1, true);
                    Put(clear, x);
                    x += clear.Width + 10;
                    for (int i = 0; i < n; i++) Draw(chips[i], labels[i].Text ?? "", lit == i, false);
                    double room = right - x;
                    int a = seenA, b = seenB, t = lit >= 0 ? lit : -1;
                    bool still = b <= n && a < b && Fits(a, b, n, room, reserve) && !(a > 0 && Fits(a - 1, b, n, room, reserve)) && !(b < n && Fits(a, b + 1, n, room, reserve));
                    if (Fits(0, n, n, room, reserve)) { a = 0; b = n; }
                    else if (!m.Line || !still || (t >= 0 && (t < a || t >= b)))
                    {
                        int to = t < 0 ? n - 1 : t;
                        bool back = t >= 0 && t == moreTo ? moreBack : !(t >= 0 && t < a);
                        a = to; b = to + 1;
                        if (back) { while (a > 0 && Fits(a - 1, b, n, room, reserve)) a--; while (b < n && Fits(a, b + 1, n, room, reserve)) b++; }
                        else { while (b < n && Fits(a, b + 1, n, room, reserve)) b++; while (a > 0 && Fits(a - 1, b, n, room, reserve)) a--; }
                    }
                    moreTo = -1;
                    seenA = shownA = a; seenB = shownB = b;
                    if (a > 0) { Draw(before, MoreText(a), false, true); Put(before, x); x += before.Width + 10; } else Hide(before);
                    for (int i = 0; i < n; i++)
                    {
                        if (i < a || i >= b) { Hide(chips[i]); continue; }
                        Put(chips[i], x);
                        x += chips[i].Width + 10;
                    }
                    if (b < n) { Draw(after, MoreText(n - b), false, true); Put(after, x); x += after.Width + 10; } else Hide(after);
                    end = x - 10;
                }
                Game(m, game, about, end + 14 + (n > 0 ? 8 : 0), right);
            }
            catch (Exception ex) { logger.Warn("Kippix: filter line: " + ex.Message); }
        }

        private bool Fits(int a, int b, int n, double room, double reserve)
        {
            double w = (a > 0 ? reserve : 0) + (b < n ? reserve : 0);
            for (int i = a; i < b && i < chips.Count; i++) w += chips[i].Width + 10;
            return w <= room;
        }

        private string MoreText(int n)
        {
            while (moreText.Count <= n) moreText.Add(null);
            return moreText[n] ?? (moreText[n] = string.Format(More, n));
        }

        private static void Hide(Chip c) { if (c.Visual.Opacity != 0) c.Visual.Opacity = 0; c.Left = -1; }

        private static void Put(Chip c, double x)
        {
            c.Left = x;
            if (c.Visual.Offset.X != x) c.Visual.Offset = new Vector(x, 0);
            if (c.Visual.Opacity != 1) c.Visual.Opacity = 1;
        }

        private void Draw(Chip c, string label, bool lit, bool bare)
        {
            if (c.Drawn && c.Lit == lit && string.Equals(c.Text, label)) return;
            c.Drawn = true; c.Text = label; c.Lit = lit;
            var t = text.Get(label, look.ChipSize, !bare, 0);
            double y = (LineHeight - ChipHeight) / 2, corner = Math.Min(look.PillCorner, ChipHeight / 2) - 0.75;
            c.Width = bare ? t.Width + 31 : t.Width + 71;
            using (var dc = c.Visual.RenderOpen())
            {
                if (lit) dc.DrawRoundedRectangle(look.PillFocus, null, new Rect(0, y, c.Width, ChipHeight), corner + 0.75, corner + 0.75);
                else if (!bare) dc.DrawRoundedRectangle(look.ChipFill, look.ChipEdge, new Rect(0.75, y + 0.75, c.Width - 1.5, ChipHeight - 1.5), corner, corner);
                FilterTextCache.DrawMiddle(dc, t, lit ? look.DarkInk : look.Ink, bare ? 15.5 : 21.5, LineHeight);
                if (bare) return;
                dc.PushTransform(FilterLook.Frozen(new TranslateTransform(Math.Round(29.5 + t.Width), (LineHeight - 26) / 2)));
                dc.DrawGeometry(null, lit ? look.CrossDark : look.Cross, FilterLook.CrossShape);
                dc.Pop();
            }
        }

        private void Game(FilterMenu m, string game, string about, double x, double right)
        {
            if (string.IsNullOrEmpty(game)) { if (info.Opacity != 0) info.Opacity = 0; if (sort.Opacity != 0) sort.Opacity = 0; return; }
            if (!string.Equals(game, gameDrawn)) { gameDrawn = game; gameGlyphs = text.Make(game, look.NameSize, true, 0); infoKey = -1; }
            if (!string.Equals(about, aboutDrawn))
            {
                aboutDrawn = about; infoKey = -1;
                string a = about ?? "";
                int cut = a.IndexOf('\n');
                string first = cut < 0 ? a : a.Substring(0, cut), second = cut < 0 ? "" : a.Substring(cut + 1);
                platGlyphs = first.Length > 0 ? text.Get(first, look.NameSize, false, 0) : null;
                aboutGlyphs = second.Length > 0 ? text.Make(second, look.NameSize, false, 0) : null;
            }
            string sorted = m.SortText;
            FilterGlyphs s = string.IsNullOrEmpty(sorted) ? null : text.Get(sorted, look.NameSize, false, 0), plat = platGlyphs, more = aboutGlyphs;
            double name = gameGlyphs.Width;
            double free = right - x - 24 - name - (plat != null ? 22 + plat.Width : 0) - (more != null ? 22 + more.Width : 0) - (s != null ? 14 + s.Width : 0);
            if (free < 0 && s != null) { free += 14 + s.Width; s = null; }
            if (free < 0 && more != null) { free += 22 + more.Width; more = null; }
            if (free < 0 && plat != null) { free += 22 + plat.Width; plat = null; }
            bool shown = true;
            if (free < 0) { name = Math.Floor(name + free); shown = name >= 220; }

            if (sort.Opacity != (s != null ? 1 : 0)) sort.Opacity = s != null ? 1 : 0;
            if (s != null)
            {
                if (!string.Equals(sorted, sortDrawn))
                {
                    sortDrawn = sorted;
                    using (var dc = sort.RenderOpen()) FilterTextCache.DrawMiddle(dc, s, look.Ink, 0, LineHeight);
                }
                var to = new Vector(Math.Round(right - s.Width), 0);
                if (sort.Offset != to) sort.Offset = to;
            }
            if (info.Opacity != (shown ? 1 : 0)) info.Opacity = shown ? 1 : 0;
            if (!shown) return;
            var place = new Vector(Math.Round(x), 0);
            if (info.Offset != place) info.Offset = place;
            double key = name + (plat != null ? 0.25 : 0) + (more != null ? 0.5 : 0);
            if (key == infoKey) return;
            infoKey = key;
            using (var dc = info.RenderOpen())
            {
                dc.DrawRectangle(look.Line, null, new Rect(0, 14, 2, 28));
                var g = name < gameGlyphs.Width ? text.Make(game, look.NameSize, true, name) : gameGlyphs;
                double at = 24;
                FilterTextCache.DrawMiddle(dc, g, look.Ink, at, LineHeight);
                at += name;
                if (plat != null) { FilterTextCache.DrawMiddle(dc, plat, look.Ink, at + 22, LineHeight); at += 22 + plat.Width; }
                if (more != null) FilterTextCache.DrawMiddle(dc, more, look.Ink, at + 22, LineHeight);
            }
        }

        public FilterHit HitAt(Point p)
        {
            try
            {
                if (look != null && p.Y >= -20 && p.Y < LineHeight + 20)
                {
                    if (p.X >= countLeft && p.X < countRight) return new FilterHit(FilterTapKind.Count, 0);
                    if (In(clear, p.X)) return new FilterHit(FilterTapKind.ClearAll, 0);
                    if (In(before, p.X)) { moreTo = shownA - 1; moreBack = true; return new FilterHit(FilterTapKind.More, shownA - 1); }
                    if (In(after, p.X)) { moreTo = shownB; moreBack = false; return new FilterHit(FilterTapKind.More, shownB); }
                    for (int i = shownA; i < shownB && i < chips.Count; i++) if (In(chips[i], p.X)) return new FilterHit(FilterTapKind.Label, i);
                }
            }
            catch (Exception ex) { logger.Warn("Kippix: filter line tap: " + ex.Message); }
            return new FilterHit(FilterTapKind.None, -1);
        }

        private static bool In(Chip c, double x) { return c.Left >= 0 && x >= c.Left && x < c.Left + c.Width; }
    }

    internal sealed class FilterHints : FilterVisualHost
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        public const double LineHeight = 72, Picture = 34, LongPicture = 42;
        private static readonly string[] Keys = { "ButtonPromptLB", "ButtonPromptRB", "ButtonPromptA", "ButtonPromptB", "ButtonPromptY", "ButtonPromptX", "ButtonPromptBack" };
        private static readonly double[] Slot = { 252, 186, 148, 222, 240 };

        public bool Packed;
        public bool Wide;

        private readonly FilterTextCache text;
        private readonly ContentControl[] picture = new ContentControl[7];
        private readonly TranslateTransform[] move = new TranslateTransform[7];
        private readonly DrawingVisual[] word = new DrawingVisual[6];
        private readonly string[] now = new string[6];
        private readonly FilterGlyphs[] drawn = new FilterGlyphs[6];
        private readonly double[] slotLeft = new double[6], slotRight = new double[6];
        private FilterLook look;
        private double placedWidth = -1;

        public FilterHints(FilterTextCache text)
        {
            this.text = text;
            Height = LineHeight;
            IsHitTestVisible = false;
            for (int i = 0; i < 7; i++)
            {
                move[i] = new TranslateTransform();
                picture[i] = new ContentControl { Width = i < 2 ? LongPicture : Picture, Height = Picture, Focusable = false, IsTabStop = false, Opacity = 0, RenderTransform = move[i] };
                picture[i].SetResourceReference(ContentControl.ContentTemplateProperty, Keys[i]);
                Add(picture[i]);
            }
            for (int i = 0; i < 6; i++) { word[i] = new FilterTextVisual(); Add(word[i]); slotLeft[i] = -1; }
        }

        protected override Size MeasureOverride(Size available)
        {
            try { for (int i = 0; i < 7; i++) picture[i].Measure(new Size(picture[i].Width, Picture)); }
            catch (Exception ex) { logger.Warn("Kippix: filter hints measure: " + ex.Message); }
            return new Size(double.IsInfinity(available.Width) ? 0 : available.Width, LineHeight);
        }

        protected override Size ArrangeOverride(Size final)
        {
            try
            {
                for (int i = 0; i < 7; i++) picture[i].Arrange(new Rect(0, (LineHeight - Picture) / 2, picture[i].Width, Picture));
                if (final.Width != placedWidth && look != null) Place(final.Width);
            }
            catch (Exception ex) { logger.Warn("Kippix: filter hints arrange: " + ex.Message); }
            return final;
        }

        public void SetLook(FilterLook look)
        {
            this.look = look;
            for (int i = 0; i < 6; i++) drawn[i] = null;
            placedWidth = -1;
        }

        public void Show(FilterMenu m)
        {
            if (m == null) return;
            Packed = !m.Open;
            Wide = m.Open && m.Zone == FilterZone.Values && m.Group == 0 && m.Text == null;
            Show(m.Hints());
        }

        public void Show(string[] words)
        {
            try
            {
                if (look == null || words == null) return;
                bool seven = words.Length >= 7;
                for (int i = 0; i < 6; i++)
                {
                    string w = seven ? (i == 0 ? words[1] ?? words[0] : words[i + 1]) : i < words.Length ? words[i] : null;
                    now[i] = string.IsNullOrEmpty(w) ? null : w;
                }
                Place(double.IsNaN(Width) ? RenderSize.Width : Width);
            }
            catch (Exception ex) { logger.Warn("Kippix: filter hints: " + ex.Message); }
        }

        private void Place(double width)
        {
            placedWidth = width;
            double x = 0;
            for (int i = 0; i < 6; i++)
            {
                string w = now[i];
                double pictures = i == 0 ? 2 * LongPicture + 9 : Picture, own = i == 1 && Wide ? 234 : i < 5 ? Slot[i] : 0;
                if (w == null)
                {
                    if (word[i].Opacity != 0) word[i].Opacity = 0;
                    if (i == 0) Picture0(false, 0);
                    else if (picture[i + 1].Opacity != 0) picture[i + 1].Opacity = 0;
                    slotLeft[i] = -1;
                    if (!Packed) x += own;
                    continue;
                }
                double most = Packed || i == 5 ? 600 : own - pictures - 9 - 14;
                var g = text.Get(w, look.HintSize, false, 0);
                if (g.Width > most) g = text.Get(w, look.HintSize, false, most);
                if (!ReferenceEquals(g, drawn[i]))
                {
                    drawn[i] = g;
                    using (var dc = word[i].RenderOpen()) FilterTextCache.DrawMiddle(dc, g, look.Sub, 0, LineHeight);
                }
                double whole = pictures + 9 + g.Width, left = i == 5 ? Math.Max(x, width - whole) : x;
                if (i == 0) Picture0(true, left);
                else
                {
                    if (move[i + 1].X != left) move[i + 1].X = left;
                    if (picture[i + 1].Opacity != 1) picture[i + 1].Opacity = 1;
                }
                var at = new Vector(Math.Round(left + pictures + 9), 0);
                if (word[i].Offset != at) word[i].Offset = at;
                if (word[i].Opacity != 1) word[i].Opacity = 1;
                slotLeft[i] = left; slotRight[i] = left + whole;
                x += Packed ? whole + 44 : own;
            }
        }

        private void Picture0(bool on, double left)
        {
            for (int k = 0; k < 2; k++)
            {
                if (picture[k].Opacity != (on ? 1 : 0)) picture[k].Opacity = on ? 1 : 0;
                double to = left + k * (LongPicture + 9);
                if (on && move[k].X != to) move[k].X = to;
            }
        }

        public FilterHit HitAt(Point p)
        {
            try
            {
                if (p.Y >= 0 && p.Y < LineHeight + 22)
                    for (int i = 0; i < 6; i++)
                    {
                        if (slotLeft[i] < 0 || p.X < slotLeft[i] - 14 || p.X >= slotRight[i] + 14) continue;
                        return new FilterHit(FilterTapKind.Hint, i == 0 ? (p.X < slotLeft[0] + LongPicture + 4 ? 0 : 1) : i + 1);
                    }
            }
            catch (Exception ex) { logger.Warn("Kippix: filter hints tap: " + ex.Message); }
            return new FilterHit(FilterTapKind.None, -1);
        }
    }
}
