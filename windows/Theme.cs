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
    internal static readonly Font Body = Face(14), Small = Face(13), Tiny = Face(12), Medium = Face(14, true),
        Em = Face(16, true), Heading = Face(19, true), Metric = Face(22, false, "Segoe UI Semibold"),
        Brand = Face(20, false, "Georgia"), Number = Face(14, false, "Segoe UI"),
        NumberSmall = Face(13, false, "Segoe UI");

    static Font Face(float size, bool bold = false, string family = "Microsoft YaHei UI") {
        return new Font(family, size * Ui.Scale, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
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
        var label = new PaperLabel {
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

    internal static void PaintCell(DataGridViewCellPaintingEventArgs e, bool text = true) {
        bool header = e.RowIndex < 0;
        var rect = e.CellBounds;
        var style = e.CellStyle;
        bool selected = !header && (e.State & DataGridViewElementStates.Selected) != 0;
        using (var bg = new SolidBrush(selected ? style.SelectionBackColor : style.BackColor))
            e.Graphics.FillRectangle(bg, rect);
        using (var rule = new Pen(header ? Line : Color.FromArgb(140, Line)))
            e.Graphics.DrawLine(rule, rect.Left, rect.Bottom - 1, rect.Right - 1, rect.Bottom - 1);
        if (text) {
            var align = style.Alignment == DataGridViewContentAlignment.MiddleRight ? StringAlignment.Far :
                style.Alignment == DataGridViewContentAlignment.MiddleCenter ? StringAlignment.Center : StringAlignment.Near;
            rect.Inflate(-Ui.Px(align == StringAlignment.Center ? 2 : 8), 0);
            Ui.Text(e.Graphics, Convert.ToString(e.FormattedValue), style.Font, rect,
                selected ? style.SelectionForeColor : style.ForeColor, align);
        }
        e.Handled = true;
    }

    internal static void DrawWarning(Graphics g, Rectangle cell, string text) {
        var font = Small;
        int pw = Math.Min(cell.Width - Ui.Px(8), TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding).Width + Ui.Px(16));
        int ph = Math.Min(cell.Height - Ui.Px(10), Ui.Px(23));
        int px = cell.Left + Ui.Px(6);
        var pr = new Rectangle(px, cell.Top + (cell.Height - ph) / 2, pw, ph);
        var saved = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Box(g, pr, Ui.Px(5), RedSoft, RedSoft);
        Ui.Text(g, text, font, pr, Red, StringAlignment.Center);
        g.Restore(saved);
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
            Padding = new Padding(Ui.Px(5)), BackColor = Surface, ForeColor = Ink
        };
    }

    internal static ToolStripMenuItem Item(ContextMenuStrip menu, string text, Action run, int width = 224) {
        var entry = new ToolStripMenuItem(text, null, (s, e) => { if (run != null) run(); }) {
            AutoSize = false, Width = Ui.Px(width), Height = Ui.Px(34), Padding = new Padding(Ui.Px(8), 0, Ui.Px(8), 0)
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
                Box(e.Graphics, new Rectangle(Ui.Px(2), Ui.Px(1), e.Item.Width - Ui.Px(4), e.Item.Height - Ui.Px(2)), Ui.Px(6), Sand, Sand);
            }
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
            var rect = new Rectangle(Ui.Px(12), 0, e.Item.Width - Ui.Px(24), e.Item.Height);
            Ui.Text(e.Graphics, e.Text, e.TextFont, rect, e.Item.Enabled ? Ink : Quiet);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) {
            using (var p = new Pen(Line)) e.Graphics.DrawLine(p, Ui.Px(10), e.Item.Height / 2, e.Item.Width - Ui.Px(10), e.Item.Height / 2);
        }
    }
}

// The two live routes stay side by side even when the ranking is filtered.
internal sealed class OutletButton : Button {
    readonly string service;
    string caption;
    bool hot;

    internal OutletButton(Control host, string name) {
        service = caption = name;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseMnemonic = false;
        Font = Theme.Em;
        DoubleBuffered = true;
        Text = "—";
        Enabled = false;
        host.Controls.Add(this);
    }

    internal void UpdateRoute(string route, int? count, bool available) {
        caption = service + (count.HasValue ? "   ·   " + count + " 个候选" : "");
        Text = String.IsNullOrEmpty(route) ? "—" : route;
        AccessibleName = caption + "，当前出口 " + Text + (available ? "，查看详情" : "");
        Enabled = available;
        Cursor = available ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        Ui.Canvas(g);
        int w = Ui.Dip(Width), h = Ui.Dip(Height);
        g.Clear(Theme.Paper);
        if (Enabled && hot) Theme.Box(g, new Rectangle(0, 0, w, h), 8, Theme.Sand, Theme.Sand);
        if (Focused && ShowFocusCues) Theme.Box(g, new Rectangle(0, 0, w, h), 8, Theme.Warm, Theme.Clay);
        Ui.Caption(g, caption, Theme.Small, new Rectangle(8, 3, w - 16, 20), Theme.Quiet);
        Ui.Caption(g, Text, Font, new Rectangle(8, 23, w - (Enabled ? 38 : 16), 26), Theme.Ink);
        if (Enabled) Theme.Glyph(g, "next", w - 24, (h - 16) / 2, hot ? Theme.Clay : Theme.Quiet);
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
        Ui.Canvas(g);
        int width = Ui.Dip(Width), height = Ui.Dip(Height);
        bool primary = style == "primary", tab = style == "tab", wire = style == "outline", chip = style == "chip",
            toggle = style == "toggle" || AccessibleRole == AccessibleRole.CheckButton;
        Color fg = !Enabled ? Theme.Quiet : primary ? (Theme.Dark ? Theme.Paper : Color.White) : chip ? Theme.Clay : tab && !active ? Theme.Quiet : Theme.Ink;
        Color bg = Parent != null ? Parent.BackColor : Theme.Paper;
        if (wire) bg = active ? Theme.Warm : Theme.Surface;
        if (chip) bg = Theme.Warm;
        if (hot && Enabled) bg = pressed ? Theme.Line : Theme.Sand;
        if (primary) bg = !Enabled ? Theme.Sand : hot ? Color.FromArgb(165, 68, 40) : Theme.Clay;
        g.Clear(Parent != null ? Parent.BackColor : Theme.Paper);
        var bounds = new Rectangle(0, 0, width, height);
        if (tab) bounds.Inflate(0, -4);
        Theme.Box(g, bounds, 8, bg, (wire || chip) ? (active ? Theme.Clay : Theme.Line) : bg);
        if (tab && active) using (var p = new Pen(Theme.Clay, 2)) g.DrawLine(p, 8, height - 2, width - 8, height - 2);
        var font = tab && active ? Theme.Medium : Font;
        int w = Ui.Dip(TextRenderer.MeasureText(Text, font, Size.Empty, TextFormatFlags.NoPadding).Width);
        bool trailing = glyph == "down";
        int iw = String.IsNullOrEmpty(glyph) ? 0 : Text.Length == 0 ? 16 : 22;
        int x = trailing ? 10 : Math.Max(4, (width - w - iw) / 2);
        if (iw > 0) Theme.Glyph(g, glyph, trailing ? width - 22 : x, (height - 16) / 2, trailing ? Theme.Quiet : fg);
        var rect = trailing
            ? new Rectangle(10, 0, Math.Max(10, width - 34), height)
            : iw == 0 && !toggle
                ? new Rectangle(4, 0, width - 8, height)
                : new Rectangle(x + iw, 0, width - x - iw - 2, height);
        if (toggle) {
            rect = new Rectangle(12, 0, width - 72, height);
            Theme.Box(g, new Rectangle(width - 50, height / 2 - 11, 39, 22), 10, active ? Theme.Clay : Theme.Quiet, active ? Theme.Clay : Theme.Quiet);
            g.FillEllipse(Brushes.White, width - (active ? 30 : 47), height / 2 - 8, 16, 16);
        }
        var align = (iw == 0 && !toggle && !trailing) ? StringAlignment.Center : StringAlignment.Near;
        if (Text.Length > 0) Ui.Caption(g, Text, font, rect, fg, align);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(new Rectangle(0, 0, width, height), -4, -4), fg, bg);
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
        AccessibleName = placeholderText;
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

    protected override bool ProcessCmdKey(ref Message msg, Keys key) {
        if (key == Keys.Space || key == Keys.Enter || key == (Keys.Alt | Keys.Down)) {
            OpenMenu();
            return true;
        }
        return base.ProcessCmdKey(ref msg, key);
    }

    void OpenMenu() {
        if (!Enabled || items.Count == 0) return;
        menu.Items.Clear();
        int menuW = Math.Max(Ui.Dip(Width), 180);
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
        menu.Show(this, new Point(0, Height + Ui.Px(4)));
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        Ui.Canvas(g);
        int width = Ui.Dip(Width), height = Ui.Dip(Height);
        g.Clear(Parent != null ? Parent.BackColor : Theme.Paper);
        Color bg = !Enabled ? Theme.Sand : hot ? Theme.Sand : Theme.Surface;
        Color edge = Focused ? Theme.Clay : Theme.Line;
        Theme.Box(g, new Rectangle(0, 0, width, height), 8, bg, edge);
        string text = string.IsNullOrEmpty(selectedValue) ? placeholder : selectedValue;
        Color fg = !Enabled || string.IsNullOrEmpty(selectedValue) ? Theme.Quiet : Theme.Ink;
        Ui.Caption(g, text, Font, new Rectangle(11, 0, Math.Max(10, width - 32), height), fg);
        Theme.Glyph(g, "down", width - 22, (height - 16) / 2, Theme.Quiet);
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
        AccessibleName = "时间范围，" + labels[selectedIndex];
        Font = Theme.Small;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        host.Controls.Add(this);
    }

    int HitTest(int x) {
        x = Ui.Dip(x);
        if (keys.Length == 0 || Ui.Dip(Width) <= 6) return -1;
        float segW = (float)(Ui.Dip(Width) - 6) / keys.Length;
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
        if (e.Button == MouseButtons.Left) SelectRange(HitTest(e.X));
    }

    internal void SelectRange(int idx) {
        if (idx < 0 || idx >= keys.Length || idx == selectedIndex) return;
        selectedIndex = idx;
        AccessibleName = "时间范围，" + labels[idx];
        Invalidate();
        if (SelectionChanged != null) SelectionChanged(keys[idx]);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys key) {
        if (key == Keys.Left || key == Keys.Right) {
            SelectRange(selectedIndex + (key == Keys.Left ? -1 : 1));
            return true;
        }
        return base.ProcessCmdKey(ref msg, key);
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        Ui.Canvas(g);
        int width = Ui.Dip(Width), height = Ui.Dip(Height);
        g.Clear(Parent != null ? Parent.BackColor : Theme.Paper);
        Theme.Box(g, new Rectangle(0, 0, width, height), 8, Theme.Sand, Theme.Sand);
        if (keys.Length == 0) return;
        float segW = (float)(width - 6) / keys.Length;
        for (int i = 0; i < keys.Length; i++) {
            var r = new Rectangle((int)(3 + i * segW), 3, Math.Max(10, (int)segW), height - 6);
            if (i == selectedIndex) {
                Theme.Box(g, r, 6, Theme.Surface, Focused && ShowFocusCues ? Theme.Clay : Theme.Line);
            }
            Color fg = i == selectedIndex ? Theme.Ink : i == hoverIndex ? Theme.Ink : Theme.Quiet;
            Font f = i == selectedIndex ? Theme.Medium : Font;
            Ui.Caption(g, labels[i], f, r, fg, StringAlignment.Center);
        }
    }
}
