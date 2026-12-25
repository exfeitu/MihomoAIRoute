using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed partial class TrafficChart : IMessageFilter {
    const int HorizontalWheel = 0x020E, PointerDown = 0x0246, PointerUpdate = 0x0245,
        PointerUp = 0x0247, PointerCaptureChanged = 0x024C;
    const uint Touch = 2;
    [DllImport("user32.dll")]
    static extern bool GetPointerType(uint pointerId, out uint pointerType);

    readonly Timer wheelEnd = new Timer { Interval = 150 };
    uint touchId;
    int lastX;
    bool dragging;
    long pendingShift;
    double residual;

    // Keep sub-column motion visible while the database catches up.
    int Offset(Rectangle plot) {
        if (ToSec <= FromSec) return 0;
        return (int)Math.Round((pendingShift - residual) * plot.Width / (ToSec - FromSec));
    }

    string OutsideLabel(long time) {
        DateTime end = DateTime.Today.AddDays(1);
        if (time >= Seconds(end)) return "未来时段";
        if (time < Seconds(end.AddDays(-RetentionDays))) return "超出保留期";
        return null;
    }

    void PaintMargins(Graphics g, Rectangle plot) {
        if (ToSec <= FromSec) return;
        DateTime end = DateTime.Today.AddDays(1);
        double scale = (double)plot.Width / (ToSec - FromSec);
        int before = (int)Math.Round((Seconds(end.AddDays(-RetentionDays)) - FromSec - residual) * scale);
        int after = (int)Math.Round((ToSec + residual - Seconds(end)) * scale);
        if (before > 0) PaintMargin(g, plot, Math.Min(before, plot.Width), true);
        if (after > 0) PaintMargin(g, plot, Math.Min(after, plot.Width), false);
    }

    static void PaintMargin(Graphics g, Rectangle plot, int width, bool past) {
        var r = new Rectangle(past ? plot.Left : plot.Right - width, plot.Top, width, plot.Height);
        using (var brush = new SolidBrush(Theme.Sand)) g.FillRectangle(brush, r);
        int edge = past ? r.Right : r.Left;
        using (var pen = new Pen(Theme.SectionRule)) g.DrawLine(pen, edge, r.Top, edge, r.Bottom);
        if (width >= Ui.Px(76))
            Ui.Text(g, past ? "超出保留期" : "未来时段", Theme.Tiny, r, Theme.Quiet, StringAlignment.Center);
    }

    // 把拖动量换算成时间后按刻度移动。residual 保留不足一步的余量，慢慢拖动也能累积生效。
    void Pan(double seconds) {
        if (ToSec <= FromSec || seconds == 0) return;
        ClearHover();
        int minutes = SpanMinutes;
        int snap = Math.Max(300, Math.Min(step, minutes * 60 / 3));
        if (minutes > 4 * 1440) snap = Math.Max(86400, snap);
        double delta = residual + seconds;
        long jump = (long)Math.Round(delta / snap) * snap;
        if (jump != 0) {
            long old = FromSec;
            MoveWindow(old + jump, minutes, true);
            if (old == FromSec) delta = jump;
        }
        residual = delta - jump;
        Invalidate();
    }

    void BeginPan(int x) {
        EndPan();
        ClearHover();
        lastX = x;
        dragging = true;
        Cursor = Cursors.SizeWE;
    }

    void DragTo(int x) {
        int width = Plot.Width;
        if (dragging && width > 0) Pan((lastX - x) * (double)(ToSec - FromSec) / width);
        lastX = x;
    }

    void EndPan() {
        wheelEnd.Stop();
        dragging = false;
        touchId = 0;
        residual = 0;
        Cursor = Cursors.Hand;
        Invalidate();
    }

    void HorizontalScroll(int delta) {
        if (dragging || delta == 0 || Plot.Width <= 0) return;
        // High-resolution pads send deltas well below one wheel notch.
        Pan(delta * (double)Ui.Px(56) / SystemInformation.MouseWheelScrollDelta *
            (ToSec - FromSec) / Plot.Width);
        wheelEnd.Stop();
        wheelEnd.Start();
    }

    static Point ScreenPoint(IntPtr data) {
        long value = data.ToInt64();
        return new Point((short)value, (short)(value >> 16));
    }

    bool WheelAtChart(Message m) {
        if (!Visible || !IsHandleCreated || !ClientRectangle.Contains(PointToClient(ScreenPoint(m.LParam)))) return false;
        HorizontalScroll((short)(m.WParam.ToInt64() >> 16));
        return true;
    }

    // Windows may send a precision touchpad scroll to the focused control.
    bool IMessageFilter.PreFilterMessage(ref Message m) {
        if (m.Msg != HorizontalWheel || !IsHandleCreated || m.HWnd == Handle) return false;
        var target = FromChildHandle(m.HWnd);
        return target != null && target.FindForm() == FindForm() && WheelAtChart(m);
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        Application.AddMessageFilter(this);
    }

    protected override void OnHandleDestroyed(EventArgs e) {
        Application.RemoveMessageFilter(this);
        base.OnHandleDestroyed(e);
    }

    bool TouchPan(int message, uint id, int x, bool canceled) {
        if (message == PointerDown && !canceled && !dragging && id != 0) {
            BeginPan(x);
            touchId = id;
            return true;
        }
        if (id == 0 || id != touchId) return false;
        if (!canceled && message != PointerCaptureChanged) DragTo(x);
        if (canceled || message == PointerUp || message == PointerCaptureChanged) EndPan();
        return true;
    }

    protected override void WndProc(ref Message m) {
        if (m.Msg == HorizontalWheel && WheelAtChart(m)) return;
        if (m.Msg == PointerDown || m.Msg == PointerUpdate || m.Msg == PointerUp || m.Msg == PointerCaptureChanged) {
            uint id = (ushort)m.WParam.ToInt64(), kind;
            bool canceled = (m.WParam.ToInt64() & 0x80000000L) != 0;
            if ((id == touchId || (m.Msg == PointerDown && GetPointerType(id, out kind) && kind == Touch)) &&
                TouchPan(m.Msg, id, ScreenPoint(m.LParam).X, canceled)) return;
        }
        base.WndProc(ref m);
    }
}
