using System;
using System.Drawing;
using System.Drawing.Text;
using System.Windows.Forms;

// Layout and vector artwork use 96-DPI units. HWND bounds and grid cells use device pixels.
internal static class Ui {
    internal static readonly float Scale = SystemScale();
    static float SystemScale() {
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f;
    }
    internal static int Px(int n) { return (int)Math.Round(n * Scale); }
    internal static int Dip(int n) { return (int)Math.Round(n / Scale); }
    internal static Size Size(int w, int h) { return new Size(Px(w), Px(h)); }
    internal static void Place(this Control control, int x, int y, int width, int height) {
        control.SetBounds(Px(x), Px(y), Px(x + width) - Px(x), Px(y + height) - Px(y));
    }
    internal static void Canvas(Graphics g) {
        g.ScaleTransform(Scale, Scale);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
    }

    // Use grayscale antialiasing for text, including on off-screen bitmaps.
    internal static void Text(Graphics g, string text, Font font, Rectangle bounds, Color color,
        StringAlignment align = StringAlignment.Near, bool wrap = false) {
        if (String.IsNullOrEmpty(text) || bounds.Width < 1 || bounds.Height < 1) return;
        Bitmap flag;
        text = FlagIcon.Prepare(text, out flag);
        if (flag != null) {
            FlagIcon.Draw(g, flag, font, ref bounds, wrap);
            if (text.Length == 0 || bounds.Width < 1) return;
        }
        using (var ink = new SolidBrush(color))
        using (var fmt = new StringFormat(StringFormat.GenericTypographic)) {
            fmt.Alignment = align;
            fmt.LineAlignment = wrap ? StringAlignment.Near : StringAlignment.Center;
            fmt.Trimming = StringTrimming.EllipsisCharacter;
            fmt.FormatFlags = wrap ? 0 : StringFormatFlags.NoWrap;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.DrawString(text, font, ink, bounds, fmt);
        }
    }
    internal static void Caption(Graphics g, string text, Font font, Rectangle rect, Color color,
        StringAlignment align = StringAlignment.Near) {
        var saved = g.Save();
        g.ResetTransform();
        Text(g, text, font, new Rectangle(Px(rect.X), Px(rect.Y), Px(rect.Width), Px(rect.Height)), color, align);
        g.Restore(saved);
    }
}

internal sealed class PaperLabel : Label {
    protected override void OnPaint(PaintEventArgs e) {
        var align = TextAlign == ContentAlignment.MiddleRight ? StringAlignment.Far :
            TextAlign == ContentAlignment.MiddleCenter ? StringAlignment.Center : StringAlignment.Near;
        Ui.Text(e.Graphics, Text, Font, ClientRectangle, ForeColor, align, TextAlign == ContentAlignment.TopLeft);
    }
}
