using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

internal sealed class MeterSubSetting {
    public double? budgetGB;
    public int? resetDay;
    public string billingMode;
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
    const string Auto = "自动识别", Monthly = "按月重置", Usage = "按量计费";
    readonly PaperSelect subSelect, modeSelect;
    readonly Label resetLabel, hint;
    readonly TextBox subBudgetBox = new TextBox(), subResetBox = new TextBox();
    readonly MeterSettings working;
    string currentSub = "";

    internal MeterSettings Result { get { return working; } }

    internal TrafficSettingsSheet(MeterSettings current, string[] knownSubs) : base("流量统计与预算设置", 424, "保存", true) {
        working = Clone(current);
        ClientSize = Ui.Size(500, 424);
        confirm.Place(370, 360, 104, 38);
        if (CancelButton is Control) ((Control)CancelButton).Place(278, 360, 82, 38);

        int y = 68;
        RowInput("数据保留天数 (7-3650)", retentionBox, working.retentionDays.ToString(), y, 120);

        y += 50;
        Theme.Label(this, "订阅计费与额度", Theme.Medium, Theme.Ink).Place(inset, y, 448, 24);
        y += 32;
        Theme.Label(this, "选择订阅", Theme.Small, Theme.Quiet).Place(inset, y, 120, 32);
        subSelect = new PaperSelect(this, "暂无订阅");
        subSelect.Place(160, y, 314, 32);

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
        Theme.Label(this, "计费方式", Theme.Small, Theme.Quiet).Place(inset, y, 120, 32);
        modeSelect = new PaperSelect(this, "计费方式");
        modeSelect.Place(160, y, 314, 32);
        modeSelect.SetItems(new[] { Auto, Monthly, Usage }, Auto);
        modeSelect.SelectionChanged = val => UpdateMode();
        y += 42;
        RowInput("总额度 (GiB)　留空用订阅额度", subBudgetBox, "", y, 120);
        y += 42;
        resetLabel = Theme.Label(this, "每月重置日 (1–31)　可选", Theme.Small, Theme.Quiet);
        resetLabel.Place(inset, y, 300, 32);
        MakeBox(subResetBox, 354, y, 120, "");
        hint = Theme.Label(this, "", Theme.Tiny, Theme.Quiet);
        hint.Place(inset, y + 38, 448, 24);

        subSelect.SelectionChanged = val => {
            if (!SaveCurrentSub()) { subSelect.SelectedValue = currentSub; return; }
            currentSub = val ?? "";
            LoadCurrentSub();
        };
        if (subList.Count > 0) {
            subSelect.SetItems(subList, subList[0]);
            currentSub = subList[0];
            LoadCurrentSub();
        } else {
            subSelect.Enabled = modeSelect.Enabled = subBudgetBox.Enabled = false;
            UpdateMode();
        }

        confirm.DialogResult = DialogResult.None;
        confirm.Click += (s, e) => SaveAndClose();
    }

    static MeterSettings Clone(MeterSettings src) {
        var c = new MeterSettings();
        if (src == null) return c;
        c.retentionDays = src.retentionDays;
        c.alertsEnabled = src.alertsEnabled;
        c.darkMode = src.darkMode;
        c.autoRefresh = src.autoRefresh;
        c.subscriptions = new Dictionary<string, MeterSubSetting>();
        if (src.subscriptions != null) {
            foreach (var kv in src.subscriptions) {
                c.subscriptions[kv.Key] = new MeterSubSetting {
                    billingMode = kv.Value != null ? kv.Value.billingMode : null,
                    budgetGB = kv.Value != null ? kv.Value.budgetGB : null,
                    resetDay = kv.Value != null ? kv.Value.resetDay : null
                };
            }
        }
        return c;
    }

    void RowInput(string label, TextBox box, string initial, int y, int boxWidth) {
        Theme.Label(this, label, Theme.Small, Theme.Quiet).Place(inset, y, 280, 32);
        MakeBox(box, 500 - inset - boxWidth, y, boxWidth, initial);
    }

    void MakeBox(TextBox box, int x, int y, int width, string initial) {
        var panel = new Panel { BackColor = Theme.Paper };
        Controls.Add(panel);
        panel.Place(x, y, width, 32);
        panel.Paint += (s, e) => {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Theme.Box(e.Graphics, panel.ClientRectangle, Ui.Px(8), Theme.Surface, box.Focused ? Theme.Clay : Theme.Line);
        };
        panel.Controls.Add(box);
        box.Place(10, 6, width - 20, 20);
        box.BorderStyle = BorderStyle.None;
        box.BackColor = Theme.Surface;
        box.ForeColor = Theme.Ink;
        box.Font = Theme.NumberSmall;
        box.Text = initial ?? "";
        box.GotFocus += (s, e) => panel.Invalidate();
        box.LostFocus += (s, e) => panel.Invalidate();
    }

    void UpdateMode() {
        bool monthly = modeSelect.SelectedValue == Monthly;
        resetLabel.Visible = subResetBox.Parent.Visible = monthly;
        hint.Place(inset, monthly ? 316 : 278, 448, 24);
        hint.ForeColor = Theme.Quiet;
        hint.Text = monthly ? "留空使用订阅的重置倒计时。到期更早时，按到期日计算。"
            : modeSelect.SelectedValue == Usage ? "流量按量扣减。按最近 7 天的本机记录估算可用时间。"
            : "有重置倒计时才按月计算。其他套餐请选择计费方式。";
    }

    void LoadCurrentSub() {
        MeterSubSetting cfg;
        if (!working.subscriptions.TryGetValue(currentSub, out cfg) || cfg == null) cfg = new MeterSubSetting();
        modeSelect.SelectedValue = cfg.billingMode == "usage" ? Usage :
            cfg.billingMode == "monthly" || cfg.resetDay.HasValue ? Monthly : Auto;
        subBudgetBox.Text = cfg.budgetGB.ToString();
        subResetBox.Text = cfg.resetDay.ToString();
        UpdateMode();
    }

    bool Invalid(TextBox box, string error) {
        hint.ForeColor = Theme.Red;
        hint.Text = error;
        box.Focus();
        box.SelectAll();
        return false;
    }

    bool SaveCurrentSub() {
        if (string.IsNullOrEmpty(currentSub)) return true;
        var cfg = new MeterSubSetting();
        cfg.billingMode = modeSelect.SelectedValue == Usage ? "usage" :
            modeSelect.SelectedValue == Monthly ? "monthly" : "auto";
        if (subBudgetBox.Text.Trim() != "") {
            double b;
            if (!double.TryParse(subBudgetBox.Text.Trim(), out b) || !(b > 0 && b <= 100000))
                return Invalid(subBudgetBox, "总额度应大于 0 且不超过 100000 GiB，也可以留空。");
            cfg.budgetGB = b;
        }
        if (cfg.billingMode == "monthly" && subResetBox.Text.Trim() != "") {
            int r;
            if (!int.TryParse(subResetBox.Text.Trim(), out r) || r < 1 || r > 31)
                return Invalid(subResetBox, "重置日请输入 1 到 31 的整数，也可以留空。");
            cfg.resetDay = r;
        }
        if (cfg.billingMode == "auto" && !cfg.budgetGB.HasValue) working.subscriptions.Remove(currentSub);
        else working.subscriptions[currentSub] = cfg;
        return true;
    }

    void SaveAndClose() {
        if (!SaveCurrentSub()) return;
        int n;
        if (int.TryParse(retentionBox.Text.Trim(), out n)) working.retentionDays = Math.Max(7, Math.Min(3650, n));
        DialogResult = DialogResult.OK;
        Close();
    }
}
