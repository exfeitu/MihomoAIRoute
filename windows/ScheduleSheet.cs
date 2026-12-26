using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class ScheduleRule {
    public string mode, value, unit;

    internal string Caption {
        get {
            if (mode == "off") return "仅手动";
            if (mode == "daily") return "每天 " + value;
            if (mode == "cron") return "Cron  " + value;
            return "每 " + value + " " + (unit == "days" ? "天" : unit == "hours" ? "小时" : "分钟");
        }
    }
}

internal sealed class SettingsReply {
    public int reqId;
    public LocalPreview local;
    public string error;
    public string[] times;
    public Dictionary<string, ScheduleRule> rules;
}

internal delegate Task<SettingsReply> ScheduleRequest(string action, string key, ScheduleRule rule);

internal sealed class ScheduleSheet : Sheet {
    static readonly string[] Modes = { "daily", "interval", "cron", "off" };
    static readonly string[] Titles = { "每天", "固定间隔", "高级 Cron", "仅手动" };
    readonly PaperButton[] tabs = new PaperButton[4];
    readonly TextBox time = new TextBox(), amount = new TextBox(), cron = new TextBox();
    readonly PaperSelect unit;
    readonly Label hint, result, field;
    readonly PaperButton test;
    readonly string key;
    readonly ScheduleRequest request;
    string mode;
    int revision;
    internal ScheduleRule Saved;

    internal ScheduleSheet(string title, string task, ScheduleRule rule, ScheduleRequest send)
        : base(title, 372, "保存", true) {
        key = task;
        request = send;
        for (int i = 0; i < Modes.Length; i++) {
            string choice = Modes[i];
            tabs[i] = new PaperButton(this, Titles[i], "tab", "", () => SelectMode(choice));
            tabs[i].Place(inset + i * 107, 62, 107, 36);
        }
        field = Theme.Label(this, "", Theme.Small, Theme.Quiet);
        field.Place(inset, 112, 90, 32);
        string daily = rule.mode == "daily" ? rule.value : "09:00";
        MakeBox(time, 120, 112, 154, daily);
        time.AccessibleName = "每天执行时间，小时和分钟";
        MakeBox(amount, 120, 112, 96, rule.mode == "interval" ? rule.value : "1");
        amount.AccessibleName = "间隔数值";
        unit = new PaperSelect(this, "间隔单位");
        unit.Place(224, 112, 100, 32);
        unit.SetItems(new[] { "分钟", "小时", "天" }, rule.unit == "minutes" ? "分钟" : rule.unit == "hours" ? "小时" : "天");
        unit.SelectionChanged = value => ClearPreview();
        var parts = daily.Split(':');
        MakeBox(cron, inset, 112, 428, rule.mode == "cron" ? rule.value :
            Int32.Parse(parts[1]) + " " + Int32.Parse(parts[0]) + " * * *");
        cron.AccessibleName = "五段 Cron 表达式";
        cron.MaxLength = 128;
        foreach (var input in new[] { time, amount, cron }) input.TextChanged += (s,e) => ClearPreview();
        hint = Theme.Label(this, "", Theme.Small, Theme.Quiet);

        test = new PaperButton(this, "测试计划", "outline", "", () => Submit(false));
        test.Place(inset, 196, 108, 34);
        result = Theme.Label(this, "", Theme.Small, Theme.Quiet);
        result.TextAlign = ContentAlignment.TopLeft;
        result.Place(152, 196, 302, 96);
        confirm.DialogResult = DialogResult.None;
        confirm.Click += (s,e) => Submit(true);
        SelectMode(rule.mode);
        Shown += (s,e) => { if (mode != "off") Submit(false); };
    }

    void SelectMode(string choice) {
        mode = choice;
        for (int i = 0; i < Modes.Length; i++) tabs[i].Active = Modes[i] == choice;
        time.Parent.Visible = mode == "daily";
        unit.Visible = amount.Parent.Visible = mode == "interval";
        cron.Parent.Visible = mode == "cron";
        field.Visible = mode == "daily" || mode == "interval";
        field.Text = mode == "daily" ? "执行时间" : "每隔";
        int height = mode == "off" ? 224 : 372;
        ClientSize = Ui.Size(480, height);
        confirm.Place(350, height - 64, 104, 38);
        ((Control)CancelButton).Place(258, height - 64, 82, 38);
        hint.Place(inset, mode == "off" ? 111 : 151, 428, 28);
        hint.Text = mode == "daily" ? "使用本机时间，按 24 小时制填写，例如 09:30。" :
            mode == "interval" ? "从保存时开始计时。可填写 1 分钟到 365 天的整数间隔。" :
            mode == "cron" ? "分  时  日  月  星期　 ·　0 9 * * 1-5 表示周一至周五早上 9 点。" :
            "关闭这项自动计划后，仍可在监测设置中执行一次。";
        test.Visible = mode != "off";
        ClearPreview();
    }

    void ClearPreview() {
        revision++;
        result.ForeColor = Theme.Quiet;
        result.Text = mode == "off" ? "" : "预览接下来三次执行时间。\r\n测试不会连接节点或保存修改。";
    }

    async void Submit(bool save) {
        if (!confirm.Enabled) return;
        var rule = new ScheduleRule { mode = mode };
        if (mode == "daily") rule.value = time.Text;
        if (mode == "cron") rule.value = cron.Text;
        if (mode == "interval") {
            rule.value = amount.Text;
            rule.unit = unit.SelectedValue == "分钟" ? "minutes" : unit.SelectedValue == "小时" ? "hours" : "days";
        }
        int token = ++revision;
        test.Enabled = false;
        if (save) Enabled = false;
        var reply = await request(save ? "save" : "preview", key, rule);
        if (IsDisposed || !Visible) return;
        if (save) Enabled = true;
        test.Enabled = true;
        if (token != revision) return;
        if (reply.error != null) {
            result.Text = reply.error;
            result.ForeColor = Theme.Red;
        } else if (save) {
            Saved = reply.rules[key];
            DialogResult = DialogResult.OK;
            Close();
        } else {
            result.ForeColor = Theme.Ink;
            result.Text = "接下来三次 · 本机时间\r\n" + String.Join("\r\n", reply.times);
        }
    }
}
