using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal static class Theme {
    internal static bool Dark { get; private set; }
    internal static Color Paper = Hex("FAF9F5"), Surface = Hex("FFFEFA"), Sand = Hex("F0EEE7"),
        Line = Hex("DDDBD1"), Ink = Hex("2D2B27"), Quiet = Hex("6A665E"), Clay = Hex("AB482A"),
        Warm = Hex("F5E6DA"), Green = Hex("35694F"), Red = Hex("9D382C"), Blue = Hex("4967C6"),
        Amber = Hex("C57B20"), CardDark = Hex("1D3A4C"), CardDarkSub = Hex("BFD6E2");

    internal static void SetDark(bool dark) {
        Dark = dark;
        if (dark) {
            Paper = Hex("181715");
            Surface = Hex("22201D");
            Sand = Hex("2C2925");
            Line = Hex("3C3832");
            Ink = Hex("EDE9E0");
            Quiet = Hex("9F998E");
            Clay = Hex("D46B48");
            Warm = Hex("3B2A23");
            Green = Hex("52B788");
            Red = Hex("E06B5E");
            Blue = Hex("7898F0");
            Amber = Hex("E3A03B");
            CardDark = Hex("2A2520");
            CardDarkSub = Hex("BFB7AA");
        } else {
            Paper = Hex("FAF9F5");
            Surface = Hex("FFFEFA");
            Sand = Hex("F0EEE7");
            Line = Hex("DDDBD1");
            Ink = Hex("2D2B27");
            Quiet = Hex("6A665E");
            Clay = Hex("AB482A");
            Warm = Hex("F5E6DA");
            Green = Hex("35694F");
            Red = Hex("9D382C");
            Blue = Hex("4967C6");
            Amber = Hex("C57B20");
            CardDark = Hex("1D3A4C");
            CardDarkSub = Hex("BFD6E2");
        }
    }

    static Color Hex(string s) { return ColorTranslator.FromHtml("#" + s); }
    internal static readonly Font Body = Face(10), Small = Face(9), Tiny = Face(8.5f), Medium = Face(10, true),
        Em = Face(12, true), Heading = Face(15, true), Metric = Face(16, true),
        Brand = new Font("Georgia", 15, FontStyle.Bold),
        Number = new Font("Consolas", 10.5f), NumberSmall = new Font("Consolas", 9.5f);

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
            g.DrawPath(pen, p);
        }
    }

    internal static void Glyph(Graphics g, string kind, int x, int y, Color color) {
        var saved = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(x, y);
        using (var pen = new Pen(color, 1.6f))
        using (var brush = new SolidBrush(color)) {
            pen.StartCap = pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            switch (kind) {
                case "route":
                    pen.Width = 2.4f;
                    g.DrawLines(pen, new[] { new Point(2, 13), new Point(9, 13), new Point(16, 5), new Point(23, 5) });
                    g.DrawLines(pen, new[] { new Point(9, 13), new Point(16, 21), new Point(23, 21) });
                    foreach (var p in new[] { new Point(3, 13), new Point(23, 5), new Point(23, 21) })
                        g.FillEllipse(brush, p.X - 3, p.Y - 3, 6, 6);
                    break;
                case "scan":
                    g.DrawArc(pen, 2, 2, 12, 12, -52, 293);
                    g.DrawLines(pen, new[] { new Point(10, 4), new Point(13, 3), new Point(13, 0) });
                    break;
                case "pause": pen.Width = 2.3f; g.DrawLine(pen, 5, 3, 5, 13); g.DrawLine(pen, 11, 3, 11, 13); break;
                case "play": g.FillPolygon(brush, new[] { new Point(4, 2), new Point(14, 8), new Point(4, 14) }); break;
                case "more": for (int i = 1; i < 15; i += 6) g.FillEllipse(brush, i, 7, 2.8f, 2.8f); break;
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
            Padding = new Padding(4), BackColor = Surface, ForeColor = Ink
        };
    }

    internal static ToolStripMenuItem Item(ContextMenuStrip menu, string text, Action run, int width = 220) {
        var entry = new ToolStripMenuItem(text, null, (s, e) => { if (run != null) run(); }) {
            AutoSize = false, Width = width, Height = 34, Padding = new Padding(6, 0, 6, 0)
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
                Box(e.Graphics, new Rectangle(Point.Empty, e.Item.Size), 6, Sand, Sand);
            }
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
            e.TextColor = e.Item.Enabled ? Ink : Quiet;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) {
            using (var p = new Pen(Line)) e.Graphics.DrawLine(p, 8, 3, e.Item.Width - 8, 3);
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
        Color fg = !Enabled ? Theme.Quiet : primary ? Color.White : chip ? Theme.Green : tab && !active ? Theme.Quiet : Theme.Ink;
        Color bg = Parent != null ? Parent.BackColor : Theme.Paper;
        if (wire) bg = active ? Theme.Warm : Theme.Surface;
        if (chip) bg = Theme.Warm;
        if (hot && Enabled) bg = pressed ? Theme.Line : Theme.Sand;
        if (primary) bg = !Enabled ? Theme.Sand : hot ? Color.FromArgb(145, 58, 32) : Theme.Clay;
        g.Clear(Parent != null ? Parent.BackColor : Theme.Paper);
        var bounds = ClientRectangle;
        if (tab) bounds.Inflate(0, -4);
        Theme.Box(g, bounds, 8, bg, (wire || chip) ? (active ? Theme.Clay : Theme.Line) : bg);
        if (tab && active) using (var p = new Pen(Theme.Clay, 2)) g.DrawLine(p, 7, Height - 2, Width - 7, Height - 2);
        var font = tab && active ? Theme.Medium : Font;
        int w = TextRenderer.MeasureText(Text, font, Size.Empty, TextFormatFlags.NoPadding).Width;
        bool trailing = glyph == "down";
        int iw = String.IsNullOrEmpty(glyph) ? 0 : Text.Length == 0 ? 16 : 23;
        int x = Math.Max(4, (Width - w - iw) / 2);
        if (iw > 0) Theme.Glyph(g, glyph, trailing ? Width - 26 : x, (Height - 16) / 2, fg);
        var rect = new Rectangle(x + (trailing ? 0 : iw), 0, Width - x - iw - 2, Height);
        if (toggle) {
            rect = new Rectangle(12, 0, Width - 72, Height);
            Theme.Box(g, new Rectangle(Width - 50, Height / 2 - 11, 39, 22), 10, active ? Theme.Clay : Theme.Quiet, active ? Theme.Clay : Theme.Quiet);
            g.FillEllipse(Brushes.White, Width - (active ? 30 : 47), Height / 2 - 8, 16, 16);
        }
        if (Text.Length > 0) TextRenderer.DrawText(g, Text, font, rect, fg, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -4, -4), fg, bg);
    }
}
