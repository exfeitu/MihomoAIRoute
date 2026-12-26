using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

// 列表只保存地区代码。国旗和中文名称用于显示，不依赖机场的节点命名。
internal sealed class GeminiSheet : Sheet {
    static readonly string[] Codes = ReadCodes();
    static string[] ReadCodes() {
        using(var stream=typeof(GeminiSheet).Assembly.GetManifestResourceStream("regions.json"))
        using(var reader=new System.IO.StreamReader(stream))
            return new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<string[]>(reader.ReadToEnd());
    }
    static readonly Dictionary<string,string> RegionNames = new Dictionary<string,string> {
        {"JP","日本"},{"SG","新加坡"},{"US","美国"},{"KR","韩国"},
        {"CA","加拿大"},{"AU","澳大利亚"},{"NZ","新西兰"},{"IN","印度"}
    };
    readonly List<string> order;
    readonly Label message;
    readonly PaperButton reset;
    readonly Action[] draw = new Action[Codes.Length];

    internal GeminiSheet(string[] saved, Dictionary<string, int> counts, Func<string[], Task<SettingsReply>> save)
        : base("Gemini 地区优先级", 508, "保存", true) {
        order = new List<string>(saved ?? new string[0]);
        message = Theme.Label(this, "", Theme.Small, Theme.Quiet);
        message.Place(inset, 58, 428, 27);
        Theme.Label(this, "地区", Theme.Small, Theme.Quiet).Place(57, 92, 116, 25);
        Theme.Label(this, "合格节点", Theme.Small, Theme.Quiet).Place(177, 92, 72, 25);
        var heading = Theme.Label(this, "优先顺序", Theme.Small, Theme.Quiet);
        heading.TextAlign = ContentAlignment.MiddleCenter;
        heading.Place(247, 92, 108, 25);
        for (int i = 0; i < Codes.Length; i++) AddRow(i, counts);
        reset = new PaperButton(this, "恢复按评分", "plain", "scan", () => {
            order.Clear();
            Redraw();
        });
        reset.Place(inset, 444, 118, 38);
        Redraw();

        // 编辑期间只改草稿。等后台完成校验、重载并确认结果，才关闭窗口。
        confirm.DialogResult = DialogResult.None;
        confirm.Click += async (s, e) => {
            Enabled = false;
            message.ForeColor = Theme.Quiet;
            message.Text = "正在核验并应用顺序…";
            var reply = await save(order.ToArray());
            if (IsDisposed) return;
            Enabled = true;
            if (reply.error != null) {
                message.Text = reply.error;
                message.ForeColor = Theme.Red;
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        };
    }

    void AddRow(int i, Dictionary<string, int> counts) {
        string code = Codes[i], name = RegionNames[code];
        string flag = String.Concat(code.Select(c => Char.ConvertFromUtf32(0x1F1E6 + c - 'A')));
        int count;
        counts.TryGetValue(code, out count);
        var rank = Theme.Label(this, "", Theme.Medium, Theme.Clay);
        var country = Theme.Label(this, flag + " " + name, Theme.Body, Theme.Ink);
        var total = Theme.Label(this, count.ToString(), Theme.Number, Theme.Quiet);
        total.TextAlign = ContentAlignment.MiddleCenter;
        var line = new Panel { BackColor = Theme.Line };
        Controls.Add(line);
        var up = new PaperButton(this, "上移", "plain", "", () => MoveRegion(code, -1));
        var down = new PaperButton(this, "下移", "plain", "", () => MoveRegion(code, 1));
        var toggle = new PaperButton(this, "", "outline", "", () => {
            if (!order.Remove(code)) order.Add(code);
            Redraw();
        });
        up.AccessibleName = "上移" + name;
        down.AccessibleName = "下移" + name;
        draw[i] = () => {
            int index = order.IndexOf(code);
            bool selected = index >= 0;
            int row = selected ? index : order.Count + Codes.Take(i).Count(c => !order.Contains(c));
            int y = 119 + row * 39;
            rank.Text = selected ? (index + 1).ToString() : "";
            rank.Place(30, y, 24, 38);
            country.Place(57, y, 116, 38);
            total.Place(175, y, 56, 38);
            line.Place(inset, y - 1, 428, 1);
            up.Place(247, y + 3, 54, 32);
            down.Place(301, y + 3, 54, 32);
            up.Visible = index > 0;
            down.Visible = selected && index < order.Count - 1;
            toggle.Text = selected ? "取消优先" : "设为优先";
            toggle.Active = selected;
            toggle.AccessibleName = name + "，" + toggle.Text;
            toggle.Place(366, y + 3, 88, 32);
            up.TabIndex = row * 3;
            down.TabIndex = row * 3 + 1;
            toggle.TabIndex = row * 3 + 2;
        };
    }

    void MoveRegion(string code, int step) {
        int from = order.IndexOf(code), to = from + step;
        if (from < 0 || to < 0 || to >= order.Count) return;
        order.RemoveAt(from);
        order.Insert(to, code);
        Redraw();
    }

    void Redraw() {
        SuspendLayout();
        foreach (var render in draw) render();
        reset.Enabled = order.Count > 0;
        message.ForeColor = Theme.Quiet;
        message.Text = order.Count == 0 ? "当前按评分从低到高排序。选择地区可让它优先。" :
            "按序优先使用已选地区，其他地区按评分自动候补。";
        ResumeLayout();
    }
}
