using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// 统一安排工具栏、趋势图、预算区和排行榜的空间。这里只处理布局与绘制。
internal sealed partial class TrafficPanel {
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
}
