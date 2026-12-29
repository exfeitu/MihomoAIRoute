using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// 图表只管理可见时间范围、刻度和绘图。平移手势见 TrafficPan.cs。
// RangeChanged 通知 TrafficPanel 请求报表，SetBins 接收后台按当前跨度分好的时间段。
internal sealed partial class TrafficChart : Control {
    MeterTrendBin[] bins = new MeterTrendBin[0];
    int step, hoverIndex = -1, wheelDelta;
    readonly ToolTip tip = new ToolTip { UseFading = false, UseAnimation = false };
    internal Action<string> TitleChanged;
    internal Action RangeChanged, ResetRequested;
    internal long FromSec, ToSec;
    internal int RetentionDays = 90;
    static readonly int[] Stops = { 15, 30, 60, 120, 240, 480, 720, 1440, 2880, 4320, 10080,
        20160, 43200, 86400, 129600, 259200, 525600, 1051200, 1576800, 2628000, 5256000 };

    internal TrafficChart() {
        DoubleBuffered = true;
        ResizeRedraw = true;
        Cursor = Cursors.Hand;
        wheelEnd.Tick += (s, e) => EndPan();
        SetStyle(ControlStyles.StandardDoubleClick, true);
        AccessibleName = "流量趋势，滚轮缩放时间范围，横滑或按住左键拖动，双击回到今天";
    }

    internal void ClearBins() {
        EndPan();
        ClearHover();
        pendingShift = 0;
        bins = new MeterTrendBin[0];
    }

    internal void SetBins(MeterTrendBin[] data, int interval = 3600) {
        bool hovering = hoverIndex >= 0 && Visible && IsHandleCreated && !dragging && !wheelEnd.Enabled;
        ClearHover();
        pendingShift = 0;
        bins = data ?? new MeterTrendBin[0];
        step = Math.Max(1, interval);
        if (TitleChanged != null) {
            string unit = step == 86400 ? "每日" : step > 86400 ? "每 " + step / 86400 + " 天" :
                step == 3600 ? "每小时" : step > 3600 ? "每 " + step / 3600 + " 小时" : "每 " + step / 60 + " 分钟";
            TitleChanged("代理流量趋势 · " + unit);
        }
        Invalidate();
        if (hovering) UpdateHover(PointToClient(Cursor.Position));
    }

    internal static DateTime Local(long ts) {
        return DateTimeOffset.FromUnixTimeSeconds(ts).LocalDateTime;
    }

    static long Seconds(DateTime time) {
        return new DateTimeOffset(time).ToUnixTimeSeconds();
    }

    internal int SpanMinutes {
        get {
            DateTime first = Local(FromSec), last = Local(ToSec);
            if (first.TimeOfDay == TimeSpan.Zero && last.TimeOfDay == TimeSpan.Zero)
                return (last - first).Days * 1440;
            return (int)((ToSec - FromSec) / 60);
        }
    }

    void MoveWindow(double left, int minutes, bool pan = false) {
        DateTime limit = DateTime.Today.AddDays(1);
        DateTime earliest = limit.AddDays(-RetentionDays);
        if (!pan) minutes = Math.Min(minutes, RetentionDays * 1440);
        // 缩到完整保留期时也允许左右拖动，至少保留半屏历史范围。
        if (pan && minutes >= 1440) {
            earliest = earliest.AddMinutes(-minutes / 2);
            limit = limit.AddMinutes(minutes / 2);
        }
        long from, to;
        if (minutes > 4 * 1440 || (!pan && minutes >= 1440)) {
            DateTime date = Local((long)left).AddHours(12).Date;
            int days = minutes / 1440;
            if (date.AddDays(days) > limit) date = limit.Date.AddDays(-days);
            if (date < earliest) date = earliest.AddHours(12).Date;
            from = Seconds(date);
            to = Seconds(date.AddDays(days));
        } else {
            long length = minutes * 60L;
            from = Math.Max(Seconds(earliest), Math.Min(Seconds(limit) - length, (long)Math.Round(left / 300) * 300));
            to = from + length;
        }
        if (from == FromSec && to == ToSec) return;
        pendingShift = pan ? pendingShift + FromSec - from : 0;
        FromSec = from;
        ToSec = to;
        ClearHover();
        if (RangeChanged != null) RangeChanged();
    }

    Rectangle Plot {
        get {
            int pad = Ui.Px(4);
            if (bins.Length > 1)
                pad = Math.Max(pad, (Ui.Px(40) * bins.Length - Width) / (2 * (bins.Length - 1)));
            return new Rectangle(pad, Ui.Px(6), Width - 2 * pad, Height - Ui.Px(28));
        }
    }

    // 绘制、悬停和命中测试共用边界，避免逐列取整把最后一根柱子画偏。
    int Edge(Rectangle plot, int i) {
        return plot.Left + Offset(plot) + (int)Math.Ceiling((double)i * plot.Width / bins.Length);
    }

    protected override void OnMouseWheel(MouseEventArgs e) {
        var plot = Plot;
        if (ToSec <= FromSec || plot.Width <= 0 || !ClientRectangle.Contains(e.Location) || (ModifierKeys & Keys.Control) != 0) {
            base.OnMouseWheel(e);
            return;
        }
        var handled = e as HandledMouseEventArgs;
        if (handled != null) handled.Handled = true;
        wheelDelta += e.Delta;
        int ticks = wheelDelta / SystemInformation.MouseWheelScrollDelta;
        wheelDelta %= SystemInformation.MouseWheelScrollDelta;
        if (ticks == 0) return;
        if (Capture) Capture = false;
        int minutes = SpanMinutes;
        if ((ModifierKeys & Keys.Shift) != 0) {
            double amount = Math.Max(Math.Min(step, minutes * 60 / 3), minutes * 6.0);
            Pan(-ticks * amount);
            EndPan();
            return;
        }
        EndPan();
        int next = minutes;
        for (int i = 0; i < Math.Abs(ticks); i++) {
            int choice = ticks > 0 ? Array.FindLast(Stops, n => n < next) : Array.Find(Stops, n => n > next);
            if (choice == 0) break;
            next = Math.Min(choice, RetentionDays * 1440);
        }
        if (minutes == next) return;
        double anchor = Math.Max(0, Math.Min(1, (e.X - plot.Left) / (double)plot.Width));
        MoveWindow(FromSec + anchor * (ToSec - FromSec - next * 60L), next);
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || touchId != 0) return;
        ClearHover();
        if (e.Clicks == 2) {
            Capture = false;
            if (ResetRequested != null) ResetRequested();
            return;
        }
        BeginPan(e.X);
        Capture = true;
    }

    protected override void OnMouseUp(MouseEventArgs e) {
        if (dragging && touchId == 0 && e.Button == MouseButtons.Left) {
            DragTo(e.X);
            EndPan();
            Capture = false;
        }
        base.OnMouseUp(e);
    }

    void ClearHover() {
        if (hoverIndex < 0) return;
        hoverIndex = -1;
        tip.Hide(this);
        Invalidate();
    }

    void UpdateHover(Point point) {
        var plot = Plot;
        if (bins.Length == 0 || !plot.Contains(point)) { ClearHover(); return; }
        int index = 0;
        while (index + 1 < bins.Length && point.X >= Edge(plot, index + 1)) index++;
        if (index == hoverIndex) return;
        ClearHover();
        hoverIndex = index;
        Invalidate();
        var b = bins[index];
        int center = (Edge(plot, index) + Edge(plot, index + 1)) / 2;
        string label = Local(b.ts).ToString(step < 86400 ? "MM-dd HH:mm" : "yyyy-MM-dd");
        if (step > 86400) {
            long until = index + 1 < bins.Length ? bins[index + 1].ts : ToSec;
            if (until > b.ts) label += " 至 " + Local(until - 1).ToString("MM-dd");
        }
        string outside = ToSec > FromSec && b.d == 0 && b.u == 0 ? OutsideLabel(b.ts) : null;
        tip.Show(label + "   " + (outside ?? ("↓ " + Theme.FormatBytes(b.d) + "   ↑ " + Theme.FormatBytes(b.u))),
            this, center + Ui.Px(8), Math.Max(0, point.Y - Ui.Px(24)), 4000);
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        if (dragging && touchId == 0 && Capture) DragTo(e.X);
        else if (!dragging && !wheelEnd.Enabled && pendingShift == 0) UpdateHover(e.Location);
    }

    protected override void OnMouseCaptureChanged(EventArgs e) {
        base.OnMouseCaptureChanged(e);
        if (!Capture && dragging && touchId == 0) EndPan();
    }

    protected override void OnMouseLeave(EventArgs e) {
        base.OnMouseLeave(e);
        ClearHover();
    }

    protected override void OnSizeChanged(EventArgs e) {
        base.OnSizeChanged(e);
        ClearHover();
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.Clear(Theme.Paper);
        var plot = Plot;
        if (plot.Width <= 0 || plot.Height < 2) return;
        using (var axis = new Pen(Theme.SectionRule, Ui.Px(1)))
            g.DrawLine(axis, plot.Left, plot.Bottom, plot.Right, plot.Bottom);
        using (var pen = new Pen(Theme.RowRule)) {
            pen.DashPattern = new float[] { Ui.Px(3), Ui.Px(3) };
            g.DrawLine(pen, plot.Left, plot.Top, plot.Right, plot.Top);
            int mid = plot.Top + plot.Height / 2;
            g.DrawLine(pen, plot.Left, mid, plot.Right, mid);
        }
        PaintMargins(g, plot);
        if (bins.Length == 0) {
            Ui.Text(g, "暂无趋势数据", Theme.Small, plot, Theme.Quiet, StringAlignment.Center);
            return;
        }

        int last = bins.Length - 1;
        long max = 1;
        for (int i = 0; i <= last; i++) max = Math.Max(max, bins[i].d + bins[i].u);
        int barWidth = Math.Max(1, Math.Min(Ui.Px(bins.Length < 16 ? 48 : 24), (int)Math.Round(0.62 * plot.Width / bins.Length)));
        int min = Math.Min(Ui.Px(2), plot.Height / 2);
        using (var down = new SolidBrush(Theme.DownloadBar))
        using (var up = new SolidBrush(Theme.UploadBar))
        using (var divider = new SolidBrush(Theme.Paper))
        using (var hover = new SolidBrush(Theme.Sand)) {
            var saved = g.Save();
            g.SetClip(plot, CombineMode.Intersect);
            for (int i = 0; i <= last; i++) {
                int left = Edge(plot, i), right = Edge(plot, i + 1);
                var b = bins[i];
                if (i == hoverIndex && (ToSec <= FromSec || OutsideLabel(b.ts) == null))
                    g.FillRectangle(hover, left, plot.Top, right - left, plot.Height);
                int x = (left + right - barWidth) / 2;
                int minDown = b.d > 0 ? min : 0, minUp = b.u > 0 ? min : 0;
                int total = Math.Max(minDown + minUp, (int)Math.Round((double)(b.d + b.u) / max * plot.Height));
                int downHeight = Math.Max(minDown, Math.Min(total - minUp, (int)Math.Round((double)b.d / max * plot.Height)));
                int join = plot.Bottom - downHeight;
                if (b.d > 0) g.FillRectangle(down, x, join, barWidth, downHeight);
                int upHeight = total - downHeight;
                if (b.u > 0) g.FillRectangle(up, x, plot.Bottom - total, barWidth, upHeight);
                // Overlay the shared edge without shifting the stack or hiding tiny segments.
                int seam = Math.Min(Ui.Px(1), Math.Min(upHeight, downHeight) - 1);
                if (seam > 0) g.FillRectangle(divider, x, join - seam / 2, barWidth, seam);
            }
            g.Restore(saved);
        }
        int labelWidth = Ui.Px(bins[0].label != null && bins[0].label.Length > 5 ? 86 : 40);
        DrawLabel(g, plot, 0, labelWidth);
        if (last >= 2 && Width >= 3 * labelWidth + Ui.Px(24)) DrawLabel(g, plot, bins.Length / 2, labelWidth);
        if (last > 0 && Width >= 2 * labelWidth + Ui.Px(8)) DrawLabel(g, plot, last, labelWidth);
    }

    void DrawLabel(Graphics g, Rectangle plot, int i, int width) {
        int center = (Edge(plot, i) + Edge(plot, i + 1)) / 2;
        if (center < 0 || center > Width) return;
        int x = Math.Max(0, Math.Min(Width - width, center - width / 2));
        var label = new Rectangle(x, plot.Bottom + Ui.Px(3), width, Ui.Px(17));
        Ui.Text(g, bins[i].label, Theme.Tiny, label, Theme.Quiet, StringAlignment.Center);
    }

    protected override void Dispose(bool disposing) {
        if (disposing) { wheelEnd.Dispose(); tip.Dispose(); }
        base.Dispose(disposing);
    }
}
