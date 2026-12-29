using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

// 只负责呈现套餐、额度和预测。计费口径及截止日期由 src/meter_alerts.js 计算。
internal sealed partial class TrafficPanel {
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
        int scroll = Math.Max(savedBudgetScroll, -budgetBox.AutoScrollPosition.Y);
        savedBudgetScroll = 0;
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
}
