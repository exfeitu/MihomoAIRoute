using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// The whole gutter accepts input. Hover changes only the ink, never the layout.
internal sealed class PaperScrollBar : Control {
    readonly Action<int> scroll;
    int page, limit, position, grab, wheel;
    bool hot, dragging;

    internal PaperScrollBar(string name, Action<int> scrollTo) {
        scroll = scrollTo;
        AccessibleName = name;
        AccessibleRole = AccessibleRole.ScrollBar;
        DoubleBuffered = true;
        ResizeRedraw = true;
        TabStop = false;
        SetStyle(ControlStyles.Selectable, false);
        Visible = false;
    }

    internal void Sync(int value, int extent, int viewport) {
        page = Math.Max(1, viewport);
        limit = Math.Max(0, extent - page);
        position = Math.Max(0, Math.Min(limit, value));
        Visible = limit > 0 && viewport > 0;
        Invalidate();
    }

    internal int Header;
    int TrackHeight { get { return Math.Max(0, Height - Header); } }
    int Inset { get { return Math.Min(Ui.Px(4), TrackHeight / 8); } }
    internal Rectangle Thumb {
        get {
            int span = TrackHeight - 2 * Inset;
            int length = Math.Max(Math.Min(Ui.Px(28), span * 2 / 3),
                (int)Math.Round(span * (double)page / Math.Max(1, limit + page)));
            int top = Header + Inset + (int)Math.Round((span - length) * (double)position / Math.Max(1, limit));
            int width = Math.Min(Width, Ui.Px(hot || dragging ? 7 : 4));
            return new Rectangle((Width - width) / 2, top, width, length);
        }
    }

    void MoveTo(int value) {
        value = Math.Max(0, Math.Min(value, limit));
        if (position != value) scroll(value);
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || e.Y < Header) return;
        var thumb = Thumb;
        if (e.Y < thumb.Top || e.Y >= thumb.Bottom) {
            MoveTo(position + (e.Y < thumb.Top ? -page : page));
            return;
        }
        grab = e.Y - thumb.Top;
        dragging = Capture = true;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        if (!dragging) return;
        int travel = Math.Max(1, TrackHeight - 2 * Inset - Thumb.Height);
        int offset = Math.Max(0, Math.Min(travel, e.Y - grab - Header - Inset));
        MoveTo((int)Math.Round(offset * (double)limit / travel));
    }

    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) Capture = false;
    }
    protected override void OnMouseCaptureChanged(EventArgs e) {
        base.OnMouseCaptureChanged(e);
        if (!Capture) { dragging = false; Invalidate(); }
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
    protected override void OnVisibleChanged(EventArgs e) {
        base.OnVisibleChanged(e);
        if (!Visible) { hot = false; Capture = false; wheel = 0; }
    }

    internal int LineSize = 1;
    protected override void OnMouseWheel(MouseEventArgs e) {
        var handled = e as HandledMouseEventArgs;
        if (handled != null) handled.Handled = true;
        int lines = SystemInformation.MouseWheelScrollLines;
        wheel += e.Delta * (lines < 0 ? page : Math.Min(page, lines * LineSize));
        int step = SystemInformation.MouseWheelScrollDelta;
        MoveTo(position - wheel / step);
        wheel %= step;
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.Clear(Theme.Paper);
        var grid = Parent as DataGridView;
        if (grid != null && Header > 0) {
            var fill = grid.ColumnHeadersDefaultCellStyle.BackColor;
            using (var brush = new SolidBrush(fill)) g.FillRectangle(brush, 0, 0, Width, Header);
            using (var pen = new Pen(Theme.Line))
                g.DrawLine(pen, 0, Header - 1, Width, Header - 1);
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = Thumb;
        Color ink = dragging ? Theme.Clay : hot ? Theme.Quiet : Theme.ScrollThumb;
        if (hot || dragging) {
            var rail = new Rectangle(r.Left, Header + Inset, r.Width, TrackHeight - 2 * Inset);
            Theme.Box(g, rail, r.Width, Theme.Sand, Theme.Sand);
        }
        Theme.Box(g, r, r.Width, ink, ink);
    }
}

// Keep DataGridView's native wheel, touch, keyboard and column sizing logic.
// These grids have uniform, unfrozen rows. Express the thumb position in rows.
internal class PaperGrid : DataGridView {
    readonly PaperScrollBar bar;

    internal PaperGrid() {
        DoubleBuffered = true;
        ScrollBars = ScrollBars.Vertical;
        bar = new PaperScrollBar("表格滚动", row => FirstDisplayedScrollingRowIndex = row);
        Controls.Add(bar);
        var native = VerticalScrollBar;
        native.Region = new Region(Rectangle.Empty);
        native.VisibleChanged += (s,e) => SyncBar();
        native.SizeChanged += (s,e) => SyncBar();
        native.LocationChanged += (s,e) => SyncBar();
        ColumnHeadersHeightChanged += (s,e) => SyncBar();
        Scroll += (s,e) => SyncBar();
    }

    bool updating;
    // 跨刷新、收起再打开时，只保留首行与选中行的标识，不持有旧表格行。
    string[] rowKeys = new string[0];
    string anchor, selected;
    int topIndex, column = 1;

    void RememberRows() {
        if (rowKeys.Length == 0) return;
        topIndex = Math.Max(0, FirstDisplayedScrollingRowIndex);
        anchor = topIndex < rowKeys.Length ? rowKeys[topIndex] : null;
        int pick = SelectedRows.Count == 0 ? -1 : SelectedRows[0].Index;
        selected = pick >= 0 && pick < rowKeys.Length ? rowKeys[pick] : null;
        column = CurrentCell == null ? 1 : CurrentCell.ColumnIndex;
    }

    internal void ReleaseRows() {
        RememberRows();
        rowKeys = new string[0];
        if (RowCount > 0) Rows.Clear();
    }

    internal void ReplaceRows(string[] keys, bool reset, Action populate) {
        RememberRows();
        if (reset) { topIndex = 0; anchor = selected = null; }
        // 流量排行榜停在顶部时，第一名变化也应继续显示榜首。
        if (VirtualMode && topIndex == 0) anchor = null;
        BeginRows();
        try {
            populate();
            rowKeys = keys;
            if (keys.Length == 0) { topIndex = 0; anchor = selected = null; return; }
            int pick = selected == null ? -1 : Array.IndexOf(keys, selected);
            if (pick >= 0) CurrentCell = Rows[pick].Cells[Columns[column].Visible ? column : 1];
            else ClearSelection();
        } finally { EndRows(); }
        if (Visible && ClientSize.Height > ColumnHeadersHeight) {
            int first = anchor == null ? -1 : Array.IndexOf(keys, anchor);
            FirstDisplayedScrollingRowIndex = first >= 0 ? first : Math.Min(topIndex, keys.Length - 1);
        }
        Invalidate();
    }

    internal void BeginRows() {
        updating = true;
        SuspendLayout();
    }

    internal void EndRows() {
        ResumeLayout();
        updating = false;
        SyncBar();
    }

    void SyncBar() {
        if (updating || IsDisposed || Disposing) return;
        var native = VerticalScrollBar;
        bar.Header = Math.Max(0, ColumnHeadersHeight - native.Top);
        bar.Bounds = native.Bounds;
        int count = native.Visible ? RowCount : 0;
        bar.Sync(FirstDisplayedScrollingRowIndex, count, (bar.Height - bar.Header) / RowTemplate.Height);
    }
}
