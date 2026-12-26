using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// 托盘用独立的渲染器，保留 WinForms 的键盘导航、菜单关闭和子菜单定位。
internal sealed class TrayMenu : ContextMenuStrip {
    readonly int rowWidth;
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hwnd);

    internal TrayMenu(int width = 284) {
        rowWidth = Ui.Px(width);
        ShowImageMargin = ShowCheckMargin = false;
        Font = Theme.Body;
        Renderer = new TrayRenderer();
        DropShadowEnabled = true;
    }

    // WinForms 默认按最长标题计算宽度，忽略右侧实时数值和自绘标记。
    public override Size GetPreferredSize(Size proposedSize) {
        var size = base.GetPreferredSize(proposedSize);
        if (rowWidth > 0) size.Width = rowWidth;
        return size;
    }

    protected override void OnOpening(System.ComponentModel.CancelEventArgs e) {
        // 默认菜单会根据勾选列自行重置 Padding，用首尾行的间距保留圆角内边距。
        if (Items.Count > 1) {
            Items[0].Margin = new Padding(0, Ui.Px(6), 0, 0);
            Items[Items.Count-1].Margin = new Padding(0, 0, 0, Ui.Px(6));
        }
        base.OnOpening(e);
    }

    internal void OpenAt(Point anchor) {
        // 左键手动弹出时也要接收失焦通知，否则点击桌面可能无法收起菜单。
        Show(anchor, ToolStripDropDownDirection.AboveLeft);
        if (Visible) SetForegroundWindow(Handle);
    }

    internal ToolStripMenuItem AddRow(string title, Action action = null) {
        var row = new ToolStripMenuItem(title) {
            AutoSize = false, Size = new Size(rowWidth, Ui.Px(32)),
            Padding = Padding.Empty, Margin = Padding.Empty
        };
        if (action != null) row.Click += (s, e) => action();
        Items.Add(row);
        return row;
    }

    internal void Divide() {
        Items.Add(new ToolStripSeparator {
            AutoSize = false, Size = new Size(rowWidth, Ui.Px(17)), Margin = Padding.Empty
        });
    }

    internal InfoRow Info(string title) {
        var row = new InfoRow { Text = title, Enabled = false, AutoSize = false, Font = Theme.Small,
            Size = new Size(rowWidth, Ui.Px(27)), Margin = Padding.Empty };
        row.UpdateValue("—");
        Items.Add(row);
        return row;
    }

    internal sealed class InfoRow : ToolStripMenuItem {
        internal string Value, Suffix;

        internal void UpdateValue(string value, string suffix = "") {
            if (Value == value && Suffix == suffix) return;
            Value = value;
            Suffix = suffix;
            AccessibleName = ToolTipText = Text + " " + value + suffix;
            Invalidate();
        }

        internal void DrawValue(Graphics g, Rectangle area) {
            // 先为剩余额度留出空间，长订阅名只能在自己的列内省略。
            if (!string.IsNullOrEmpty(Suffix)) {
                int width = (int)Math.Ceiling(g.MeasureString(Suffix, Font, int.MaxValue, StringFormat.GenericTypographic).Width);
                Ui.Text(g, Suffix, Font, area, Theme.Ink, StringAlignment.Far);
                area.Width -= width;
            }
            Ui.Text(g, Value, Font, area, Theme.Ink, StringAlignment.Far);
        }
    }

    static GraphicsPath Outline(int width, int height) {
        int d = Math.Min(Ui.Px(22), Math.Min(width, height));
        var path = new GraphicsPath();
        path.AddArc(0, 0, d, d, 180, 90);
        path.AddArc(width-d, 0, d, d, 270, 90);
        path.AddArc(width-d, height-d, d, d, 0, 90);
        path.AddArc(0, height-d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void OnSizeChanged(EventArgs e) {
        base.OnSizeChanged(e);
        if (Width > 0 && Height > 0)
            using (var path = Outline(Width, Height)) Region = new Region(path);
    }

    sealed class TrayRenderer : ToolStripRenderer {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) {
            e.Graphics.Clear(Theme.Surface);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Theme.Line))
            using (var path = Outline(e.ToolStrip.Width-1, e.ToolStrip.Height-1))
                e.Graphics.DrawPath(pen, path);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) {
            using (var pen = new Pen(Theme.Line))
                e.Graphics.DrawLine(pen, 0, e.Item.Height/2, e.Item.Width, e.Item.Height/2);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) {
            var row = (ToolStripMenuItem)e.Item;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color hover = Theme.Dark ? Theme.Line : Theme.Sand;
            if (row.Enabled && (row.Selected || row.Pressed))
                Theme.Box(g, new Rectangle(Ui.Px(5), 0, row.Width-Ui.Px(10), row.Height),
                    Ui.Px(6), hover, hover);
            var state = g.Save();
            g.TranslateTransform(Ui.Px(20), row.Height / 2f);
            g.ScaleTransform(Ui.Scale, Ui.Scale);
            if (row.Tag is IconPalette) {
                Color color = row.Checked ? Theme.Clay : Theme.Quiet;
                using (var pen = new Pen(color, 1.6f)) g.DrawEllipse(pen, -7, -7, 14, 14);
                if (row.Checked) using (var brush = new SolidBrush(color)) g.FillEllipse(brush, -4, -4, 8, 8);
            } else if (row.Checked) {
                using (var pen = new Pen(Theme.Quiet, 2.1f))
                    g.DrawLines(pen, new [] { new Point(-6,0), new Point(-2,4), new Point(6,-4) });
            }
            g.Restore(state);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
            var row = (ToolStripMenuItem)e.Item;
            var info = row as InfoRow;
            int x = Ui.Px(41), end = row.Width - Ui.Px(row.HasDropDownItems ? 40 : 20);
            var rect = new Rectangle(x, 0, end-x, row.Height);
            var color = row.Enabled ? Theme.Ink : Theme.Quiet;
            if (info != null) {
                int label = Ui.Px(62);
                info.DrawValue(e.Graphics, new Rectangle(x+label, 0, end-x-label, row.Height));
                rect.Width = label;
            }
            Ui.Text(e.Graphics, row.Text, row.Font, rect, color);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) {
            var g = e.Graphics;
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(e.Item.Width-Ui.Px(26), e.Item.Height/2f);
            g.ScaleTransform(Ui.Scale, Ui.Scale);
            using (var pen = new Pen(Theme.Quiet, 1.8f))
                g.DrawLines(pen, new [] { new Point(-2,-4), new Point(2,0), new Point(-2,4) });
            g.Restore(state);
        }
    }
}
