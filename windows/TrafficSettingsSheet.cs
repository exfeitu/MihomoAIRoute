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
    public bool alertsEnabled = true;
    public int cooldownMinutes = 30;
    public int[] quotaThresholds = new[] { 80, 90, 95 };
    public int appBurstMB = 500;
    public int appBurstMinutes = 10;
    public int uploadSpikeMB = 200;
    public int uploadSpikeMinutes = 10;
    public bool darkMode = false;
    public bool autoRefresh = true;
    public Dictionary<string, MeterSubSetting> subscriptions = new Dictionary<string, MeterSubSetting>();
}

internal sealed class TrafficSettingsSheet : Sheet {
    readonly TextBox retentionBox = new TextBox(), cooldownBox = new TextBox(), thresholdsBox = new TextBox();
    readonly TextBox appBurstBox = new TextBox(), appWinBox = new TextBox();
    readonly TextBox uploadSpikeBox = new TextBox(), uploadWinBox = new TextBox();
    readonly ComboBox subCombo = new ComboBox();
    readonly TextBox subBudgetBox = new TextBox(), subResetBox = new TextBox();
    readonly PaperButton alertsToggle;
    readonly MeterSettings working;
    string currentSub = "";

    internal MeterSettings Result { get { return working; } }

    internal TrafficSettingsSheet(MeterSettings current, string[] knownSubs) : base("流量统计与提醒设置", 560, "保存", true) {
        working = Clone(current);
        ClientSize = new Size(520, 560);
        confirm.SetBounds(390, 496, 104, 38);
        if (CancelButton is Control) ((Control)CancelButton).SetBounds(298, 496, 82, 38);

        int y = 66;
        alertsToggle = new PaperButton(this, "开启 Windows 异常与额度提醒", "outline", "", () => {
            alertsToggle.Active = !alertsToggle.Active;
            working.alertsEnabled = alertsToggle.Active;
        });
        alertsToggle.AccessibleRole = AccessibleRole.CheckButton;
        alertsToggle.Active = working.alertsEnabled;
        alertsToggle.SetBounds(inset, y, 468, 40);

        y += 52;
        RowInput("数据保留天数 (7-3650)", retentionBox, working.retentionDays.ToString(), y, 110);
        y += 40;
        RowInput("提醒冷却时间 (分钟)", cooldownBox, working.cooldownMinutes.ToString(), y, 110);
        y += 40;
        RowInput("额度提醒阈值 (%, 逗号分隔)", thresholdsBox,
            working.quotaThresholds != null ? string.Join(",", working.quotaThresholds) : "80,90,95", y, 150);
        y += 40;
        RowPair("单应用突增提醒 (MiB / 分钟)", appBurstBox, working.appBurstMB.ToString(), appWinBox, working.appBurstMinutes.ToString(), y);
        y += 40;
        RowPair("异常上传提醒 (MiB / 分钟)", uploadSpikeBox, working.uploadSpikeMB.ToString(), uploadWinBox, working.uploadSpikeMinutes.ToString(), y);

        y += 48;
        Theme.Label(this, "订阅月度预算与重置日（留空则自动读取服务商信息）", Theme.Medium, Theme.Ink).SetBounds(inset, y, 468, 24);
        y += 30;
        Theme.Label(this, "选择订阅", Theme.Small, Theme.Quiet).SetBounds(inset, y, 120, 30);
        subCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        subCombo.Font = Theme.Body;
        subCombo.BackColor = Theme.Surface;
        subCombo.ForeColor = Theme.Ink;
        subCombo.SetBounds(170, y, 324, 28);
        Controls.Add(subCombo);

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
        foreach (var s in subList) subCombo.Items.Add(s);

        y += 40;
        RowInput("月度预算 (GiB)", subBudgetBox, "", y, 120);
        y += 40;
        RowInput("每月重置日 (1-31)", subResetBox, "", y, 120);

        subCombo.SelectedIndexChanged += (s, e) => {
            SaveCurrentSub();
            currentSub = subCombo.SelectedItem as string ?? "";
            LoadCurrentSub();
        };
        if (subCombo.Items.Count > 0) {
            subCombo.SelectedIndex = 0;
        } else {
            subCombo.Enabled = subBudgetBox.Enabled = subResetBox.Enabled = false;
        }

        y += 42;
        Theme.Label(this, "提示：提醒默认仅发送 Windows 通知，不会自动阻断网络或切换节点。", Theme.Tiny, Theme.Quiet).SetBounds(inset, y, 468, 24);

        confirm.DialogResult = DialogResult.None;
        confirm.Click += (s, e) => SaveAndClose();
    }

    static MeterSettings Clone(MeterSettings src) {
        var c = new MeterSettings();
        if (src == null) return c;
        c.retentionDays = src.retentionDays;
        c.alertsEnabled = src.alertsEnabled;
        c.cooldownMinutes = src.cooldownMinutes;
        c.quotaThresholds = src.quotaThresholds != null ? (int[])src.quotaThresholds.Clone() : new[] { 80, 90, 95 };
        c.appBurstMB = src.appBurstMB;
        c.appBurstMinutes = src.appBurstMinutes;
        c.uploadSpikeMB = src.uploadSpikeMB;
        c.uploadSpikeMinutes = src.uploadSpikeMinutes;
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
        Theme.Label(this, label, Theme.Small, Theme.Quiet).SetBounds(inset, y, 300, 30);
        MakeBox(box, 520 - inset - boxWidth, y, boxWidth, initial);
    }

    void RowPair(string label, TextBox box1, string val1, TextBox box2, string val2, int y) {
        Theme.Label(this, label, Theme.Small, Theme.Quiet).SetBounds(inset, y, 270, 30);
        MakeBox(box1, 314, y, 84, val1);
        var sep = Theme.Label(this, "/", Theme.Small, Theme.Quiet);
        sep.TextAlign = ContentAlignment.MiddleCenter;
        sep.SetBounds(400, y, 16, 30);
        MakeBox(box2, 418, y, 76, val2);
    }

    void MakeBox(TextBox box, int x, int y, int width, string initial) {
        var panel = new Panel { BackColor = Theme.Paper };
        Controls.Add(panel);
        panel.SetBounds(x, y, width, 32);
        panel.Paint += (s, e) => {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Theme.Box(e.Graphics, panel.ClientRectangle, 6, Theme.Surface, box.Focused ? Theme.Clay : Theme.Line);
        };
        panel.Controls.Add(box);
        box.SetBounds(8, 6, width - 16, 20);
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
        if (int.TryParse(cooldownBox.Text.Trim(), out n)) working.cooldownMinutes = Math.Max(1, Math.Min(1440, n));
        if (int.TryParse(appBurstBox.Text.Trim(), out n)) working.appBurstMB = Math.Max(0, n);
        if (int.TryParse(appWinBox.Text.Trim(), out n)) working.appBurstMinutes = Math.Max(1, Math.Min(120, n));
        if (int.TryParse(uploadSpikeBox.Text.Trim(), out n)) working.uploadSpikeMB = Math.Max(0, n);
        if (int.TryParse(uploadWinBox.Text.Trim(), out n)) working.uploadSpikeMinutes = Math.Max(1, Math.Min(120, n));

        var ths = new List<int>();
        foreach (var part in thresholdsBox.Text.Split(new[] { ',', '，', ' ' }, StringSplitOptions.RemoveEmptyEntries)) {
            if (int.TryParse(part.Trim(), out n) && n > 0 && n <= 100 && !ths.Contains(n)) ths.Add(n);
        }
        ths.Sort();
        if (ths.Count > 0) working.quotaThresholds = ths.ToArray();
        DialogResult = DialogResult.OK;
        Close();
    }
}
