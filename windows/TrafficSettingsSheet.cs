using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

internal sealed class MeterSubSetting {
    public double? budgetGB;
    public int? resetDay;
}

internal sealed class MeterSettings {
    public int retentionDays = 90;
    public bool alertsEnabled = false;
    public bool darkMode = false;
    public bool autoRefresh = true;
    public Dictionary<string, MeterSubSetting> subscriptions = new Dictionary<string, MeterSubSetting>();
}

internal sealed class TrafficSettingsSheet : Sheet {
    readonly TextBox retentionBox = new TextBox();
    readonly PaperSelect subSelect;
    readonly TextBox subBudgetBox = new TextBox(), subResetBox = new TextBox();
    readonly MeterSettings working;
    string currentSub = "";

    internal MeterSettings Result { get { return working; } }

    internal TrafficSettingsSheet(MeterSettings current, string[] knownSubs) : base("流量统计与预算设置", 360, "保存", true) {
        working = Clone(current);
        ClientSize = new Size(500, 360);
        confirm.SetBounds(370, 296, 104, 38);
        if (CancelButton is Control) ((Control)CancelButton).SetBounds(278, 296, 82, 38);

        int y = 68;
        RowInput("数据保留天数 (7-3650)", retentionBox, working.retentionDays.ToString(), y, 120);

        y += 50;
        Theme.Label(this, "订阅月度预算与重置日（留空则自动读取服务商信息）", Theme.Medium, Theme.Ink).SetBounds(inset, y, 448, 24);
        y += 32;
        Theme.Label(this, "选择订阅", Theme.Small, Theme.Quiet).SetBounds(inset, y, 120, 32);
        subSelect = new PaperSelect(this, "暂无订阅");
        subSelect.SetBounds(160, y, 314, 32);

        var subList = new List<string>();
        if (knownSubs != null) {
            foreach (var s in knownSubs) {
                if (!string.IsNullOrEmpty(s) && !subList.Contains(s)) subList.Add(s);
            }
        }
        if (working.subscriptions != null) {
            foreach (var k in working.subscriptions.Keys) {
                if (!string.IsNullOrEmpty(k) && !subList.Contains(k)) subList.Add(k);
            }
        }

        y += 44;
        RowInput("月度预算 (GiB)", subBudgetBox, "", y, 120);
        y += 42;
        RowInput("每月重置日 (1-31)", subResetBox, "", y, 120);

        subSelect.SelectionChanged = val => {
            SaveCurrentSub();
            currentSub = val ?? "";
            LoadCurrentSub();
        };
        if (subList.Count > 0) {
            subSelect.SetItems(subList, subList[0]);
            currentSub = subList[0];
            LoadCurrentSub();
        } else {
            subSelect.Enabled = subBudgetBox.Enabled = subResetBox.Enabled = false;
        }

        confirm.DialogResult = DialogResult.None;
        confirm.Click += (s, e) => SaveAndClose();
    }

    static MeterSettings Clone(MeterSettings src) {
        var c = new MeterSettings();
        if (src == null) return c;
        c.retentionDays = src.retentionDays;
        c.alertsEnabled = false;
        c.darkMode = src.darkMode;
        c.autoRefresh = src.autoRefresh;
        c.subscriptions = new Dictionary<string, MeterSubSetting>();
        if (src.subscriptions != null) {
            foreach (var kv in src.subscriptions) {
                c.subscriptions[kv.Key] = new MeterSubSetting {
                    budgetGB = kv.Value != null ? kv.Value.budgetGB : null,
                    resetDay = kv.Value != null ? kv.Value.resetDay : null
                };
            }
        }
        return c;
    }

    void RowInput(string label, TextBox box, string initial, int y, int boxWidth) {
        Theme.Label(this, label, Theme.Small, Theme.Quiet).SetBounds(inset, y, 280, 32);
        MakeBox(box, 500 - inset - boxWidth, y, boxWidth, initial);
    }

    void MakeBox(TextBox box, int x, int y, int width, string initial) {
        var panel = new Panel { BackColor = Theme.Paper };
        Controls.Add(panel);
        panel.SetBounds(x, y, width, 32);
        panel.Paint += (s, e) => {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Theme.Box(e.Graphics, panel.ClientRectangle, 8, Theme.Surface, box.Focused ? Theme.Clay : Theme.Line);
        };
        panel.Controls.Add(box);
        box.SetBounds(10, 6, width - 20, 20);
        box.BorderStyle = BorderStyle.None;
        box.BackColor = Theme.Surface;
        box.ForeColor = Theme.Ink;
        box.Font = Theme.NumberSmall;
        box.Text = initial ?? "";
        box.GotFocus += (s, e) => panel.Invalidate();
        box.LostFocus += (s, e) => panel.Invalidate();
    }

    void LoadCurrentSub() {
        MeterSubSetting cfg;
        if (!string.IsNullOrEmpty(currentSub) && working.subscriptions != null && working.subscriptions.TryGetValue(currentSub, out cfg) && cfg != null) {
            subBudgetBox.Text = cfg.budgetGB.HasValue ? cfg.budgetGB.Value.ToString("0.##") : "";
            subResetBox.Text = cfg.resetDay.HasValue ? cfg.resetDay.Value.ToString() : "";
        } else {
            subBudgetBox.Text = "";
            subResetBox.Text = "";
        }
    }

    void SaveCurrentSub() {
        if (string.IsNullOrEmpty(currentSub)) return;
        double b;
        int r;
        double? budget = double.TryParse(subBudgetBox.Text.Trim(), out b) && b > 0 ? (double?)b : null;
        int? reset = int.TryParse(subResetBox.Text.Trim(), out r) && r >= 1 && r <= 31 ? (int?)r : null;
        if (budget.HasValue || reset.HasValue) {
            working.subscriptions[currentSub] = new MeterSubSetting { budgetGB = budget, resetDay = reset };
        } else {
            working.subscriptions.Remove(currentSub);
        }
    }

    void SaveAndClose() {
        SaveCurrentSub();
        int n;
        if (int.TryParse(retentionBox.Text.Trim(), out n)) working.retentionDays = Math.Max(7, Math.Min(3650, n));
        working.alertsEnabled = false;
        DialogResult = DialogResult.OK;
        Close();
    }
}
