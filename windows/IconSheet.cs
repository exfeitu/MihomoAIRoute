using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

internal sealed class IconSheet : Sheet {
    const int Columns = 4;
    static readonly Color[] Backgrounds = {
        Color.FromArgb(0, 120, 166), Color.FromArgb(229, 237, 248), Color.FromArgb(35, 37, 43)
    };
    readonly string home;
    readonly Action<IconPalette> apply;
    readonly Label hint;
    readonly Panel preview = new Panel();
    readonly IconChoice[] choices = new IconChoice[IconPalette.All.Length];
    IconChoice current;

    internal IconSheet(string dataPath, Action<IconPalette> onApply)
        : base("图标配色", 190 + 104 * ((IconPalette.All.Length + Columns - 1) / Columns), "完成", false) {
        home = dataPath;
        apply = onApply;
        hint = Theme.Label(this, "选择后立即保存，同步更换托盘和窗口图标。", Theme.Small, Theme.Quiet);
        hint.Place(26, 58, 428, 24);
        var selected = IconPalette.Load(home);
        for (int i = 0; i < IconPalette.All.Length; i++) {
            var choice = new IconChoice(IconPalette.All[i]);
            choices[i] = choice;
            Controls.Add(choice);
            choice.Place(26 + (i % Columns) * 110, 98 + (i / Columns) * 104, 98, 94);
            choice.Click += (s, e) => SelectColor(choice);
            if (choice.Color == selected) {
                current = choice;
                choice.Checked = true;
            }
        }
        ActiveControl = current;

        // 与真实 NotifyIcon 使用相同帧和像素尺寸，方便在几种任务栏背景上比对。
        int y = Ui.Dip(ClientSize.Height) - 64;
        Theme.Label(this, "托盘预览", Theme.Small, Theme.Quiet).Place(26, y, 65, 38);
        Controls.Add(preview);
        preview.Place(96, y, 174, 38);
        preview.Paint += DrawPreview;
    }

    protected override bool ProcessCmdKey(ref Message message, Keys key) {
        var focused = ActiveControl as IconChoice;
        if (focused != null) {
            int step = 0;
            if (key == Keys.Left) step = -1;
            if (key == Keys.Right) step = 1;
            if (key == Keys.Up) step = -Columns;
            if (key == Keys.Down) step = Columns;
            if (step != 0) {
                int index = Array.IndexOf(choices, focused) + step;
                if (index >= 0 && index < choices.Length) {
                    choices[index].Focus();
                    choices[index].PerformClick();
                }
                return true;
            }
        }
        return base.ProcessCmdKey(ref message, key);
    }

    void SelectColor(IconChoice next) {
        if (next == current) return;
        try {
            next.Color.Save(home);
        } catch (Exception ex) {
            if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
            hint.Text = "未能保存配色，请检查 data 目录的写入权限后重试。";
            hint.ForeColor = Theme.Red;
            return;
        }
        apply(next.Color);
        current.Checked = false;
        current = next;
        current.Checked = true;
        hint.Text = "已使用" + current.Text + "，托盘和窗口图标已同步。";
        hint.ForeColor = Theme.Quiet;
        preview.Invalidate();
    }

    void DrawPreview(object sender, PaintEventArgs e) {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var size = SystemInformation.SmallIconSize;
        using (var icon = current.Color.CreateIcon(size)) {
            for (int i = 0; i < Backgrounds.Length; i++) {
                var area = new Rectangle(Ui.Px(60 * i), Ui.Px(2), Ui.Px(54), Ui.Px(34));
                Theme.Box(g, area, Ui.Px(7), Backgrounds[i], Theme.Dark && i == 2 ? Theme.SectionRule : Backgrounds[i]);
                g.DrawIcon(icon, area.Left + (area.Width - size.Width) / 2, area.Top + (area.Height - size.Height) / 2);
            }
        }
    }

    // 保留单选按钮的键盘和无障碍语义，等待保存成功再更新选中状态。
    internal sealed class IconChoice : RadioButton {
        internal readonly IconPalette Color;
        readonly Icon cat;
        bool hot;

        internal IconChoice(IconPalette color) {
            Color = color;
            Text = color.label;
            AccessibleName = Text;
            AutoCheck = false;
            Cursor = Cursors.Hand;
            Font = Theme.Body;
            cat = color.CreateIcon(Ui.Size(48, 48));
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
        protected override void Dispose(bool disposing) {
            if (disposing) cat.Dispose();
            base.Dispose(disposing);
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g = e.Graphics;
            g.Clear(Theme.Paper);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            bool focus = Focused && ShowFocusCues;
            var fill = Checked ? Theme.Warm : hot ? Theme.Sand : Theme.Paper;
            Theme.Box(g, ClientRectangle, Ui.Px(11), fill, focus ? Theme.Ink : Checked ? Theme.Clay : fill);
            g.DrawIcon(cat, new Rectangle((Width - Ui.Px(48)) / 2, Ui.Px(10), Ui.Px(48), Ui.Px(48)));
            Ui.Text(g, Text, Checked ? Theme.Medium : Font, new Rectangle(0, Ui.Px(60), Width, Ui.Px(27)),
                Theme.Ink, StringAlignment.Center);
            if (Checked) {
                Ui.Canvas(g);
                Theme.Glyph(g, "tick", Ui.Dip(Width) - 21, 6, Theme.Clay);
            }
        }
    }
}
