using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text.RegularExpressions;

internal static class FlagIcon {
    // Each Unicode regional indicator is a surrogate pair. Only change the displayed text.
    static readonly Regex Pair = new Regex(@"\uD83C([\uDDE6-\uDDFF])\uD83C([\uDDE6-\uDDFF])\uFE0F?");
    static readonly Dictionary<string, Bitmap> Images = new Dictionary<string, Bitmap>();

    static string Code(Match match) {
        return String.Concat((char)('A' + match.Groups[1].Value[0] - '\uDDE6'),
                             (char)('A' + match.Groups[2].Value[0] - '\uDDE6'));
    }

    static Bitmap Load(string code) {
        Bitmap image;
        if (Images.TryGetValue(code, out image)) return image;
        using (var stream = typeof(FlagIcon).Assembly.GetManifestResourceStream("flags." + code + ".png")) {
            if (stream != null) {
                using (var source = new Bitmap(stream)) image = new Bitmap(source);
            }
        }
        Images[code] = image;
        return image;
    }

    internal static string Prepare(string text, out Bitmap image) {
        image = null;
        if (text.IndexOf('\uD83C') < 0) return text;
        var first = Pair.Match(text);
        if (!first.Success) return text;
        if (first.Index == 0) {
            string code = Code(first);
            image = Load(code);
            text = text.Substring(first.Length).TrimStart();
            if (image == null) text = code + (text.Length > 0 ? " " + text : "");
        }
        return Pair.Replace(text, Code);
    }

    internal static void Draw(Graphics g, Bitmap image, Font font, ref Rectangle bounds, bool wrap) {
        int width = Math.Min(bounds.Width, (int)Math.Round(font.Size * 1.32f));
        int height = Math.Min(bounds.Height, (int)Math.Round(width * 0.75f));
        if (width < 1 || height < 1) return;
        int line = wrap ? Math.Min(bounds.Height, font.Height) : bounds.Height;
        var box = new Rectangle(bounds.Left, bounds.Top + (line - height) / 2, width, height);
        var saved = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(image, box);
        using (var border = new Pen(Color.FromArgb(48, Theme.Quiet)))
            g.DrawRectangle(border, box.X, box.Y, width - 1, height - 1);
        g.Restore(saved);
        int offset = width + Ui.Px(7);
        bounds.X += offset;
        bounds.Width -= offset;
    }
}
