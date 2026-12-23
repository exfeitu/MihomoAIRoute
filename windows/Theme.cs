using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class Theme {
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    internal static bool Dark { get; private set; }
    internal static Color Paper = Hex("FAF9F5"), Surface = Hex("FFFFFF"), Sand = Hex("EFECE4"),
        Line = Hex("DFDCD2"), Ink = Hex("141413"), Quiet = Hex("524F48"), Clay = Hex("C2522E"),
        Warm = Hex("F6E7DD"), Green = Hex("1D6A48"), GreenSoft = Hex("E5F3EC"),
        Red = Hex("B03326"), RedSoft = Hex("FBEAE7"), Blue = Hex("3453A6"),
        Amber = Hex("B36B14");

    internal static void SetDark(bool dark) {
        Dark = dark;
        if (dark) {
            Paper = Hex("191816");
            Surface = Hex("23211E");
            Sand = Hex("2D2A26");
            Line = Hex("3E3A34");
            Ink = Hex("F5F3EE");
            Quiet = Hex("B4AEA2");
            Clay = Hex("E58262");
            Warm = Hex("3A2821");
            Green = Hex("5ED19B");
            GreenSoft = Hex("1D3329");
            Red = Hex("EC7668");
            RedSoft = Hex("3A221F");
            Blue = Hex("8FA9FA");
            Amber = Hex("F0AE4A");
        } else {
            Paper = Hex("FAF9F5");
            Surface = Hex("FFFFFF");
            Sand = Hex("EFECE4");
            Line = Hex("DFDCD2");
            Ink = Hex("141413");
            Quiet = Hex("524F48");
            Clay = Hex("C2522E");
            Warm = Hex("F6E7DD");
            Green = Hex("1D6A48");
            GreenSoft = Hex("E5F3EC");
            Red = Hex("B03326");
            RedSoft = Hex("FBEAE7");
            Blue = Hex("3453A6");
            Amber = Hex("B36B14");
        }
    }

    static int ColorRef(Color c) { return c.R | (c.G << 8) | (c.B << 16); }

    internal static void StyleWindow(Form form) {
        if (form == null || !form.IsHandleCreated) return;
        try {
            int darkVal = Dark ? 1 : 0;
            DwmSetWindowAttribute(form.Handle, 20, ref darkVal, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
            int caption = ColorRef(Paper);
            DwmSetWindowAttribute(form.Handle, 35, ref caption, sizeof(int)); // DWMWA_CAPTION_COLOR
            int text = ColorRef(Ink);
            DwmSetWindowAttribute(form.Handle, 36, ref text, sizeof(int)); // DWMWA_TEXT_COLOR
            int border = ColorRef(Line);
            DwmSetWindowAttribute(form.Handle, 34, ref border, sizeof(int)); // DWMWA_BORDER_COLOR
            int round = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(form.Handle, 33, ref round, sizeof(int)); // DWMWA_WINDOW_CORNER_PREFERENCE
        } catch { }
    }

    static Color Hex(string s) { return ColorTranslator.FromHtml("#" + s); }
    internal static readonly Font Body = Face(10f), Small = Face(9.2f), Tiny = Face(8.8f), Medium = Face(10f, true),
        Em = Face(12.2f, true), Heading = Face(14.5f, true), Metric = Face(17f, true),
        Brand = new Font("Georgia", 14.5f, FontStyle.Bold),
        Number = new Font("Consolas", 10.5f), NumberSmall = new Font("Consolas", 9.6f);

    static Font Face(float pt, bool bold = false) {
        return new Font("Microsoft YaHei UI", pt, bold ? FontStyle.Bold : FontStyle.Regular);
    }

    internal static string FormatBytes(long bytes) {
        if (bytes < 0) bytes = 0;
        double v = bytes;
        string[] units = { "B", "KiB", "MiB", "GiB", "TiB" };
        int i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        if (i == 0) return ((long)v).ToString() + " B";
        return v.ToString(v >= 100 ? "0.0" : "0.00") + " " + units[i];
    }

    internal static string FormatSpeed(long bytesPerSec) {
        if (bytesPerSec < 0) bytesPerSec = 0;
        double v = bytesPerSec;
        string[] units = { "B/s", "K/s", "M/s", "G/s" };
        int i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        if (i == 0) return ((long)v).ToString() + " B/s";
        return v.ToString(v >= 100 ? "0" : "0.0") + " " + units[i];
    }

    internal static Label Label(Control host, string text, Font font, Color color) {
        var label = new Label {
            Text = text, ForeColor = color, Font = font, AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false
        };
        host.Controls.Add(label);
        return label;
    }

    internal static void Box(Graphics g, Rectangle rect, int radius, Color fill, Color edge) {
        if (rect.Width <= 2 || rect.Height <= 2) return;
        int d = Math.Min(radius * 2, Math.Min(rect.Width - 1, rect.Height - 1));
        int w = rect.Width - 1, h = rect.Height - 1, x = rect.X, y = rect.Y;
        using (var p = new GraphicsPath())
        using (var brush = new SolidBrush(fill))
        using (var pen = new Pen(edge)) {
            p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90); p.CloseFigure();
            g.FillPath(brush, p);
            if (edge != fill) g.DrawPath(pen, p);
        }
    }

    internal static void DrawPill(Graphics g, Rectangle cell, string text, Font font, Color fg, Color bg, bool centered = true) {
        var sz = TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding);
        int pw = Math.Min(cell.Width - 8, sz.Width + 16);
        int ph = Math.Min(cell.Height - 10, 24);
        int px = centered ? cell.Left + (cell.Width - pw) / 2 : cell.Left + 6;
        int py = cell.Top + (cell.Height - ph) / 2;
        var pr = new Rectangle(px, py, pw, ph);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Box(g, pr, ph / 2, bg, bg);
        TextRenderer.DrawText(g, text, font, pr, fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    internal static void Glyph(Graphics g, string kind, int x, int y, Color color) {
        var saved = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(x, y);
        using (var pen = new Pen(color, 1.55f))
        using (var brush = new SolidBrush(color)) {
            pen.StartCap = pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            switch (kind) {
                case "route":
                    // Modern obsidian squircle + ivory & terracotta kinetic mark matching app icon
                    Box(g, new Rectangle(0, 0, 26, 26), 7, Dark ? Hex("2C2925") : Hex("1C1A18"), Dark ? Hex("4A443C") : Hex("1C1A18"));
                    using (var pIvory = new Pen(Hex("F7F4EE"), 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
                        g.DrawLines(pIvory, new[] { new PointF(6.5f, 17.2f), new PointF(12.2f, 11.4f), new PointF(12.2f, 18.6f) });
                    }
                    using (var pClay = new Pen(Hex("E67D58"), 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
                        g.DrawLines(pClay, new[] { new PointF(12.5f, 7.2f), new PointF(19.5f, 7.2f), new PointF(19.5f, 14.2f) });
                        g.DrawLine(pClay, new PointF(13.0f, 13.8f), new PointF(19.0f, 7.8f));
                    }
                    break;
                case "scan":
                    g.DrawArc(pen, 2, 2, 12, 12, -52, 293);
                    g.DrawLines(pen, new[] { new Point(10, 4), new Point(13, 3), new Point(13, 0) });
                    break;
                case "pause": pen.Width = 2.2f; g.DrawLine(pen, 5, 3, 5, 13); g.DrawLine(pen, 11, 3, 11, 13); break;
                case "play": g.FillPolygon(brush, new[] { new Point(4, 2), new Point(14, 8), new Point(4, 14) }); break;
                case "more": for (int i = 1; i < 15; i += 6) g.FillEllipse(brush, i, 7, 2.6f, 2.6f); break;
                case "down": g.DrawLines(pen, new[] { new Point(3, 6), new Point(8, 11), new Point(13, 6) }); break;
                case "tick": g.DrawLines(pen, new[] { new Point(2, 8), new Point(6, 12), new Point(14, 4) }); break;
                case "next": g.DrawLines(pen, new[] { new Point(6, 3), new Point(11, 8), new Point(6, 13) }); break;
                case "moon":
                    g.DrawArc(pen, 3, 2, 11, 11, 55, 230);
                    g.DrawArc(pen, 6, 3, 8, 9, 100, 150);
                    break;
                case "sun":
                    g.DrawEllipse(pen, 5, 5, 6, 6);
                    g.DrawLine(pen, 8, 1, 8, 3); g.DrawLine(pen, 8, 13, 8, 15);
                    g.DrawLine(pen, 1, 8, 3, 8); g.DrawLine(pen, 13, 8, 15, 8);
                    break;
            }
        }
        g.Restore(saved);
    }

    internal static ContextMenuStrip Menu() {
        return new ContextMenuStrip {
            Renderer = new PaperMenu(), ShowImageMargin = false, Font = Body,
            Padding = new Padding(5), BackColor = Surface, ForeColor = Ink
        };
    }

    internal static ToolStripMenuItem Item(ContextMenuStrip menu, string text, Action run, int width = 224) {
        var entry = new ToolStripMenuItem(text, null, (s, e) => { if (run != null) run(); }) {
            AutoSize = false, Width = width, Height = 34, Padding = new Padding(8, 0, 8, 0)
        };
        menu.Items.Add(entry);
        return entry;
    }

    class PaperMenu : ToolStripRenderer {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Surface); }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) {
            using (var p = new Pen(Line)) e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) {
            if (e.Item.Selected && e.Item.Enabled) {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Box(e.Graphics, new Rectangle(2, 1, e.Item.Width - 4, e.Item.Height - 2), 6, Sand, Sand);
            }
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
            e.TextColor = e.Item.Enabled ? Ink : Quiet;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) {
            using (var p = new Pen(Line)) e.Graphics.DrawLine(p, 10, 3, e.Item.Width - 10, 3);
        }
    }
}

internal class PaperButton : Button {
    readonly string style;
    bool hot, pressed, active;
    string glyph;
    internal bool Active {
        get { return active; }
        set { active = value; Invalidate(); }
    }
    internal string Glyph {
        get { return glyph; }
        set { glyph = value; Invalidate(); }
    }
    internal PaperButton(Control parent, string label, string style, string symbol, Action action) {
        this.style = style; glyph = symbol;
        Text = label; Font = Theme.Body; FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand; UseMnemonic = false; UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        parent.Controls.Add(this);
        Click += (s, e) => { if (action != null) action(); };
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = pressed = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed = true; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed = false; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool primary = style == "primary", tab = style == "tab", wire = style == "outline", chip = style == "chip",
            toggle = style == "toggle" || AccessibleRole == AccessibleRole.CheckButton;
        Color fg = !Enabled ? Theme.Quiet : primary ? Color.White : chip ? Theme.Clay : tab && !active ? Theme.Quiet : Theme.Ink;
        Color bg = Parent != null ? Parent.BackColor : Theme.Paper;
        if (wire) bg = active ? Theme.Warm : Theme.Surface;
        if (chip) bg = Theme.Warm;
        if (hot && Enabled) bg = pressed ? Theme.Line : Theme.Sand;
        if (primary) bg = !Enabled ? Theme.Sand : hot ? Color.FromArgb(165, 68, 40) : Theme.Clay;
        g.Clear(Parent != null ? Parent.BackColor : Theme.Paper);
        var bounds = ClientRectangle;
        if (tab) bounds.Inflate(0, -4);
        Theme.Box(g, bounds, 8, bg, (wire || chip) ? (active ? Theme.Clay : Theme.Line) : bg);
        if (tab && active) using (var p = new Pen(Theme.Clay, 2)) g.DrawLine(p, 8, Height - 2, Width - 8, Height - 2);
        var font = tab && active ? Theme.Medium : Font;
        int w = TextRenderer.MeasureText(Text, font, Size.Empty, TextFormatFlags.NoPadding).Width;
        bool trailing = glyph == "down";
        int iw = String.IsNullOrEmpty(glyph) ? 0 : Text.Length == 0 ? 16 : 22;
        int x = trailing ? 10 : Math.Max(4, (Width - w - iw) / 2);
        if (iw > 0) Theme.Glyph(g, glyph, trailing ? Width - 22 : x, (Height - 16) / 2, trailing ? Theme.Quiet : fg);
        var rect = trailing
            ? new Rectangle(10, 0, Math.Max(10, Width - 34), Height)
            : iw == 0 && !toggle
                ? new Rectangle(4, 0, Width - 8, Height)
                : new Rectangle(x + iw, 0, Width - x - iw - 2, Height);
        if (toggle) {
            rect = new Rectangle(12, 0, Width - 72, Height);
            Theme.Box(g, new Rectangle(Width - 50, Height / 2 - 11, 39, 22), 10, active ? Theme.Clay : Theme.Quiet, active ? Theme.Clay : Theme.Quiet);
            g.FillEllipse(Brushes.White, Width - (active ? 30 : 47), Height / 2 - 8, 16, 16);
        }
        var align = (iw == 0 && !toggle && !trailing) ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left;
        if (Text.Length > 0) TextRenderer.DrawText(g, Text, font, rect, fg, align | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -4, -4), fg, bg);
    }
}

// Modern Claude-style custom dropdown replacing native WinForms ComboBox
internal sealed class PaperSelect : Control {
    readonly List<string> items = new List<string>();
    readonly ContextMenuStrip menu = Theme.Menu();
    string selectedValue = "";
    string placeholder = "请选择";
    bool hot;
    internal Action<string> SelectionChanged;

    internal string SelectedValue {
        get { return selectedValue; }
        set { selectedValue = value ?? ""; Invalidate(); }
    }

    internal string Placeholder {
        get { return placeholder; }
        set { placeholder = value ?? ""; Invalidate(); }
    }

    internal PaperSelect(Control host, string placeholderText = "请选择") {
        placeholder = placeholderText;
        Font = Theme.Small;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        host.Controls.Add(this);
        Click += (s, e) => OpenMenu();
    }

    internal void SetItems(IEnumerable<string> list, string keepOrDefault = null) {
        items.Clear();
        if (list != null) {
            foreach (var it in list) if (it != null) items.Add(it);
        }
        if (keepOrDefault != null) selectedValue = keepOrDefault;
        else if (!items.Contains(selectedValue)) selectedValue = items.Count > 0 ? items[0] : "";
        Invalidate();
    }

    internal bool HasItems { get { return items.Count > 0; } }

    void OpenMenu() {
        if (!Enabled || items.Count == 0) return;
        menu.Items.Clear();
        int menuW = Math.Max(Width, 180);
        foreach (var it in items) {
            string val = it;
            string display = string.IsNullOrEmpty(val) ? placeholder : val;
            var mi = Theme.Item(menu, display, () => {
                if (selectedValue != val) {
                    selectedValue = val;
                    Invalidate();
                    if (SelectionChanged != null) SelectionChanged(val);
                }
            }, menuW);
            if (val == selectedValue) mi.Font = Theme.Medium;
        }
        menu.Show(this, new Point(0, Height + 4));
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent != null ? Parent.BackColor : Theme.Paper);
        Color bg = !Enabled ? Theme.Sand : hot ? Theme.Sand : Theme.Surface;
        Color edge = Focused ? Theme.Clay : Theme.Line;
        Theme.Box(g, ClientRectangle, 8, bg, edge);
        string text = string.IsNullOrEmpty(selectedValue) ? placeholder : selectedValue;
        Color fg = !Enabled || string.IsNullOrEmpty(selectedValue) ? Theme.Quiet : Theme.Ink;
        TextRenderer.DrawText(g, text, Font, new Rectangle(11, 0, Math.Max(10, Width - 32), Height), fg,
            TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
        Theme.Glyph(g, "down", Width - 22, (Height - 16) / 2, Theme.Quiet);
    }

    protected override void Dispose(bool disposing) {
        if (disposing) menu.Dispose();
        base.Dispose(disposing);
    }
}

// Claude-style segmented control for time ranges
internal sealed class SegmentedBar : Control {
    readonly string[] keys, labels;
    int selectedIndex;
    int hoverIndex = -1;
    internal Action<string> SelectionChanged;

    internal SegmentedBar(Control host, string[] keys, string[] labels, int initialIndex = 0) {
        this.keys = keys;
        this.labels = labels;
        selectedIndex = initialIndex;
        Font = Theme.Small;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        host.Controls.Add(this);
    }

    int HitTest(int x) {
        if (keys.Length == 0 || Width <= 6) return -1;
        float segW = (float)(Width - 6) / keys.Length;
        int idx = (int)((x - 3) / segW);
        return idx >= 0 && idx < keys.Length ? idx : -1;
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        int idx = HitTest(e.X);
        if (idx != hoverIndex) { hoverIndex = idx; Invalidate(); }
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hoverIndex = -1; Invalidate(); }
    protected override void OnMouseClick(MouseEventArgs e) {
        base.OnMouseClick(e);
        int idx = HitTest(e.X);
        if (idx >= 0 && idx != selectedIndex) {
            selectedIndex = idx;
            Invalidate();
            if (SelectionChanged != null) SelectionChanged(keys[idx]);
        }
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent != null ? Parent.BackColor : Theme.Paper);
        Theme.Box(g, ClientRectangle, 8, Theme.Sand, Theme.Sand);
        if (keys.Length == 0) return;
        float segW = (float)(Width - 6) / keys.Length;
        for (int i = 0; i < keys.Length; i++) {
            var r = new Rectangle((int)(3 + i * segW), 3, Math.Max(10, (int)segW), Height - 6);
            if (i == selectedIndex) {
                Theme.Box(g, r, 6, Theme.Surface, Theme.Line);
            }
            Color fg = i == selectedIndex ? Theme.Ink : i == hoverIndex ? Theme.Ink : Theme.Quiet;
            Font f = i == selectedIndex ? Theme.Medium : Font;
            TextRenderer.DrawText(g, labels[i], f, r, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }
}
