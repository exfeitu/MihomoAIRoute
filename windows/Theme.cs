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
    internal static Color Sidebar, Selected, Paper, Surface, Sand, Line, Ink, Quiet, Clay, Warm,
        Green, GreenSoft, Red, RedSoft, Primary, Amber;
    internal static Color DownloadBar, UploadBar, DownloadText, UploadText, SectionRule, RowRule, ScrollThumb;

    static Theme() { SetDark(false); }

    internal static void SetDark(bool dark) {
        Dark = dark;
        if (dark) {
            Sidebar = Hex("191816");
            Selected = Hex("493328");
            Paper = Hex("232220");
            Surface = Hex("2E2D2A");
            Sand = Hex("302F2C");
            Line = Hex("494742");
            Ink = Hex("F5F3EE");
            Quiet = Hex("BDB9AF");
            Clay = Hex("F09A79");
            Warm = Hex("402E26");
            Green = Hex("5ED19B");
            GreenSoft = Hex("1D3329");
            Red = Hex("EC7668");
            RedSoft = Hex("3A221F");
            Primary = Hex("E68A67");
            Amber = Hex("F0AE4A");
            DownloadBar = DownloadText = Hex("60EFBA");
            UploadBar = Hex("546BE1");
            UploadText = Hex("A3BAFF");
            SectionRule = Hex("77736A");
            RowRule = Hex("494742");
            ScrollThumb = Hex("939087");
        } else {
            Sidebar = Hex("F2F0E9");
            Selected = Hex("F0DFD2");
            Paper = Hex("FAF9F5");
            Surface = Hex("FFFFFF");
            Sand = Hex("EFEDE6");
            Line = Hex("DFDCD2");
            Ink = Hex("141413");
            Quiet = Hex("58564F");
            Clay = Hex("A34324");
            Warm = Hex("F6E7DD");
            Green = Hex("1D6A48");
            GreenSoft = Hex("E5F3EC");
            Red = Hex("B03326");
            RedSoft = Hex("FBEAE7");
            Primary = Hex("BF502D");
            Amber = Hex("B36B14");
            DownloadBar = Hex("009B77");
            DownloadText = Hex("006A54");
            UploadBar = UploadText = Hex("23377F");
            SectionRule = Hex("A7A297");
            RowRule = Hex("D9D6CD");
            ScrollThumb = Hex("89857B");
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
        Brand = Face(15, false, "Segoe UI Semibold"), Number = Face(14, false, "Segoe UI"),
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

    internal static void PaintCell(DataGridViewCellPaintingEventArgs e, bool text = true, Color? ruleColor = null) {
        bool header = e.RowIndex < 0;
        var rect = e.CellBounds;
        var style = e.CellStyle;
        bool selected = !header && (e.State & DataGridViewElementStates.Selected) != 0;
        using (var bg = new SolidBrush(selected ? Warm : style.BackColor))
            e.Graphics.FillRectangle(bg, rect);
        using (var rule = new Pen(ruleColor ?? (header ? Line : Color.FromArgb(140, Line))))
            e.Graphics.DrawLine(rule, rect.Left, rect.Bottom - 1, rect.Right - 1, rect.Bottom - 1);
        if (text) {
            var align = style.Alignment == DataGridViewContentAlignment.MiddleRight ? StringAlignment.Far :
                style.Alignment == DataGridViewContentAlignment.MiddleCenter ? StringAlignment.Center : StringAlignment.Near;
            rect.Inflate(-Ui.Px(align == StringAlignment.Center ? 2 : 8), 0);
            Ui.Text(e.Graphics, Convert.ToString(e.FormattedValue), style.Font, rect,
                selected ? Ink : style.ForeColor, align);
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
                case "nodes":
                    g.DrawLine(pen, 5, 4, 11, 4); g.DrawLine(pen, 4, 6, 7, 11); g.DrawLine(pen, 12, 6, 9, 11);
                    g.DrawEllipse(pen, 1, 2, 4, 4); g.DrawEllipse(pen, 11, 2, 4, 4); g.DrawEllipse(pen, 6, 10, 4, 4);
                    break;
                case "history":
                    g.DrawArc(pen, 2, 2, 12, 12, 199, 304);
                    g.DrawLines(pen, new[] { new Point(1, 2), new Point(1, 6), new Point(5, 6) });
                    g.DrawLines(pen, new[] { new Point(8, 5), new Point(8, 8), new Point(10, 10) });
                    break;
                case "traffic":
                    g.DrawLine(pen, 2, 13, 2, 9); g.DrawLine(pen, 6, 13, 6, 4);
                    g.DrawLine(pen, 10, 13, 10, 7); g.DrawLine(pen, 14, 13, 14, 2);
                    break;
                case "panel":
                    using (var frame = new GraphicsPath()) {
                        frame.AddArc(1,2,4,4,180,90); frame.AddArc(11,2,4,4,270,90);
                        frame.AddArc(11,10,4,4,0,90); frame.AddArc(1,10,4,4,90,90);
                        frame.CloseFigure();
                        g.DrawPath(pen,frame);
                    }
                    g.DrawLine(pen, 6, 2, 6, 14);
                    break;
                case "settings":
                    for (int i = 0; i < 3; i++) {
                        int cy = 3 + i * 5, cx = i == 1 ? 5 : 11;
                        g.DrawLine(pen, 1, cy, cx-2, cy); g.DrawLine(pen, cx+2, cy, 15, cy);
                        g.DrawEllipse(pen, cx-1.8f, cy-1.8f, 3.6f, 3.6f);
                    }
                    break;
                case "spark":
                    using (var star = new GraphicsPath()) {
                        star.AddBezier(8, 0, 9, 5, 11, 7, 16, 8);
                        star.AddBezier(16, 8, 11, 9, 9, 11, 8, 16);
                        star.AddBezier(8, 16, 7, 11, 5, 9, 0, 8);
                        star.AddBezier(0, 8, 5, 7, 7, 5, 8, 0);
                        g.FillPath(brush, star);
                    }
                    break;
                case "folder":
                    g.DrawPolygon(pen, new[] { new Point(1,3),new Point(6,3),new Point(8,5),new Point(15,5),new Point(15,13),new Point(1,13) });
                    break;
                case "export":
                    g.DrawLine(pen, 8, 1, 8, 10);
                    g.DrawLines(pen, new[] { new Point(5,7),new Point(8,10),new Point(11,7) });
                    g.DrawLines(pen, new[] { new Point(2,11),new Point(2,14),new Point(14,14),new Point(14,11) });
                    break;
                case "scan":
                    g.DrawArc(pen, 2, 2, 12, 12, 190, 146);
                    g.DrawArc(pen, 2, 2, 12, 12, 10, 146);
                    g.DrawLines(pen, new[] { new Point(10, 6), new Point(14, 6), new Point(14, 2) });
                    g.DrawLines(pen, new[] { new Point(6, 10), new Point(2, 10), new Point(2, 14) });
                    break;
                case "pause": pen.Width = 2.2f; g.DrawLine(pen, 5, 3, 5, 13); g.DrawLine(pen, 11, 3, 11, 13); break;
                case "play": g.FillPolygon(brush, new[] { new Point(4, 2), new Point(14, 8), new Point(4, 14) }); break;
                case "more": for (int i = 1; i < 15; i += 6) g.FillEllipse(brush, i, 7, 2.6f, 2.6f); break;
                case "down": g.DrawLines(pen, new[] { new Point(3, 6), new Point(8, 11), new Point(13, 6) }); break;
                case "tick": g.DrawLines(pen, new[] { new Point(2, 8), new Point(6, 12), new Point(14, 4) }); break;
                case "next": g.DrawLines(pen, new[] { new Point(6, 3), new Point(11, 8), new Point(6, 13) }); break;
                case "moon":
                    using(var crescent = new GraphicsPath()) {
                        crescent.AddBezier(7,1.5f,-1,3,0,14,8,14);
                        crescent.AddBezier(8,14,11,14,13,12,14,9);
                        crescent.AddBezier(14,9,9,10,5,6,7,1.5f);
                        crescent.CloseFigure();
                        g.DrawPath(pen,crescent);
                    }
                    break;
                case "sun":
                    g.DrawEllipse(pen, 4.7f, 4.7f, 6.6f, 6.6f);
                    g.TranslateTransform(8,8);
                    for(int i=0;i<8;i++){g.DrawLine(pen,0,6,0,7.2f);g.RotateTransform(45);}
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
        bool compact = w < 305;
        int pad = compact ? 12 : 16, x = compact ? pad : 60;
        Color bg = hot && Enabled ? Theme.Sand : Theme.Paper;
        Theme.Box(g, new Rectangle(0,0,w,h), 12, bg, Focused && ShowFocusCues ? Theme.Clay : Theme.Line);
        if (!compact) {
            bool gemini = service.StartsWith("Gemini", StringComparison.Ordinal);
            using (var bubble = new SolidBrush(gemini ? Theme.Warm : Theme.GreenSoft))
                g.FillEllipse(bubble, pad, h/2 - 16, 32, 32);
            Theme.Glyph(g, gemini ? "spark" : "nodes", pad+8, h/2-8, gemini ? Theme.Clay : Theme.Green);
        }
        Ui.Caption(g, caption, Theme.Small, new Rectangle(x,h/2-22,w-x-28,20), Theme.Quiet);
        Ui.Caption(g, Text, compact ? Theme.Medium : Font, new Rectangle(x,h/2-1,w-x-(Enabled ? 30 : 12),24), Theme.Ink);
        if (Enabled) Theme.Glyph(g, "next", w - 26, h/2 - 8, hot ? Theme.Ink : Theme.Quiet);
    }
}

internal class PaperButton : Button {
    readonly string style;
    internal bool InSidebar;
    internal string CountLabel;
    void PaintNavigation(Graphics g, int w, int h) {
        bool iconOnly = w < 60;
        Color bg = InSidebar ? Theme.Sidebar : Theme.Paper;
        Color fill = active || pressed ? Theme.Selected : hot ? (InSidebar ? Theme.Line : Theme.Sand) : bg;
        Color fg = active || hot ? Theme.Ink : Theme.Quiet;
        g.Clear(bg);
        Theme.Box(g, new Rectangle(0,0,w,h), 9, fill, Focused && ShowFocusCues ? Theme.Clay : fill);
        Theme.Glyph(g, glyph, iconOnly ? (w-16)/2 : 11, (h-16)/2, active ? Theme.Clay : fg);
        if (iconOnly) return;
        Ui.Caption(g, Text, active ? Theme.Medium : Font, new Rectangle(36, 0, w-40, h), fg);
        if (!String.IsNullOrEmpty(CountLabel))
            Ui.Caption(g, CountLabel, Theme.NumberSmall, new Rectangle(w-41,0,31,h), Theme.Quiet, StringAlignment.Far);
    }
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
        if (style == "nav") { PaintNavigation(g,width,height); return; }
        bool primary = style == "primary", tab = style == "tab", wire = style == "outline", chip = style == "chip",
            toggle = style == "toggle" || AccessibleRole == AccessibleRole.CheckButton;
        Color fg = !Enabled ? Theme.Quiet : primary ? Theme.Paper : chip || (tab && active) ? Theme.Clay : tab && !active ? Theme.Quiet : Theme.Ink;
        Color bg = Parent != null ? Parent.BackColor : Theme.Paper;
        if (wire) bg = active ? Theme.Warm : Theme.Surface;
        if (tab && active) bg = Theme.Selected;
        if (chip) bg = Theme.Warm;
        if (hot && Enabled) bg = pressed ? Theme.Line : Theme.Sand;
        if (primary) bg = !Enabled ? Theme.Sand : hot ? Theme.Clay : Theme.Primary;
        g.Clear(Parent != null ? Parent.BackColor : Theme.Paper);
        var bounds = new Rectangle(0, 0, width, height);
        if (tab) bounds.Inflate(0, -2);
        Color edge = wire || chip ? (active ? Theme.Clay : Theme.Line) : bg;
        if (Focused && ShowFocusCues) edge = primary ? Theme.Ink : Theme.Clay;
        Theme.Box(g, bounds, primary ? height/2 : 9, bg, edge);
        var font = tab && active ? Theme.Medium : Font;
        int w = Ui.Dip(TextRenderer.MeasureText(Text, font, Size.Empty, TextFormatFlags.NoPadding).Width);
        bool trailing = glyph == "down";
        int iw = String.IsNullOrEmpty(glyph) ? 0 : Text.Length == 0 ? 16 : 22;
        int x = style == "row" ? 12 : trailing ? 10 : Math.Max(4, (width - w - iw) / 2);
        if (iw > 0) Theme.Glyph(g, glyph, trailing ? width - 22 : x, (height - 16) / 2, trailing ? Theme.Quiet : fg);
        var rect = trailing
            ? new Rectangle(10, 0, Math.Max(10, width - 34), height)
            : iw == 0 && !toggle
                ? new Rectangle(4, 0, width - 8, height)
                : new Rectangle(x + iw, 0, width - x - iw - 2, height);
        if (style == "row") Theme.Glyph(g, "next", width - 26, height/2 - 8, Theme.Quiet);
        if (toggle) {
            rect = new Rectangle(12, 0, width - 72, height);
            Theme.Box(g, new Rectangle(width - 50, height / 2 - 11, 39, 22), 10, active ? Theme.Green : Theme.Quiet, active ? Theme.Green : Theme.Quiet);
            g.FillEllipse(Brushes.White, width - (active ? 30 : 47), height / 2 - 8, 16, 16);
        }
        var align = (iw == 0 && !toggle && !trailing) ? StringAlignment.Center : StringAlignment.Near;
        if (Text.Length > 0) Ui.Caption(g, Text, font, rect, fg, align);
    }
}

// Shared keyboard-accessible picker.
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
