using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

// 流量页的交互入口。筛选或缩放 → RequestQuery → 后台查询 → ApplyReport。
// 布局与预算区分别在 TrafficPanel.Layout.cs 和 TrafficPanel.Budgets.cs。
internal sealed partial class TrafficPanel : Panel {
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
            else rangeTimer.Stop();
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
        // 排行榜可能有数千个域名。虚拟模式只格式化实际显示的单元格。
        grid.VirtualMode = true;
        grid.CellValueNeeded += RankingValue;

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

    void RankingValue(object sender, DataGridViewCellValueEventArgs e) {
        var list = report == null ? null : report.rankings;
        if (list == null || e.RowIndex < 0 || e.RowIndex >= list.Length) return;
        var it = list[e.RowIndex];
        switch (e.ColumnIndex) {
            case 0: e.Value = (e.RowIndex + 1).ToString(); break;
            case 1:
                e.Value = selectedDim == "node" && it.mult > 0 && Math.Abs(it.mult - 1.0) > 0.001
                    ? it.name + "  [" + it.mult.ToString("0.##") + "×]" : it.name;
                break;
            case 2: e.Value = Theme.FormatBytes(it.total); break;
            case 3: e.Value = Theme.FormatBytes(it.d); break;
            case 4: e.Value = Theme.FormatBytes(it.u); break;
            case 5: e.Value = Theme.FormatBytes(it.bill); break;
            case 6: e.Value = (it.share * 100).ToString("0.0") + "%"; break;
        }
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

    // 界面按本地时间显示，查询用 Unix 秒。起点包含在内，终点留给下一个区间，避免边界流量重复。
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

    // 收到托盘后只保留查询条件和位置。重新显示时由 VisibleChanged 重新查询。
    int savedBudgetScroll;
    internal void ReleaseReport() {
        autoTimer.Stop();
        rangeTimer.Stop();
        if (report == null) return;
        report = null;
        hoverRow = -1;
        grid.ReleaseRows();
        savedBudgetScroll = -budgetBox.AutoScrollPosition.Y;
        budgetBox.SuspendLayout();
        while (budgetBox.Controls.Count > 0) budgetBox.Controls[0].Dispose();
        budgetBox.ResumeLayout();
        SyncBudgetScroll();
        chart.ClearBins();
        rankMeta.Text = trendTotals = trendPeak = trendFooter.Text = "";
    }

    // 自动刷新时按记录标识恢复滚动位置和选中项，不能假设同一行号仍对应同一应用。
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
        var keys = Array.ConvertAll(list, it => String.IsNullOrEmpty(it.raw) ? it.name : it.raw);
        grid.ReplaceRows(keys, resetRanking, () => grid.RowCount = list.Length);
        resetRanking = false;
        Invalidate();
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

    protected override void Dispose(bool disposing) {
        if (disposing) { autoTimer.Dispose(); rangeTimer.Dispose(); }
        base.Dispose(disposing);
    }
}
