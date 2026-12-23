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
    public string name, expireDate, exhaustDate;
    public bool active;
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

internal sealed class TrafficChart : Control {
    MeterTrendBin[] bins = new MeterTrendBin[0];
    int hoverIndex = -1;
    readonly ToolTip tip = new ToolTip();
    int lastTipIndex = -1;

    internal TrafficChart() {
        DoubleBuffered = true;
        ResizeRedraw = true;
    }

    internal void SetBins(MeterTrendBin[] data) {
        bins = data ?? new MeterTrendBin[0];
        hoverIndex = -1;
        lastTipIndex = -1;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        if (bins.Length == 0 || Width <= 8) return;
        int idx = (int)((double)(e.X - 4) / (Width - 8) * bins.Length);
        if (idx < 0 || idx >= bins.Length) idx = -1;
        if (idx != hoverIndex) {
            hoverIndex = idx;
            Invalidate();
        }
        if (idx >= 0 && idx != lastTipIndex) {
            lastTipIndex = idx;
            var b = bins[idx];
            tip.Show(b.label + "  ↓ " + Theme.FormatBytes(b.d) + "  ↑ " + Theme.FormatBytes(b.u), this, e.X + 12, Math.Max(4, e.Y - 24), 4000);
        } else if (idx < 0 && lastTipIndex >= 0) {
            lastTipIndex = -1;
            tip.Hide(this);
        }
    }

    protected override void OnMouseLeave(EventArgs e) {
        base.OnMouseLeave(e);
        hoverIndex = -1;
        lastTipIndex = -1;
        tip.Hide(this);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.Clear(Theme.Surface);
        int chartH = Math.Max(20, Height - 20);
        int w = Width - 8;
        if (w <= 4) return;

        using (var gridPen = new Pen(Theme.Line) { DashStyle = DashStyle.Dot }) {
            for (int i = 0; i <= 3; i++) {
                int y = 4 + (chartH - 6) * i / 3;
                g.DrawLine(gridPen, 4, y, Width - 4, y);
            }
        }

        if (bins.Length == 0) {
            TextRenderer.DrawText(g, "暂无趋势数据", Theme.Small, new Rectangle(0, 0, Width, chartH), Theme.Quiet,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }

        long max = 1;
        for (int i = 0; i < bins.Length; i++) {
            long tot = bins[i].d + bins[i].u;
            if (tot > max) max = tot;
        }

        float slotW = (float)w / bins.Length;
        float barW = Math.Max(2f, Math.Min(26f, slotW * 0.72f));
        using (var downBrush = new SolidBrush(Theme.Green))
        using (var upBrush = new SolidBrush(Theme.Blue))
        using (var hoverBrush = new SolidBrush(Theme.Sand)) {
            for (int i = 0; i < bins.Length; i++) {
                float sx = 4 + i * slotW;
                if (i == hoverIndex) {
                    g.FillRectangle(hoverBrush, sx, 2, slotW, chartH - 2);
                }
                var b = bins[i];
                float bx = sx + (slotW - barW) / 2f;
                int avail = chartH - 8;
                float dH = (float)b.d / max * avail;
                float uH = (float)b.u / max * avail;
                if (b.d > 0 && dH < 1.5f) dH = 1.5f;
                if (b.u > 0 && uH < 1.5f) uH = 1.5f;
                float baseY = chartH - 2;
                if (dH > 0) g.FillRectangle(downBrush, bx, baseY - dH, barW, dH);
                if (uH > 0) g.FillRectangle(upBrush, bx, baseY - dH - uH, barW, uH);
            }
        }

        // Axis labels: start, middle, end
        int mid = bins.Length / 2;
        TextRenderer.DrawText(g, bins[0].label, Theme.Tiny, new Rectangle(4, chartH + 2, 70, 16), Theme.Quiet, TextFormatFlags.Left);
        if (bins.Length > 2) {
            TextRenderer.DrawText(g, bins[mid].label, Theme.Tiny, new Rectangle(Width / 2 - 35, chartH + 2, 70, 16), Theme.Quiet, TextFormatFlags.HorizontalCenter);
        }
        if (bins.Length > 1) {
            TextRenderer.DrawText(g, bins[bins.Length - 1].label, Theme.Tiny, new Rectangle(Width - 74, chartH + 2, 70, 16), Theme.Quiet, TextFormatFlags.Right);
        }
    }

    protected override void Dispose(bool disposing) {
        if (disposing) tip.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class TrafficPanel : Panel {
    readonly ComboBox subCombo = new ComboBox();
    readonly DateTimePicker fromPicker = new DateTimePicker(), toPicker = new DateTimePicker();
    readonly Label dateSep;
    readonly PaperButton[] rangeBtns;
    readonly PaperButton themeBtn, autoBtn, refreshBtn, csvBtn, settingsBtn;
    readonly PaperButton[] dimBtns;
    readonly FlowLayoutPanel filterChips = new FlowLayoutPanel();
    readonly Label rankMeta, trendTitle, trendFooter, budgetTitle;
    readonly TrafficChart chart = new TrafficChart();
    readonly Panel budgetBox = new Panel();
    readonly DataGridView grid = new DataGridView();
    readonly Timer autoTimer = new Timer();

    readonly string[] rangeKeys = { "hour", "today", "yesterday", "week", "month", "this_month", "custom" };
    readonly string[] rangeLabels = { "近1小时", "今天", "昨天", "近7天", "近30天", "本月", "自定义" };
    readonly string[] dimKeys = { "app", "host", "node", "sub", "grp" };
    readonly string[] dimLabels = { "应用", "域名", "节点", "订阅", "策略组" };

    string selectedRange = "today";
    string selectedDim = "app";
    string selectedSub = "";
    string sortBy = "total";
    string sortDir = "desc";
    readonly Dictionary<string, string> filters = new Dictionary<string, string>();
    bool suppressSubChange;
    bool autoRefresh = true;
    int hoverRow = -1;

    MeterReport report;
    long liveDownSpeed, liveUpSpeed;

    internal Action<Dictionary<string, object>> OnQuery;
    internal Action<string, Dictionary<string, object>> OnExportCsv;
    internal Action OnOpenSettings;
    internal Action<bool> OnToggleTheme;
    internal Action<bool> OnToggleAutoRefresh;

    internal TrafficPanel(Control host) {
        DoubleBuffered = true;
        BackColor = Theme.Paper;
        ForeColor = Theme.Ink;
        host.Controls.Add(this);

        subCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        subCombo.Font = Theme.Small;
        subCombo.Items.Add("全部订阅");
        subCombo.SelectedIndex = 0;
        subCombo.SelectedIndexChanged += (s, e) => {
            if (suppressSubChange) return;
            selectedSub = subCombo.SelectedIndex <= 0 ? "" : (subCombo.SelectedItem as string ?? "");
            filters.Clear();
            RequestQuery();
        };
        Controls.Add(subCombo);

        rangeBtns = new PaperButton[rangeKeys.Length];
        for (int i = 0; i < rangeKeys.Length; i++) {
            string rk = rangeKeys[i];
            var btn = new PaperButton(this, rangeLabels[i], "outline", "", () => SelectRange(rk));
            btn.Font = Theme.Small;
            btn.Active = rk == selectedRange;
            rangeBtns[i] = btn;
        }

        fromPicker.Format = DateTimePickerFormat.Short;
        toPicker.Format = DateTimePickerFormat.Short;
        fromPicker.Font = Theme.Small;
        toPicker.Font = Theme.Small;
        fromPicker.Value = DateTime.Today;
        toPicker.Value = DateTime.Today;
        fromPicker.Visible = toPicker.Visible = false;
        fromPicker.ValueChanged += (s, e) => { if (selectedRange == "custom") RequestQuery(); };
        toPicker.ValueChanged += (s, e) => { if (selectedRange == "custom") RequestQuery(); };
        Controls.Add(fromPicker);
        Controls.Add(toPicker);
        dateSep = Theme.Label(this, "至", Theme.Small, Theme.Quiet);
        dateSep.TextAlign = ContentAlignment.MiddleCenter;
        dateSep.Visible = false;

        themeBtn = new PaperButton(this, "深色", "outline", "moon", () => {
            if (OnToggleTheme != null) OnToggleTheme(!Theme.Dark);
        });
        themeBtn.Font = Theme.Small;
        autoBtn = new PaperButton(this, "自动", "outline", "", () => {
            autoRefresh = !autoRefresh;
            autoBtn.Active = autoRefresh;
            autoTimer.Enabled = autoRefresh && Visible;
            if (OnToggleAutoRefresh != null) OnToggleAutoRefresh(autoRefresh);
        });
        autoBtn.Font = Theme.Small;
        autoBtn.Active = true;
        refreshBtn = new PaperButton(this, "刷新", "outline", "", RequestQuery);
        refreshBtn.Font = Theme.Small;
        csvBtn = new PaperButton(this, "导出CSV", "outline", "", ExportCsvClick);
        csvBtn.Font = Theme.Small;
        settingsBtn = new PaperButton(this, "提醒/预算", "outline", "", () => {
            if (OnOpenSettings != null) OnOpenSettings();
        });
        settingsBtn.Font = Theme.Small;

        trendTitle = Theme.Label(this, "代理流量趋势", Theme.Medium, Theme.Ink);
        trendFooter = Theme.Label(this, "直连(不计入): —  ·  未归属: —", Theme.Tiny, Theme.Quiet);
        Controls.Add(chart);

        budgetTitle = Theme.Label(this, "订阅预算与预测", Theme.Medium, Theme.Ink);
        budgetBox.AutoScroll = true;
        budgetBox.BackColor = Theme.Surface;
        Controls.Add(budgetBox);

        dimBtns = new PaperButton[dimKeys.Length];
        for (int i = 0; i < dimKeys.Length; i++) {
            string dk = dimKeys[i];
            var btn = new PaperButton(this, dimLabels[i], "tab", "", () => {
                selectedDim = dk;
                UpdateDimButtons();
                RequestQuery();
            });
            btn.Font = Theme.Small;
            btn.Active = dk == selectedDim;
            dimBtns[i] = btn;
        }
        rankMeta = Theme.Label(this, "", Theme.Small, Theme.Quiet);
        rankMeta.TextAlign = ContentAlignment.MiddleRight;

        filterChips.AutoScroll = false;
        filterChips.WrapContents = true;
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
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersHeight = 32;
        grid.RowHeadersVisible = false;
        grid.RowTemplate.Height = 34;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = false;
        grid.AllowUserToResizeRows = grid.AllowUserToResizeColumns = grid.AllowUserToAddRows = grid.AllowUserToDeleteRows = false;
        grid.EnableHeadersVisualStyles = false;
        grid.ScrollBars = ScrollBars.Vertical;
        typeof(DataGridView).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(grid, true, null);

        AddCol("rank", "#", 42, true, DataGridViewContentAlignment.MiddleCenter);
        AddCol("name", "应用", 220, false, DataGridViewContentAlignment.MiddleLeft);
        AddCol("total", "总流量 ↓", 110, true, DataGridViewContentAlignment.MiddleRight);
        AddCol("d", "下载", 105, true, DataGridViewContentAlignment.MiddleRight);
        AddCol("u", "上传", 105, true, DataGridViewContentAlignment.MiddleRight);
        AddCol("bill", "倍率估算", 110, true, DataGridViewContentAlignment.MiddleRight);
        AddCol("share", "占比", 130, true, DataGridViewContentAlignment.MiddleRight);

        grid.Columns[1].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        grid.ColumnHeaderMouseClick += (s, e) => {
            string[] map = { "", "name", "total", "d", "u", "bill", "total" };
            if (e.ColumnIndex < 1 || e.ColumnIndex >= map.Length) return;
            string colKey = map[e.ColumnIndex];
            if (sortBy == colKey) sortDir = sortDir == "desc" ? "asc" : "desc";
            else { sortBy = colKey; sortDir = colKey == "name" ? "asc" : "desc"; }
            UpdateSortHeaders();
            RequestQuery();
        };
        grid.CellClick += (s, e) => {
            if (e.RowIndex < 0 || report == null || report.rankings == null || e.RowIndex >= report.rankings.Length) return;
            var item = report.rankings[e.RowIndex];
            string val = string.IsNullOrEmpty(item.raw) ? item.name : item.raw;
            filters[selectedDim] = val;
            // Smart drill-down: app -> host, node -> app (reverse lookup!), host -> app, grp -> app, sub -> app
            string nextDim = selectedDim == "app" ? "host" : "app";
            if (filters.ContainsKey(nextDim)) {
                foreach (var dk in dimKeys) {
                    if (!filters.ContainsKey(dk)) { nextDim = dk; break; }
                }
            }
            selectedDim = nextDim;
            UpdateDimButtons();
            RebuildFilterChips();
            RequestQuery();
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
            else if (e.ColumnIndex == 3) e.CellStyle.ForeColor = Theme.Green;
            else if (e.ColumnIndex == 4) e.CellStyle.ForeColor = Theme.Blue;
            else e.CellStyle.ForeColor = Theme.Ink;
        };
        grid.CellPainting += (s, e) => {
            if (e.RowIndex < 0 || e.ColumnIndex != 6 || report == null || report.rankings == null || e.RowIndex >= report.rankings.Length) return;
            e.PaintBackground(e.ClipBounds, true);
            var item = report.rankings[e.RowIndex];
            string pctText = (item.share * 100).ToString("0.0") + "%";
            var r = e.CellBounds;
            TextRenderer.DrawText(e.Graphics, pctText, Theme.NumberSmall, new Rectangle(r.Left + 4, r.Top, 56, r.Height), Theme.Ink,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            int barX = r.Left + 66, barW = Math.Max(20, r.Width - 76), barY = r.Top + (r.Height - 6) / 2;
            Theme.Box(e.Graphics, new Rectangle(barX, barY, barW, 6), 3, Theme.Sand, Theme.Sand);
            int fillW = Math.Max(item.share > 0 ? 3 : 0, (int)(barW * Math.Min(1.0, item.share)));
            if (fillW > 0) Theme.Box(e.Graphics, new Rectangle(barX, barY, fillW, 6), 3, Theme.Green, Theme.Green);
            e.Handled = true;
        };
    }

    void AddCol(string name, string header, int width, bool numeric, DataGridViewContentAlignment align) {
        var c = new DataGridViewTextBoxColumn {
            Name = name, HeaderText = header, Width = width,
            SortMode = DataGridViewColumnSortMode.NotSortable
        };
        if (numeric) c.DefaultCellStyle.Font = Theme.NumberSmall;
        c.DefaultCellStyle.Alignment = align;
        c.HeaderCell.Style.Alignment = align;
        grid.Columns.Add(c);
    }

    void SelectRange(string rk) {
        selectedRange = rk;
        for (int i = 0; i < rangeKeys.Length; i++) rangeBtns[i].Active = rangeKeys[i] == rk;
        bool custom = rk == "custom";
        fromPicker.Visible = toPicker.Visible = dateSep.Visible = custom;
        Arrange();
        RequestQuery();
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
        filterChips.Controls.Clear();
        foreach (var kv in filters) {
            string k = kv.Key;
            string label = dimLabels[Array.IndexOf(dimKeys, k)] + " · " + kv.Value + "  ×";
            var chip = new PaperButton(filterChips, label, "chip", "", () => {
                filters.Remove(k);
                RebuildFilterChips();
                RequestQuery();
            });
            chip.Font = Theme.Tiny;
            chip.AutoSize = false;
            int w = TextRenderer.MeasureText(label, Theme.Tiny).Width + 18;
            chip.Size = new Size(Math.Min(240, w), 24);
            chip.Margin = new Padding(0, 2, 6, 2);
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
        p["fromSec"] = new DateTimeOffset(start).ToUnixTimeSeconds();
        p["toSec"] = new DateTimeOffset(end).ToUnixTimeSeconds();
        p["sub"] = selectedSub;
        p["dim"] = selectedDim;
        p["sortBy"] = sortBy;
        p["sortDir"] = sortDir;
        p["filters"] = new Dictionary<string, string>(filters);
        return p;
    }

    internal void RequestQuery() {
        if (OnQuery != null) OnQuery(BuildQueryParams());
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
        Invalidate(new Rectangle(0, 42, Width, 78));
    }

    internal void SetAutoRefresh(bool enabled) {
        autoRefresh = enabled;
        autoBtn.Active = enabled;
        autoTimer.Enabled = enabled && Visible;
    }

    internal void ApplyReport(MeterReport data) {
        if (data == null) return;
        report = data;
        liveDownSpeed = data.downSpeed;
        liveUpSpeed = data.upSpeed;

        // Sync subscription dropdown
        var subNames = new List<string> { "全部订阅" };
        if (!string.IsNullOrEmpty(data.activeSub) && !subNames.Contains(data.activeSub)) subNames.Add(data.activeSub);
        if (data.budgets != null) {
            foreach (var b in data.budgets) if (!string.IsNullOrEmpty(b.name) && !subNames.Contains(b.name)) subNames.Add(b.name);
        }
        if (data.subscriptions != null) {
            foreach (var s in data.subscriptions) if (!string.IsNullOrEmpty(s) && !subNames.Contains(s)) subNames.Add(s);
        }
        bool changed = subCombo.Items.Count != subNames.Count;
        for (int i = 0; !changed && i < subNames.Count; i++) {
            if (!Equals(subCombo.Items[i], subNames[i])) changed = true;
        }
        if (changed) {
            suppressSubChange = true;
            subCombo.Items.Clear();
            foreach (var s in subNames) subCombo.Items.Add(s);
            int idx = string.IsNullOrEmpty(selectedSub) ? 0 : subNames.IndexOf(selectedSub);
            subCombo.SelectedIndex = idx >= 0 ? idx : 0;
            suppressSubChange = false;
        }

        // Update trend
        string stepName = data.step <= 300 ? "每 5 分钟" : data.step <= 3600 ? "每小时" : "每日";
        trendTitle.Text = "代理流量趋势 · " + stepName;
        chart.SetBins(data.trend);
        var sum = data.summary ?? new MeterSummary();
        long peakVal = 0;
        string peakLbl = "";
        if (data.trend != null) {
            foreach (var b in data.trend) {
                if (b.d + b.u > peakVal) { peakVal = b.d + b.u; peakLbl = b.label; }
            }
        }
        trendFooter.Text = "直连(不计入): " + Theme.FormatBytes(sum.directTotal) +
            "   ·   未归属: " + Theme.FormatBytes(sum.unassignedTotal) +
            (peakVal > 0 ? "   ·   峰值 " + peakLbl + ": " + Theme.FormatBytes(peakVal) : "");

        // Update budgets panel
        RenderBudgets(data.budgets);

        // Update ranking grid
        var list = data.rankings ?? new MeterRankItem[0];
        rankMeta.Text = list.Length + " 项 · 合计 " + Theme.FormatBytes(data.filteredTotal);
        grid.SuspendLayout();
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
        }
        grid.ClearSelection();
        grid.ResumeLayout();
        Invalidate();
    }

    void RenderBudgets(MeterBudget[] budgets) {
        budgetBox.SuspendLayout();
        budgetBox.Controls.Clear();
        if (budgets == null || budgets.Length == 0) {
            var empty = Theme.Label(budgetBox, "暂无订阅额度信息", Theme.Small, Theme.Quiet);
            empty.SetBounds(8, 12, Math.Max(120, budgetBox.ClientSize.Width - 16), 24);
            budgetBox.ResumeLayout();
            return;
        }
        int y = 4;
        int w = Math.Max(180, budgetBox.ClientSize.Width - 20);
        foreach (var b in budgets) {
            var item = b;
            var card = new Panel { BackColor = Theme.Surface, Cursor = Cursors.Hand };
            card.SetBounds(4, y, w, 62);
            card.Click += (s, e) => {
                selectedSub = selectedSub == item.name ? "" : item.name;
                int idx = string.IsNullOrEmpty(selectedSub) ? 0 : subCombo.Items.IndexOf(selectedSub);
                suppressSubChange = true;
                if (idx >= 0) subCombo.SelectedIndex = idx;
                suppressSubChange = false;
                filters.Clear();
                RebuildFilterChips();
                RequestQuery();
            };
            card.Paint += (s, e) => {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                bool sel = selectedSub == item.name;
                Theme.Box(g, new Rectangle(0, 0, card.Width, card.Height), 8, sel ? Theme.Warm : Theme.Paper, sel ? Theme.Clay : Theme.Line);
                string title = item.name + (item.active ? " · 当前" : "");
                string quotaStr = item.totalBytes > 0
                    ? (item.usedBytes / 1073741824.0).ToString("0.0") + " / " + (item.totalBytes / 1073741824.0).ToString("0.0") + " GiB (" + item.percent.ToString("0") + "%)"
                    : Theme.FormatBytes(item.usedBytes);
                TextRenderer.DrawText(g, title, Theme.Small, new Rectangle(8, 5, Math.Max(60, card.Width - 186), 18), item.active ? Theme.Clay : Theme.Ink, TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g, quotaStr, Theme.NumberSmall, new Rectangle(card.Width - 184, 5, 176, 18), Theme.Ink, TextFormatFlags.Right);

                int barW = card.Width - 16;
                Theme.Box(g, new Rectangle(8, 27, barW, 6), 3, Theme.Sand, Theme.Sand);
                if (item.totalBytes > 0) {
                    int fw = Math.Max(3, (int)(barW * Math.Min(1.0, item.percent / 100.0)));
                    Color barColor = item.percent >= 95 ? Theme.Red : item.percent >= 80 ? Theme.Amber : Theme.Green;
                    Theme.Box(g, new Rectangle(8, 27, fw, 6), 3, barColor, barColor);
                }

                string subLine = "日均 " + Theme.FormatBytes(item.dailyAvgBytes) +
                    " · 剩日均 " + Theme.FormatBytes(item.dailyAllowanceBytes);
                if (!string.IsNullOrEmpty(item.exhaustDate)) subLine += " · 耗尽 " + item.exhaustDate;
                else if (!string.IsNullOrEmpty(item.expireDate)) subLine += " · 到期 " + item.expireDate;
                TextRenderer.DrawText(g, subLine, Theme.Tiny, new Rectangle(8, 38, card.Width - 16, 18), Theme.Quiet, TextFormatFlags.EndEllipsis);
            };
            budgetBox.Controls.Add(card);
            y += 68;
        }
        budgetBox.ResumeLayout();
    }

    internal void ApplyTheme() {
        BackColor = Theme.Paper;
        ForeColor = Theme.Ink;
        subCombo.BackColor = Theme.Surface;
        subCombo.ForeColor = Theme.Ink;
        themeBtn.Text = Theme.Dark ? "浅色" : "深色";
        themeBtn.Glyph = Theme.Dark ? "sun" : "moon";
        trendTitle.ForeColor = Theme.Ink;
        trendFooter.ForeColor = Theme.Quiet;
        budgetTitle.ForeColor = Theme.Ink;
        rankMeta.ForeColor = Theme.Quiet;
        dateSep.ForeColor = Theme.Quiet;
        budgetBox.BackColor = Theme.Surface;
        filterChips.BackColor = Theme.Paper;

        grid.BackgroundColor = Theme.Paper;
        grid.GridColor = Theme.Line;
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

    void Arrange() {
        int w = ClientSize.Width, h = ClientSize.Height;
        if (w < 300 || h < 200) return;
        SuspendLayout();

        // Row 1: Controls bar (y = 4..34)
        int x = 0;
        int subW = Math.Min(150, Math.Max(96, w / 7));
        subCombo.SetBounds(x, 6, subW, 26);
        x += subW + 8;

        int rightX = w;
        settingsBtn.SetBounds(rightX - 78, 4, 78, 28); rightX -= 84;
        csvBtn.SetBounds(rightX - 68, 4, 68, 28); rightX -= 74;
        refreshBtn.SetBounds(rightX - 50, 4, 50, 28); rightX -= 56;
        autoBtn.SetBounds(rightX - 48, 4, 48, 28); rightX -= 54;
        themeBtn.SetBounds(rightX - 62, 4, 62, 28); rightX -= 68;

        for (int i = 0; i < rangeBtns.Length; i++) {
            int bw = rangeLabels[i].Length >= 3 ? 56 : 44;
            bool fits = x + bw <= rightX;
            rangeBtns[i].Visible = fits;
            if (fits) {
                rangeBtns[i].SetBounds(x, 4, bw, 28);
                x += bw + 4;
            }
        }

        int topY = 38;
        if (selectedRange == "custom") {
            fromPicker.SetBounds(0, topY, 118, 24);
            dateSep.SetBounds(120, topY, 22, 24);
            toPicker.SetBounds(144, topY, 118, 24);
            topY += 30;
        }

        // Row 2: KPI cards painted directly on panel: topY .. topY + 72
        int splitY = topY + 80;
        int splitH = Math.Max(128, Math.Min(172, (h - splitY) * 38 / 100));
        int leftW = Math.Max(260, (w - 12) * 60 / 100);
        int rightW = w - leftW - 12;

        trendTitle.SetBounds(12, splitY + 8, leftW - 24, 20);
        chart.SetBounds(10, splitY + 30, leftW - 20, splitH - 56);
        trendFooter.SetBounds(12, splitY + splitH - 22, leftW - 24, 18);

        budgetTitle.SetBounds(leftW + 24, splitY + 8, rightW - 24, 20);
        budgetBox.SetBounds(leftW + 18, splitY + 30, rightW - 12, splitH - 36);

        // Row 4: Dimension tabs + chips + ranking table
        int rankY = splitY + splitH + 8;
        int dx = 0;
        for (int i = 0; i < dimBtns.Length; i++) {
            int bw = dimLabels[i].Length >= 3 ? 64 : 52;
            dimBtns[i].SetBounds(dx, rankY, bw, 32);
            dx += bw + 2;
        }
        rankMeta.SetBounds(dx + 8, rankY, Math.Max(60, w - dx - 8), 32);

        int gridTop = rankY + 36;
        if (filters.Count > 0) {
            filterChips.Visible = true;
            filterChips.SetBounds(0, gridTop, w, 28);
            gridTop += 30;
        } else {
            filterChips.Visible = false;
        }
        grid.SetBounds(0, gridTop, w, Math.Max(80, h - gridTop));

        ResumeLayout();
        if (report != null) RenderBudgets(report.budgets);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = ClientSize.Width;
        if (w < 300) return;

        int topY = selectedRange == "custom" ? 68 : 38;
        int cardH = 72;
        int gap = 10;
        int cardW = (w - gap * 3) / 4;
        var sum = (report != null && report.summary != null) ? report.summary : new MeterSummary();
        long t = sum.proxyTotal;
        string dPct = t > 0 ? "占代理 " + (100.0 * sum.proxyD / t).ToString("0.0") + "%" : "—";
        string uPct = t > 0 ? "占代理 " + (100.0 * sum.proxyU / t).ToString("0.0") + "%" : "—";
        string speedStr = "↓ " + Theme.FormatSpeed(liveDownSpeed) + "   ↑ " + Theme.FormatSpeed(liveUpSpeed);
        long diff = sum.billTotal - t;
        string rateStr = Math.Abs(diff) < 1024 ? "未标倍率按 1× 估算" : (diff > 0 ? "倍率增加 " : "倍率节省 ") + Theme.FormatBytes(Math.Abs(diff));

        DrawKpi(g, new Rectangle(0, topY, cardW, cardH), "代理总流量", Theme.FormatBytes(t), speedStr, true, Color.White);
        DrawKpi(g, new Rectangle(cardW + gap, topY, cardW, cardH), "↓ 下载", Theme.FormatBytes(sum.proxyD), dPct, false, Theme.Green);
        DrawKpi(g, new Rectangle((cardW + gap) * 2, topY, cardW, cardH), "↑ 上传", Theme.FormatBytes(sum.proxyU), uPct, false, Theme.Blue);
        DrawKpi(g, new Rectangle((cardW + gap) * 3, topY, w - (cardW + gap) * 3, cardH), "按节点倍率估算", Theme.FormatBytes(sum.billTotal), rateStr, false, Theme.Ink);

        // Draw boxes around trend & budget panels
        int splitY = topY + 80;
        int splitH = Math.Max(128, Math.Min(172, (ClientSize.Height - splitY) * 38 / 100));
        int leftW = Math.Max(260, (w - 12) * 60 / 100);
        int rightW = w - leftW - 12;
        Theme.Box(g, new Rectangle(0, splitY, leftW, splitH), 10, Theme.Surface, Theme.Line);
        Theme.Box(g, new Rectangle(leftW + 12, splitY, rightW, splitH), 10, Theme.Surface, Theme.Line);
    }

    void DrawKpi(Graphics g, Rectangle r, string title, string value, string sub, bool highlight, Color valColor) {
        Color bg = highlight ? Theme.CardDark : Theme.Surface;
        Color edge = highlight ? Theme.CardDark : Theme.Line;
        Color titleColor = highlight ? Theme.CardDarkSub : Theme.Quiet;
        Color subColor = highlight ? Theme.CardDarkSub : Theme.Quiet;
        Theme.Box(g, r, 10, bg, edge);
        TextRenderer.DrawText(g, title, Theme.Tiny, new Rectangle(r.X + 12, r.Y + 7, r.Width - 20, 16), titleColor, TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, value, Theme.Metric, new Rectangle(r.X + 12, r.Y + 23, r.Width - 20, 28), valColor, TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, sub, Theme.Tiny, new Rectangle(r.X + 12, r.Y + 51, r.Width - 20, 16), subColor, TextFormatFlags.EndEllipsis);
    }

    protected override void Dispose(bool disposing) {
        if (disposing) autoTimer.Dispose();
        base.Dispose(disposing);
    }
}
