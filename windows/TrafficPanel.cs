using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

internal sealed class MeterSummary {
    public long proxyD, proxyU, proxyTotal, billTotal, directTotal, unassignedTotal;
}

internal sealed class MeterBudget {
    public string name, billingMode, expireDate, exhaustDate, deadlineDate;
    public bool active, expired, stale, usageKnown, localOnly, deadlineIsExpiry;
    public int sampleDays;
    public long usedBytes, totalBytes, providerTotalBytes, remainingBytes;
    public long localCycleBytes, localCycleBillBytes, dailyAvgBytes, dailyAllowanceBytes;
    public double percent;
    public int resetDay, remainingDays;
    public double customBudgetGB;
    public long expireSec, updatedSec;
}

internal sealed class MeterStatus {
    public string status, sub;
    public bool paused;
    public long downSpeed, upSpeed, updatedAt;
    public MeterSummary today;
    public MeterBudget activeBudget;
    public MeterBudget[] budgets;
}

internal sealed class MeterTrendBin {
    public string label;
    public long ts, d, u;
}

internal sealed class MeterRankItem {
    public string name, raw;
    public long d, u, total, bill;
    public double mult, share;
}

internal sealed class MeterReport {
    public long since, filteredTotal, downSpeed, upSpeed;
    public int step;
    public string activeSub, status;
    public bool paused;
    public MeterSummary summary;
    public MeterTrendBin[] trend;
    public MeterRankItem[] rankings;
    public MeterBudget[] budgets;
    public string[] subscriptions;
    public MeterSettings settings;
}

internal sealed class MeterAlert {
    public string key, level, title, body;
}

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
        // At full zoom-out both edges used to be locked. Keep at least half
        // a screen of the retention window visible while sliding past an edge.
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

internal sealed class TrafficPanel : Panel {
    readonly PaperSelect subSelect, rangeSelect;
    readonly Timer rangeTimer = new Timer { Interval = 75 };
    readonly DateTimePicker fromPicker = new DateTimePicker(), toPicker = new DateTimePicker();
    readonly Label dateSep;
    readonly PaperButton autoBtn, refreshBtn, csvBtn, settingsBtn;
    readonly PaperButton[] dimBtns;
    readonly FlowLayoutPanel filterChips = new FlowLayoutPanel();
    readonly Label rankMeta, trendTitle, trendFooter, budgetTitle;
    readonly TrafficChart chart = new TrafficChart();
    readonly Panel budgetBox = new Panel();
    readonly Panel budgetClip = new Panel();
    readonly PaperScrollBar budgetScroll;
    readonly PaperGrid grid = new PaperGrid();
    readonly Timer autoTimer = new Timer();

    readonly string[] rangeKeys = { "hour", "today", "yesterday", "week", "month", "this_month", "custom" };
    readonly string[] rangeLabels = { "1小时", "今天", "昨天", "近7天", "近30天", "本月", "自定义" };
    readonly string[] dimKeys = { "app", "host", "node", "sub", "grp" };
    readonly string[] dimLabels = { "应用", "域名", "节点", "订阅", "策略组" };

    string selectedRange = "today";
    string selectedDim = "app";
    string selectedSub = "";
    string sortBy = "total";
    string sortDir = "desc";
    readonly Dictionary<string, string> filters = new Dictionary<string, string>();
    bool autoRefresh = true;
    int hoverRow = -1;
    bool resetRanking;
    internal int HeaderInset { get; private set; }

    internal void PlaceLedger(int x, int y, int w, int h, bool withTitle) {
        int oldInset = HeaderInset;
        Size oldSize = Size;
        HeaderInset = withTitle ? 134 : 0;
        this.Place(x,y,w,h);
        if (oldSize == Size && oldInset != HeaderInset) Arrange();
    }
    int metricTop, splitY, splitH, chartWidth;
    string trendTotals = "", trendPeak = "";
    bool compact, summaryOnly;

    MeterReport report;
    long liveDownSpeed, liveUpSpeed;

    internal Action<Dictionary<string, object>> OnQuery;
    internal Action<string, Dictionary<string, object>> OnExportCsv;
    internal Action OnOpenSettings;
    internal Action<bool> OnToggleAutoRefresh;

    void ChangeQuery() {
        resetRanking = true;
        RequestQuery();
    }

    internal TrafficPanel(Control host) {
        DoubleBuffered = true;
        BackColor = Theme.Paper;
        ForeColor = Theme.Ink;
        host.Controls.Add(this);

        subSelect = new PaperSelect(this, "全部订阅");
        subSelect.SetItems(new[] { "" }, "");
        subSelect.SelectionChanged = val => {
            selectedSub = val ?? "";
            filters.Clear();
            RebuildFilterChips();
            ChangeQuery();
        };

        rangeSelect = new PaperSelect(this, "时间范围");
        rangeSelect.SetItems(rangeLabels, rangeLabels[1]);
        rangeSelect.SelectionChanged = label => SelectRange(rangeKeys[Array.IndexOf(rangeLabels, label)]);
        rangeTimer.Tick += (s, e) => RequestQuery();
        chart.RangeChanged = Navigate;
        chart.ResetRequested = () => SelectRange("today");

        fromPicker.Format = DateTimePickerFormat.Short;
        toPicker.Format = DateTimePickerFormat.Short;
        fromPicker.Font = Theme.Small;
        toPicker.Font = Theme.Small;
        fromPicker.Value = DateTime.Today;
        toPicker.Value = DateTime.Today;
        fromPicker.Visible = toPicker.Visible = false;
        fromPicker.ValueChanged += (s, e) => { if (selectedRange == "custom") ChangeQuery(); };
        toPicker.ValueChanged += (s, e) => { if (selectedRange == "custom") ChangeQuery(); };
        Controls.Add(fromPicker);
        Controls.Add(toPicker);
        dateSep = Theme.Label(this, "至", Theme.Small, Theme.Quiet);
        dateSep.TextAlign = ContentAlignment.MiddleCenter;
        dateSep.Visible = false;

        autoBtn = new PaperButton(this, "自动", "outline", "", () => {
            autoRefresh = !autoRefresh;
            autoBtn.Active = autoRefresh;
            autoTimer.Enabled = autoRefresh && Visible;
            if (OnToggleAutoRefresh != null) OnToggleAutoRefresh(autoRefresh);
        });
        autoBtn.Font = Theme.Small;
        autoBtn.Active = true;
        refreshBtn = new PaperButton(this, "刷新", "plain", "scan", RequestQuery);
        refreshBtn.Font = Theme.Small;
        csvBtn = new PaperButton(this, "导出", "plain", "export", ExportCsvClick);
        csvBtn.Font = Theme.Small;
        settingsBtn = new PaperButton(this, "预算设置", "outline", "", () => {
            if (OnOpenSettings != null) OnOpenSettings();
        });
        settingsBtn.Font = Theme.Small;

        trendTitle = Theme.Label(this, "代理流量趋势", Theme.Medium, Theme.Ink);
        trendFooter = Theme.Label(this, "直连(不计入): —  ·  未归属: —", Theme.Tiny, Theme.Quiet);
        chart.TitleChanged = title => trendTitle.Text = title;
        trendTitle.Click += (s, e) => SelectRange("today");
        trendTitle.AccessibleDescription = "滚轮缩放，触控板双指横滑、触屏滑动或按住鼠标左键平移，单击标题复位";
        trendTitle.Cursor = Cursors.Hand;
        Controls.Add(chart);

        budgetTitle = Theme.Label(this, "订阅预算与预测", Theme.Medium, Theme.Ink);
        budgetBox.AutoScroll = true;
        budgetBox.BackColor = Theme.Paper;
        // Clip the native non-client gutter, retaining AutoScroll for touch and wheel input.
        budgetClip.Controls.Add(budgetBox);
        Controls.Add(budgetClip);
        budgetScroll = new PaperScrollBar("订阅预算滚动", value => {
            budgetBox.AutoScrollPosition = new Point(0, value);
            SyncBudgetScroll();
        }) { LineSize = Ui.Px(16) };
        Controls.Add(budgetScroll);
        budgetBox.Scroll += (s,e) => SyncBudgetScroll();
        budgetBox.MouseWheel += (s,e) => SyncBudgetScroll();

        dimBtns = new PaperButton[dimKeys.Length];
        for (int i = 0; i < dimKeys.Length; i++) {
            string dk = dimKeys[i];
            var btn = new PaperButton(this, dimLabels[i], "tab", "", () => {
                selectedDim = dk;
                UpdateDimButtons();
                ChangeQuery();
            });
            btn.Font = Theme.Small;
            btn.Active = dk == selectedDim;
            dimBtns[i] = btn;
        }
        rankMeta = Theme.Label(this, "", Theme.Small, Theme.Quiet);
        rankMeta.TextAlign = ContentAlignment.MiddleRight;

        filterChips.AutoScroll = false;
        filterChips.WrapContents = false;
        filterChips.BackColor = Theme.Paper;
        Controls.Add(filterChips);

        InitGrid();
        Controls.Add(grid);

        autoTimer.Interval = 6000;
        autoTimer.Tick += (s, e) => { if (Visible && autoRefresh) RequestQuery(); };
        VisibleChanged += (s, e) => {
            autoTimer.Enabled = Visible && autoRefresh;
            if (Visible) RequestQuery();
        };
        SizeChanged += (s, e) => Arrange();
        ApplyTheme();
    }

    void InitGrid() {
        grid.ReadOnly = true;
        grid.BorderStyle = BorderStyle.None;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.None;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersHeight = Ui.Px(36);
        grid.RowHeadersVisible = false;
        grid.RowTemplate.Height = Ui.Px(38);
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = false;
        grid.AllowUserToResizeRows = grid.AllowUserToResizeColumns = grid.AllowUserToAddRows = grid.AllowUserToDeleteRows = false;
        grid.EnableHeadersVisualStyles = false;

        AddCol("rank", "#", 40, true, DataGridViewContentAlignment.MiddleCenter);
        AddCol("name", "应用", 220, false, DataGridViewContentAlignment.MiddleLeft);
        AddCol("total", "总流量 ↓", 110, true, DataGridViewContentAlignment.MiddleRight);
        AddCol("d", "下载", 105, true, DataGridViewContentAlignment.MiddleRight);
        AddCol("u", "上传", 105, true, DataGridViewContentAlignment.MiddleRight);
        AddCol("bill", "倍率估算", 110, true, DataGridViewContentAlignment.MiddleRight);
        AddCol("share", "占比", 136, true, DataGridViewContentAlignment.MiddleRight);

        grid.Columns[1].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        grid.ColumnHeaderMouseClick += (s, e) => {
            string[] map = { "", "name", "total", "d", "u", "bill", "total" };
            if (e.ColumnIndex < 1 || e.ColumnIndex >= map.Length) return;
            string colKey = map[e.ColumnIndex];
            if (sortBy == colKey) sortDir = sortDir == "desc" ? "asc" : "desc";
            else { sortBy = colKey; sortDir = colKey == "name" ? "asc" : "desc"; }
            UpdateSortHeaders();
            ChangeQuery();
        };
        Action<int> drill = index => {
            if (index < 0 || report == null || report.rankings == null || index >= report.rankings.Length) return;
            var item = report.rankings[index];
            string val = string.IsNullOrEmpty(item.raw) ? item.name : item.raw;
            filters[selectedDim] = val;
            string nextDim = selectedDim == "app" ? "host" : "app";
            if (filters.ContainsKey(nextDim)) {
                foreach (var dk in dimKeys) {
                    if (!filters.ContainsKey(dk)) { nextDim = dk; break; }
                }
            }
            selectedDim = nextDim;
            UpdateDimButtons();
            RebuildFilterChips();
            ChangeQuery();
        };
        grid.CellClick += (s, e) => drill(e.RowIndex);
        grid.KeyDown += (s, e) => {
            if (e.KeyCode != Keys.Enter || grid.CurrentRow == null) return;
            e.SuppressKeyPress = true;
            drill(grid.CurrentRow.Index);
        };
        grid.CellMouseEnter += (s, e) => {
            if (e.RowIndex != hoverRow) {
                int old = hoverRow; hoverRow = e.RowIndex;
                if (old >= 0 && old < grid.RowCount) grid.InvalidateRow(old);
                if (hoverRow >= 0 && hoverRow < grid.RowCount) grid.InvalidateRow(hoverRow);
            }
            grid.Cursor = e.RowIndex >= 0 ? Cursors.Hand : Cursors.Default;
        };
        grid.MouseLeave += (s, e) => {
            if (hoverRow >= 0 && hoverRow < grid.RowCount) {
                int old = hoverRow; hoverRow = -1; grid.InvalidateRow(old);
            }
        };
        grid.CellFormatting += (s, e) => {
            if (e.RowIndex < 0) return;
            e.CellStyle.BackColor = e.RowIndex == hoverRow ? Theme.Sand : Theme.Paper;
            if (e.ColumnIndex == 0) e.CellStyle.ForeColor = Theme.Quiet;
            else if (e.ColumnIndex == 3) e.CellStyle.ForeColor = Theme.DownloadText;
            else if (e.ColumnIndex == 4) e.CellStyle.ForeColor = Theme.UploadText;
            else e.CellStyle.ForeColor = Theme.Ink;
        };
        grid.CellPainting += (s, e) => {
            bool share = e.RowIndex >= 0 && e.ColumnIndex == 6 && report != null &&
                report.rankings != null && e.RowIndex < report.rankings.Length;
            Theme.PaintCell(e, !share, e.RowIndex < 0 ? Theme.Line : Theme.RowRule);
            if (!share) return;
            var item = report.rankings[e.RowIndex];
            string pctText = (item.share * 100).ToString("0.0") + "%";
            var saved = e.Graphics.Save();
            Ui.Canvas(e.Graphics);
            var cell = e.CellBounds;
            var r = new Rectangle(Ui.Dip(cell.X), Ui.Dip(cell.Y), Ui.Dip(cell.Width), Ui.Dip(cell.Height));
            Ui.Caption(e.Graphics, pctText, Theme.NumberSmall, new Rectangle(r.Left + 4, r.Top, 56, r.Height), Theme.Ink, StringAlignment.Far);
            int barX = r.Left + 68, barW = Math.Max(20, r.Width - 78), barY = r.Top + (r.Height - 5) / 2;
            Theme.Box(e.Graphics, new Rectangle(barX, barY, barW, 5), 2, Theme.RowRule, Theme.RowRule);
            int fillW = Math.Max(item.share > 0 ? 3 : 0, (int)(barW * Math.Min(1.0, item.share)));
            if (fillW > 0) Theme.Box(e.Graphics, new Rectangle(barX, barY, fillW, 5), 2, Theme.Primary, Theme.Primary);
            e.Graphics.Restore(saved);
        };
    }

    void AddCol(string name, string header, int width, bool numeric, DataGridViewContentAlignment align) {
        var c = new DataGridViewTextBoxColumn {
            Name = name, HeaderText = header, Width = Ui.Px(width),
            SortMode = DataGridViewColumnSortMode.NotSortable
        };
        if (numeric) c.DefaultCellStyle.Font = Theme.NumberSmall;
        c.DefaultCellStyle.Alignment = align;
        c.HeaderCell.Style.Alignment = align;
        grid.Columns.Add(c);
    }

    void Navigate() {
        bool entering = selectedRange != "view";
        selectedRange = "view";
        if (entering) {
            fromPicker.Visible = toPicker.Visible = dateSep.Visible = false;
            Arrange();
        }
        UpdateRangeLabel();
        resetRanking = true;
        if (!rangeTimer.Enabled) rangeTimer.Start();
    }

    void UpdateRangeLabel() {
        string label;
        if (selectedRange != "view") {
            label = rangeLabels[Array.IndexOf(rangeKeys, selectedRange)];
        } else {
            int minutes = chart.SpanMinutes;
            DateTime a = TrafficChart.Local(chart.FromSec), b = TrafficChart.Local(chart.ToSec);
            string duration = minutes >= 1440 ? minutes / 1440 + " 天" :
                minutes >= 60 ? minutes / 60 + " 小时" : minutes + " 分钟";
            string dates;
            if (minutes >= 1440 && a.TimeOfDay == TimeSpan.Zero && b.TimeOfDay == TimeSpan.Zero) {
                var last = b.AddDays(-1);
                string pattern = a.Year == last.Year && a.Year == DateTime.Today.Year ? "MM-dd" : "yyyy-MM-dd";
                dates = a.ToString(pattern) + (a == last ? "" : " 至 " + last.ToString(pattern));
            } else {
                dates = a.ToString("MM-dd HH:mm") + " 至 " + b.ToString(a.Date == b.Date ? "HH:mm" : "MM-dd HH:mm");
            }
            label = duration + "  ·  " + dates;
            rangeSelect.AccessibleName = "时间范围，" + label;
            if (TextRenderer.MeasureText(label, Theme.Small).Width > rangeSelect.Width - Ui.Px(34)) label = duration;
        }
        rangeSelect.SelectedValue = label;
        if (selectedRange != "view") rangeSelect.AccessibleName = "时间范围，" + label;
    }

    void SelectRange(string rk) {
        selectedRange = rk;
        bool custom = rk == "custom";
        fromPicker.Visible = toPicker.Visible = dateSep.Visible = custom;
        Arrange();
        ChangeQuery();
    }

    void UpdateDimButtons() {
        for (int i = 0; i < dimKeys.Length; i++) dimBtns[i].Active = dimKeys[i] == selectedDim;
        UpdateSortHeaders();
    }

    void UpdateSortHeaders() {
        string arrow = sortDir == "asc" ? " ↑" : " ↓";
        string dimTitle = dimLabels[Array.IndexOf(dimKeys, selectedDim)];
        grid.Columns[1].HeaderText = dimTitle + (sortBy == "name" ? arrow : "");
        grid.Columns[2].HeaderText = "总流量" + (sortBy == "total" ? arrow : "");
        grid.Columns[3].HeaderText = "下载" + (sortBy == "d" ? arrow : "");
        grid.Columns[4].HeaderText = "上传" + (sortBy == "u" ? arrow : "");
        grid.Columns[5].HeaderText = "倍率估算" + (sortBy == "bill" ? arrow : "");
    }

    void RebuildFilterChips() {
        while (filterChips.Controls.Count > 0) filterChips.Controls[0].Dispose();
        foreach (var kv in filters) {
            string k = kv.Key;
            string label = dimLabels[Array.IndexOf(dimKeys, k)] + " · " + kv.Value + "  ×";
            var chip = new PaperButton(filterChips, label, "chip", "", () => {
                filters.Remove(k);
                RebuildFilterChips();
                ChangeQuery();
            });
            chip.AccessibleName = "移除筛选，" + label;
            chip.Font = Theme.Tiny;
            chip.AutoSize = false;
            chip.Height = Ui.Px(24);
            chip.Margin = new Padding(0, Ui.Px(2), Ui.Px(6), Ui.Px(2));
        }
        Arrange();
    }

    Dictionary<string, object> BuildQueryParams() {
        DateTime now = DateTime.Now;
        DateTime start = DateTime.Today;
        DateTime end = start.AddDays(1);
        if (selectedRange == "hour") {
            long slot = (long)(DateTimeOffset.Now.ToUnixTimeSeconds() / 300) * 300 + 300;
            end = DateTimeOffset.FromUnixTimeSeconds(slot).LocalDateTime;
            start = end.AddHours(-1);
        } else if (selectedRange == "yesterday") {
            end = start;
            start = start.AddDays(-1);
        } else if (selectedRange == "week") {
            start = start.AddDays(-6);
        } else if (selectedRange == "month") {
            start = start.AddDays(-29);
        } else if (selectedRange == "this_month") {
            start = new DateTime(now.Year, now.Month, 1);
        } else if (selectedRange == "custom") {
            start = fromPicker.Value.Date;
            end = toPicker.Value.Date.AddDays(1);
            if (end <= start) end = start.AddDays(1);
        }
        var p = new Dictionary<string, object>();
        if (selectedRange != "view") {
            chart.FromSec = new DateTimeOffset(start).ToUnixTimeSeconds();
            chart.ToSec = new DateTimeOffset(end).ToUnixTimeSeconds();
        }
        p["fromSec"] = chart.FromSec;
        p["toSec"] = chart.ToSec;
        p["sub"] = selectedSub;
        p["dim"] = selectedDim;
        p["sortBy"] = sortBy;
        p["sortDir"] = sortDir;
        p["filters"] = new Dictionary<string, string>(filters);
        return p;
    }

    internal void RequestQuery() {
        rangeTimer.Stop();
        var query = BuildQueryParams();
        if (OnQuery != null) OnQuery(query);
    }

    void ExportCsvClick() {
        using (var dlg = new SaveFileDialog()) {
            dlg.Title = "导出代理流量明细 CSV";
            dlg.Filter = "CSV 文件 (*.csv)|*.csv";
            dlg.FileName = "MihomoTraffic-" + DateTime.Now.ToString("yyyy-MM-dd") + ".csv";
            if (dlg.ShowDialog(FindForm()) == DialogResult.OK && OnExportCsv != null) {
                OnExportCsv(dlg.FileName, BuildQueryParams());
            }
        }
    }

    internal void UpdateLiveSpeed(long downSpeed, long upSpeed) {
        liveDownSpeed = downSpeed;
        liveUpSpeed = upSpeed;
        Invalidate(new Rectangle(0, Ui.Px(38), Width, Ui.Px(106)));
    }

    internal void SetAutoRefresh(bool enabled) {
        autoRefresh = enabled;
        autoBtn.Active = enabled;
        autoTimer.Enabled = enabled && Visible;
    }

    internal void ApplyReport(MeterReport data) {
        if (data == null || rangeTimer.Enabled) return;
        report = data;
        liveDownSpeed = data.downSpeed;
        liveUpSpeed = data.upSpeed;

        var subNames = new List<string> { "" };
        if (!string.IsNullOrEmpty(data.activeSub) && !subNames.Contains(data.activeSub)) subNames.Add(data.activeSub);
        if (data.budgets != null) {
            foreach (var b in data.budgets) if (!string.IsNullOrEmpty(b.name) && !subNames.Contains(b.name)) subNames.Add(b.name);
        }
        if (data.subscriptions != null) {
            foreach (var s in data.subscriptions) if (!string.IsNullOrEmpty(s) && !subNames.Contains(s)) subNames.Add(s);
        }
        subSelect.SetItems(subNames, subNames.Contains(selectedSub) ? selectedSub : "");

        if (data.settings != null) chart.RetentionDays = Math.Max(7, Math.Min(3650, data.settings.retentionDays));
        chart.SetBins(data.trend, data.step);
        var sum = data.summary ?? new MeterSummary();
        long peakVal = 0;
        string peakLbl = "";
        if (data.trend != null) {
            foreach (var b in data.trend) {
                if (b.d + b.u > peakVal) { peakVal = b.d + b.u; peakLbl = b.label; }
            }
        }
        trendTotals = "直连(不计入) " + Theme.FormatBytes(sum.directTotal) +
            "  ·  未归属 " + Theme.FormatBytes(sum.unassignedTotal);
        trendPeak = peakVal > 0 ? "峰值 " + peakLbl + " (" + Theme.FormatBytes(peakVal) + ")" : "";
        LayoutTrend();

        RenderBudgets(data.budgets);

        var list = data.rankings ?? new MeterRankItem[0];
        rankMeta.Text = list.Length + " 项 · 合计 " + Theme.FormatBytes(data.filteredTotal);
        int first = grid.FirstDisplayedScrollingRowIndex;
        string anchor = resetRanking || first <= 0 ? null : grid.Rows[first].Tag as string;
        string selected = resetRanking || grid.SelectedRows.Count == 0 ? null : grid.SelectedRows[0].Tag as string;
        int column = grid.CurrentCell == null ? 1 : grid.CurrentCell.ColumnIndex;
        int restore = -1, pick = -1;
        grid.BeginRows();
        grid.Rows.Clear();
        for (int i = 0; i < list.Length; i++) {
            var it = list[i];
            string display = it.name;
            if (selectedDim == "node" && it.mult > 0 && Math.Abs(it.mult - 1.0) > 0.001) {
                display += "  [" + it.mult.ToString("0.##") + "×]";
            }
            grid.Rows.Add(
                (i + 1).ToString(),
                display,
                Theme.FormatBytes(it.total),
                Theme.FormatBytes(it.d),
                Theme.FormatBytes(it.u),
                Theme.FormatBytes(it.bill),
                (it.share * 100).ToString("0.0") + "%"
            );
            var key = String.IsNullOrEmpty(it.raw) ? it.name : it.raw;
            grid.Rows[i].Tag = key;
            if (key != null && key == anchor) restore = i;
            if (key != null && key == selected) pick = i;
        }
        if (pick >= 0) grid.CurrentCell = grid.Rows[pick].Cells[grid.Columns[column].Visible ? column : 1];
        else grid.ClearSelection();
        grid.EndRows();
        if (grid.Visible && list.Length > 0 && grid.Height > grid.ColumnHeadersHeight) {
            int fallback = resetRanking ? 0 : Math.Max(0, Math.Min(first, list.Length - 1));
            grid.FirstDisplayedScrollingRowIndex = restore >= 0 ? restore : fallback;
        }
        resetRanking = false;
        Invalidate();
    }

    internal static string[] BudgetDetails(MeterBudget b) {
        bool monthly = b.billingMode == "monthly";
        var parts = new List<string> { monthly ? "月付" : b.billingMode == "usage" ? "按量" : "待设置" };
        if (b.expired) parts.Add("已到期");
        else if (b.stale) parts.Add("待更新订阅");
        else if (!b.usageKnown) parts.Add("已用量未知");
        else if (b.totalBytes <= 0) parts.Add("总额度未知");
        else {
            parts.Add(b.remainingBytes > 0 ? "剩 " + Theme.FormatBytes(b.remainingBytes) : "已用尽");
            if (b.remainingBytes > 0 && b.remainingDays > 0)
                parts.Add("每天可用 " + Theme.FormatBytes(b.dailyAllowanceBytes));
            if (!string.IsNullOrEmpty(b.exhaustDate)) parts.Add("预计 " + b.exhaustDate + " 用尽");
            else if (b.remainingBytes > 0 && b.billingMode == "usage" && b.dailyAvgBytes == 0)
                parts.Add(b.sampleDays < 2 ? "样本不足" : "近期无用量");
            else if (b.billingMode == "usage" && b.dailyAvgBytes > 0)
                parts.Add("本机日均 " + Theme.FormatBytes(b.dailyAvgBytes));
        }
        if (!b.expired && !b.stale) {
            if (monthly && !string.IsNullOrEmpty(b.deadlineDate))
                parts.Add(b.deadlineDate + (b.deadlineIsExpiry ? " 到期" : b.resetDay > 0 ? " 重置" : " 预计重置"));
            else {
                if (monthly) parts.Add("重置日未知");
                if (!string.IsNullOrEmpty(b.expireDate)) parts.Add(b.expireDate + " 到期");
            }
        }
        return parts.ToArray();
    }

    static List<string> BudgetLines(MeterBudget item, int width) {
        var lines = new List<string>();
        foreach (string part in BudgetDetails(item)) {
            int last = lines.Count - 1;
            string combined = last >= 0 ? lines[last] + " · " + part : part;
            if (last < 0 || TextRenderer.MeasureText(combined, Theme.Tiny).Width > Ui.Px(width))
                lines.Add(part);
            else lines[last] = combined;
        }
        return lines;
    }

    void SyncBudgetScroll() {
        budgetScroll.Sync(-budgetBox.AutoScrollPosition.Y, budgetBox.DisplayRectangle.Height, budgetBox.ClientSize.Height);
    }

    void RenderBudgets(MeterBudget[] budgets) {
        int scroll = -budgetBox.AutoScrollPosition.Y;
        budgetBox.SuspendLayout();
        budgetBox.AutoScrollPosition = Point.Empty;
        while (budgetBox.Controls.Count > 0) budgetBox.Controls[0].Dispose();
        if (budgets == null || budgets.Length == 0) {
            var empty = Theme.Label(budgetBox, "暂无订阅额度信息", Theme.Small, Theme.Quiet);
            empty.Place(2, 10, Math.Max(120, Ui.Dip(budgetClip.Width) - 12), 24);
            budgetBox.ResumeLayout();
            SyncBudgetScroll();
            return;
        }
        int y = 0;
        int w = Math.Max(1, Ui.Dip(budgetClip.Width) - 3);
        for (int i = 0; i < budgets.Length; i++) {
            var item = budgets[i];
            bool last = i == budgets.Length - 1;
            var row = new Panel { BackColor = Theme.Paper, Cursor = Cursors.Hand };
            bool showBar = item.usageKnown && item.totalBytes > 0;
            string title = item.name + (item.active ? " · 当前" : "");
            string quotaStr = !item.usageKnown ? "" : !showBar ? "已用 " + Theme.FormatBytes(item.usedBytes)
                : (item.localOnly ? "估算 " : "") + (item.usedBytes / 1073741824.0).ToString("0.0") + " / " +
                  (item.totalBytes / 1073741824.0).ToString("0.0") + " GiB (" + item.percent.ToString("0") + "%)";
            int quotaW = Ui.Dip(TextRenderer.MeasureText(quotaStr, Theme.NumberSmall).Width);
            int extra = w < 24 + quotaW + Ui.Dip(TextRenderer.MeasureText(title, Theme.Small).Width) ? 20 : 0;
            var lines = BudgetLines(item, w - 12);
            int detailY = (showBar ? 37 : 26) + extra;
            int rowHeight = detailY + lines.Count * 18 + 5;
            row.AccessibleName = title + " " + quotaStr + " " + string.Join(" ", lines);
            row.Place(0, y, w, rowHeight);
            row.Click += (s, e) => {
                selectedSub = selectedSub == item.name ? "" : item.name;
                subSelect.SelectedValue = selectedSub;
                filters.Clear();
                RebuildFilterChips();
                ChangeQuery();
            };
            row.Paint += (s, e) => {
                var g = e.Graphics;
                Ui.Canvas(g);
                bool sel = selectedSub == item.name;
                if (sel) Theme.Box(g, new Rectangle(0, 2, w, rowHeight - 4), 8, Theme.Warm, Theme.Warm);
                int qWidth = extra > 0 ? w - 12 : quotaW;
                Ui.Caption(g, title, Theme.Small, new Rectangle(6, 5, extra > 0 ? w - 12 : w - qWidth - 18, 18), item.active ? Theme.Clay : Theme.Ink);
                Ui.Caption(g, quotaStr, Theme.NumberSmall, new Rectangle(w - qWidth - 6, 5 + extra, qWidth, 18), Theme.Ink, extra > 0 ? StringAlignment.Near : StringAlignment.Far);

                if (showBar) {
                    int barW = w - 12;
                    Theme.Box(g, new Rectangle(6, 27 + extra, barW, 5), 2, Theme.RowRule, Theme.RowRule);
                    int fw = Math.Max(3, (int)(barW * Math.Min(1.0, item.percent / 100.0)));
                    Color barColor = item.percent >= 95 ? Theme.Red : item.percent >= 80 ? Theme.Amber : Theme.Green;
                    if (item.usedBytes > 0) Theme.Box(g, new Rectangle(6, 27 + extra, fw, 5), 2, barColor, barColor);
                }

                for (int line = 0; line < lines.Count; line++)
                    Ui.Caption(g, lines[line], Theme.Tiny, new Rectangle(6, detailY + 18 * line, w - 12, 18), Theme.Quiet);

                if (!last && !sel) {
                    using (var p = new Pen(Theme.RowRule)) g.DrawLine(p, 6, rowHeight - 1, w - 6, rowHeight - 1);
                }
            };
            budgetBox.Controls.Add(row);
            y += rowHeight + 2;
        }
        budgetBox.ResumeLayout();
        if (scroll > 0) budgetBox.AutoScrollPosition = new Point(0, scroll);
        SyncBudgetScroll();
    }

    internal void ApplyTheme() {
        BackColor = Theme.Paper;
        ForeColor = Theme.Ink;
        trendTitle.ForeColor = Theme.Ink;
        trendFooter.ForeColor = Theme.Quiet;
        budgetTitle.ForeColor = Theme.Ink;
        rankMeta.ForeColor = Theme.Quiet;
        dateSep.ForeColor = Theme.Quiet;
        budgetBox.BackColor = Theme.Paper;
        filterChips.BackColor = Theme.Paper;

        grid.BackgroundColor = Theme.Paper;
        grid.GridColor = Theme.RowRule;
        grid.DefaultCellStyle.BackColor = Theme.Paper;
        grid.DefaultCellStyle.ForeColor = Theme.Ink;
        grid.DefaultCellStyle.SelectionBackColor = Theme.Warm;
        grid.DefaultCellStyle.SelectionForeColor = Theme.Ink;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.Sand;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Quiet;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.Sand;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Theme.Quiet;
        grid.ColumnHeadersDefaultCellStyle.Font = Theme.Small;

        if (report != null) RenderBudgets(report.budgets);
        Invalidate(true);
    }

    void LayoutTrend() {
        if (chartWidth <= 0) return;
        string text = trendTotals + (trendPeak.Length == 0 ? "" : "  ·  " + trendPeak);
        bool wrap = !compact && trendPeak.Length > 0 && TextRenderer.MeasureText(text, trendFooter.Font).Width > Ui.Px(chartWidth);
        int footerH = wrap ? 36 : 18;
        trendFooter.Visible = !compact;
        trendFooter.Text = wrap ? trendTotals + "\r\n" + trendPeak : text;
        trendFooter.Place(0, splitY + splitH - footerH, chartWidth, footerH);
        chart.Place(0, splitY + 24, chartWidth, splitH - (compact ? 24 : 28 + footerH));
    }

    void Arrange() {
        int w = Ui.Dip(ClientSize.Width), h = Ui.Dip(ClientSize.Height);
        if (w < 300 || h < 200) return;
        SuspendLayout();

        // Row 1: Clean toolbar (y = 2..32)
        int subW = Math.Min(156, Math.Max(104, w / 7));
        subSelect.Place(HeaderInset, 2, subW, 30);

        int rightX = w;
        settingsBtn.Place(rightX - 76, 2, 76, 30); rightX -= 80;
        csvBtn.Place(rightX - 68, 2, 68, 30); rightX -= 72;
        refreshBtn.Place(rightX - 68, 2, 68, 30); rightX -= 72;
        autoBtn.Place(rightX - 48, 2, 48, 30); rightX -= 52;

        int barX = HeaderInset + subW + 10;
        int available = rightX - barX - 6;
        int rangeWidth = selectedRange == "view" ? 286 : 108;
        rangeSelect.Place(barX, 2, Math.Min(rangeWidth, available), 30);
        UpdateRangeLabel();
        int topY = h > 450 ? 56 : 40;
        if (selectedRange == "custom") {
            fromPicker.Place(0, topY, 118, 24);
            dateSep.Place(120, topY, 22, 24);
            toPicker.Place(144, topY, 118, 24);
            topY += 30;
        }

        metricTop = topY;
        int chipHeight = filters.Count == 0 ? 0 : 30;
        compact = h - topY - chipHeight < 350;
        // At the shortest sizes keep the total next to the ranking and both live panels in view.
        summaryOnly = h - topY - chipHeight < 246;
        splitY = topY + (summaryOnly ? 0 : compact ? 52 : h > 450 ? 92 : 78);
        int remaining = h - splitY - chipHeight;
        splitH = compact ? Math.Max(summaryOnly ? 66 : 76, Math.Min(112, remaining - 130))
                         : Math.Max(124, Math.Min(220, remaining * 39 / 100));
        int leftW = chartWidth = Math.Max(246, (w - 28) * (w < 670 ? 52 : 58) / 100);
        int rightX0 = leftW + 28;
        int rightW = Math.Max(180, w - rightX0);

        trendTitle.Place(0, splitY, Math.Max(120, leftW - 104), 22);
        LayoutTrend();

        budgetTitle.Place(rightX0, splitY, rightW, 22);
        int gutter = SystemInformation.VerticalScrollBarWidth;
        budgetClip.SetBounds(Ui.Px(rightX0), Ui.Px(splitY + 24), Ui.Px(rightW) - gutter, Ui.Px(splitH - 24));
        budgetBox.Size = new Size(budgetClip.Width + gutter, budgetClip.Height);
        budgetScroll.SetBounds(budgetClip.Right, budgetClip.Top, gutter, budgetClip.Height);

        // Row 4: Dimension tabs + chips + ranking table
        int rankY = splitY + splitH + (compact ? 6 : h > 450 ? 22 : 12);
        int dx = 0;
        for (int i = 0; i < dimBtns.Length; i++) {
            int bw = dimLabels[i].Length >= 3 ? 64 : 52;
            dimBtns[i].Place(dx, rankY, bw, 34);
            dx += bw + 2;
        }
        rankMeta.Place(dx + 8, rankY, Math.Max(60, w - dx - 8), 34);

        int gridTop = rankY + 38;
        if (filters.Count > 0) {
            int chipWidth = Math.Min(240, w / filters.Count - 8);
            foreach (Control chip in filterChips.Controls)
                chip.Width = Math.Min(Ui.Px(chipWidth), TextRenderer.MeasureText(chip.Text, chip.Font).Width + Ui.Px(18));
            filterChips.Visible = true;
            filterChips.Place(0, gridTop, w, 28);
            gridTop += chipHeight;
        } else {
            filterChips.Visible = false;
        }
        grid.Columns["share"].Visible = w >= 800;
        grid.Columns["bill"].Visible = w >= 660;
        grid.ColumnHeadersHeight = Ui.Px(summaryOnly ? 28 : 36);
        grid.Place(0, gridTop, w, Math.Max(0, h - gridTop));

        ResumeLayout();
        if (report != null) RenderBudgets(report.budgets);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        var g = e.Graphics;
        Ui.Canvas(g);
        int w = Ui.Dip(ClientSize.Width);
        if (w < 300 || chartWidth == 0) return;

        int topY = metricTop;
        int stripH = compact ? 44 : 66;
        int colW = w / 4;
        if (!summaryOnly) {
            var sum = (report != null && report.summary != null) ? report.summary : new MeterSummary();
            long t = sum.proxyTotal;
            string dPct = t > 0 ? "占代理 " + (100.0 * sum.proxyD / t).ToString("0.0") + "%" : "—";
            string uPct = t > 0 ? "占代理 " + (100.0 * sum.proxyU / t).ToString("0.0") + "%" : "—";
            string speedStr = "↓" + Theme.FormatSpeed(liveDownSpeed) + "  ↑" + Theme.FormatSpeed(liveUpSpeed);
            long diff = sum.billTotal - t;
            string rateStr = Math.Abs(diff) < 1024 ? "未标倍率按 1× 估算" : (diff > 0 ? "倍率增加 " : "倍率节省 ") + Theme.FormatBytes(Math.Abs(diff));

            DrawMetric(g, new Rectangle(0, topY, colW - 10, stripH), "代理总流量", Theme.FormatBytes(t), speedStr, Theme.Clay);
            DrawMetric(g, new Rectangle(colW + 14, topY, colW - 20, stripH), "下载", Theme.FormatBytes(sum.proxyD), dPct, Theme.DownloadText);
            DrawMetric(g, new Rectangle(colW * 2 + 14, topY, colW - 20, stripH), "上传", Theme.FormatBytes(sum.proxyU), uPct, Theme.UploadText);
            DrawMetric(g, new Rectangle(colW * 3 + 14, topY, w - colW * 3 - 14, stripH), "倍率估算", Theme.FormatBytes(sum.billTotal), rateStr, Theme.Ink);

        }
        int leftW = chartWidth;

        int legY = splitY + 3;
        using (var db = new SolidBrush(Theme.DownloadBar))
        using (var ub = new SolidBrush(Theme.UploadBar)) {
            g.FillEllipse(db, leftW - 96, legY + 4, 9, 9);
            Ui.Caption(g, "下载", Theme.Tiny, new Rectangle(leftW - 83, legY, 34, 18), Theme.Ink);
            g.FillEllipse(ub, leftW - 48, legY + 4, 9, 9);
            Ui.Caption(g, "上传", Theme.Tiny, new Rectangle(leftW - 35, legY, 34, 18), Theme.Ink);
        }

        g.SmoothingMode = SmoothingMode.None;
        using (var pen = new Pen(Theme.Line, 1f / Ui.Scale)) {
            if (!summaryOnly) {
                for (int i = 1; i < 4; i++) {
                    g.DrawLine(pen, colW * i, topY + 8, colW * i, topY + stripH - 8);
                }
                // Bottom hairline under metric strip
                int divider = (topY + stripH + splitY) / 2;
                g.DrawLine(pen, 0, divider, w, divider);
            }
            // Vertical hairline between trend chart and subscription budgets
            g.DrawLine(pen, leftW + 14, splitY + 4, leftW + 14, splitY + splitH - 4);
            // Bottom hairline under split section
            int ruleY = splitY + splitH + (compact ? 3 : Ui.Dip(Height) > 450 ? 11 : 6);
            g.DrawLine(pen, 0, ruleY, w, ruleY);
        }
    }

    void DrawMetric(Graphics g, Rectangle r, string title, string value, string sub, Color valColor) {
        Ui.Caption(g, title, Theme.Tiny, new Rectangle(r.X, r.Y + 2, r.Width, 16), Theme.Quiet);
        Ui.Caption(g, value, compact || r.Width < 145 ? Theme.Em : Theme.Metric, new Rectangle(r.X, r.Y + 19, r.Width, compact ? 23 : 28), valColor);
        if (compact) return;
        Ui.Caption(g, sub, Theme.Tiny, new Rectangle(r.X, r.Y + 48, r.Width, 16), Theme.Quiet);
    }

    protected override void Dispose(bool disposing) {
        if (disposing) { autoTimer.Dispose(); rangeTimer.Dispose(); }
        base.Dispose(disposing);
    }
}
