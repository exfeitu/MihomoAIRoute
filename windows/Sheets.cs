using System;
using System.Drawing;
using System.Windows.Forms;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal class Sheet : Form {
    protected readonly int inset=26;
    protected readonly PaperButton confirm;
    protected Sheet(string title,int height,string action,bool cancel){
        Text=ProductInfo.DisplayName;
        BackColor=Theme.Paper;ForeColor=Theme.Ink;Font=Theme.Body;
        FormBorderStyle=FormBorderStyle.FixedDialog;StartPosition=FormStartPosition.CenterParent;
        ShowInTaskbar=false;MaximizeBox=MinimizeBox=false;ShowIcon=false;
        ClientSize = Ui.Size(480,height);
        Theme.Label(this,title,Theme.Heading,Theme.Ink).Place(inset,22,426,35);
        confirm=new PaperButton(this,action,"primary","",()=>{});
        confirm.Place(350,height-64,104,38);
        confirm.DialogResult=DialogResult.OK;AcceptButton=confirm;
        if(cancel){
            var back=new PaperButton(this,"取消","plain","",()=>{});
            back.Place(258,height-64,82,38);back.DialogResult=DialogResult.Cancel;
            CancelButton=back;
        }
        HandleCreated+=(s,e)=>Theme.StyleWindow(this);
    }
    protected override bool ProcessCmdKey(ref Message m,Keys keys){
        if(keys==Keys.Escape){DialogResult=DialogResult.Cancel;Close();return true;}
        return base.ProcessCmdKey(ref m,keys);
    }
    internal static Sheet Note(string title,string body,string action="知道了",bool cancel=false){
        var form=new Sheet(title,220,action,cancel);
        var text=Theme.Label(form,body,Theme.Body,Theme.Ink);
        text.TextAlign=ContentAlignment.TopLeft;
        text.Place(26,73,428,76);
        return form;
    }
    internal static void Tell(Form owner,string title,string body){
        using(var note=Note(title,body)){
            if(owner==null){note.ShowInTaskbar=true;note.StartPosition=FormStartPosition.CenterScreen;note.ShowDialog();}
            else note.ShowDialog(owner);
        }
    }
    protected void Field(string title,string value,int y,bool number=false){
        Theme.Label(this,title,Theme.Small,Theme.Quiet).Place(inset,y,138,32);
        var v=Theme.Label(this,value,number?Theme.Number:Theme.Body,Theme.Ink);
        v.Place(164,y,290,32);v.TextAlign=ContentAlignment.MiddleRight;
        var sep=new Panel{BackColor=Theme.Line};
        sep.Place(inset,y+32,428,1);
        Controls.Add(sep);
    }
    internal static Sheet Details(string name,string region,string ai,string rank,string delay,string score,string rounds,string result){
        var form=new Sheet("节点详情",434,"关闭",false);
        var line=Theme.Label(form,name,Theme.Em,Theme.Ink);
        line.Place(26,59,428,52);line.TextAlign=ContentAlignment.TopLeft;
        form.Field("出口地区",region,116);
        form.Field("普通 AI",ai,148);
        form.Field("Gemini 顺位",rank,180);
        form.Field("静态资源延迟",delay,212,true);
        form.Field("三轮耗时",rounds,244,true);
        form.Field("综合评分",score,276,true);
        form.Field("检测结果",result,308);
        return form;
    }
    protected void MakeBox(TextBox box, int x, int y, int width, string initial) {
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

    internal static Sheet Settings(string dataPath,LoginStartup startup,ScheduleRequest request,Action onRebind=null,Action onUpdate=null,Action<Form> chooseIcon=null,Action<Form> chooseRegions=null,Action<Form> chooseRules=null){
        var form=new Sheet("监测设置",onUpdate!=null?518:onRebind!=null?468:418,"完成",false);
        var keys=new[]{"check","top","full"};
        var titles=new[]{"检查订阅变化","复测优先节点","全量检测"};
        var edits=new PaperButton[3];
        var runs=new PaperButton[3];
        var info=Theme.Label(form,"正在读取计划…",Theme.Small,Theme.Quiet);
        info.Place(26,58,428,24);
        for(int i=0;i<keys.Length;i++){
            int index=i, y=94+i*44;
            Theme.Label(form,titles[i],Theme.Body,Theme.Ink).Place(26,y,123,34);
            var edit=edits[i]=new PaperButton(form,"加载中","outline","down",null);
            edit.Place(151,y,205,34);
            var run=runs[i]=new PaperButton(form,"执行一次","plain","",null);
            run.Place(364,y,90,34);
            run.AccessibleName="执行一次"+titles[i];
            edit.Enabled=run.Enabled=false;
            edit.Click+=(s,e)=>{
                using(var editor=new ScheduleSheet(titles[index],keys[index],(ScheduleRule)edit.Tag,request)){
                    if(editor.ShowDialog(form)==DialogResult.OK){
                        edit.Tag=editor.Saved;
                        edit.Text=editor.Saved.Caption;
                        edit.AccessibleName=titles[index]+"，"+edit.Text;
                        info.Text=titles[index]+"计划已保存，立即生效。";
                        info.ForeColor=Theme.Green;
                    }
                }
            };
            run.Click+=async(s,e)=>{
                form.Enabled=false;
                var reply=await request("run",keys[index],null);
                if(form.IsDisposed)return;
                form.Enabled=true;
                if(reply.error==null)form.Close();
                else{info.ForeColor=Theme.Red;info.Text=reply.error;}
            };
        }
        form.Shown+=async(s,e)=>{
            var reply=await request("get",null,null);
            if(form.IsDisposed)return;
            if(reply.error!=null){info.ForeColor=Theme.Red;info.Text=reply.error;return;}
            info.Text="点击时间修改计划，执行一次会立即开始检测。";
            for(int i=0;i<keys.Length;i++){
                var rule=reply.rules[keys[i]];
                edits[i].Tag=rule;
                edits[i].Text=rule.Caption;
                edits[i].AccessibleName=titles[i]+"，"+rule.Caption;
                edits[i].Enabled=runs[i].Enabled=true;
            }
        };
        var divider = new Panel {BackColor=Theme.Line};
        form.Controls.Add(divider);divider.Place(26,231,428,1);
        var toggle=new PaperButton(form,"登录时启动","plain","",()=>{});
        toggle.Place(26,236,428,44);
        toggle.AccessibleRole=AccessibleRole.CheckButton;
        Action refresh=()=>{
            try {
                toggle.Active=startup.Enabled;
            } catch(Exception ex) {
                if(!LoginStartup.IsAccessError(ex))throw;
                toggle.Enabled=false;
                toggle.Text="登录时启动 · 无法读取启动项";
                toggle.AccessibleName=toggle.Text;
                return;
            }
            toggle.AccessibleName="登录时启动，"+(toggle.Active?"已开启":"已关闭");
        };
        refresh();
        toggle.Click+=(s,e)=>{
            try{
                startup.Enabled=!toggle.Active;
                refresh();
            }catch(Exception ex){
                if(!LoginStartup.IsAccessError(ex))throw;
                Tell(form,"无法更改启动设置","请检查当前用户是否有权限修改 Windows 启动项。");
            }
        };
        if(chooseRegions!=null){
            var regions=new PaperButton(form,"Gemini 地区优先级","row","spark",()=>chooseRegions(form));
            regions.Place(26,278,chooseRules==null?428:210,40);
        }
        if(chooseRules!=null){
            var rules=new PaperButton(form,"本地分流规则","row","nodes",()=>chooseRules(form));
            rules.Place(242,278,212,40);
        }
        var local=new PaperButton(form,"打开本地数据目录","row","folder",()=>{
            try{Process.Start("explorer.exe","\""+dataPath+"\"");}
            catch(System.ComponentModel.Win32Exception){Tell(form,"无法打开本地目录","请在文件资源管理器中打开程序目录下的 data 文件夹。");}
        });
        local.Place(26,320,chooseIcon==null?428:210,40);
        if(chooseIcon!=null){
            var palette=new PaperButton(form,"","row","spark",null);
            palette.Place(242,320,212,40);
            Action refreshColor=()=>palette.Text="图标配色 · "+IconPalette.Load(dataPath).label;
            refreshColor();
            palette.Click+=(s,e)=>{chooseIcon(form);refreshColor();};
        }
        if(onRebind!=null){
            var rebind=new PaperButton(form,"修改内核路径 / 重新绑定订阅","row","nodes",()=>{
                form.Close();
                onRebind();
            });
            rebind.Place(26,362,428,40);
        }
        if(onUpdate!=null){
            var update=new PaperButton(form,"检查更新    ·    v"+Application.ProductVersion,"row","scan",()=>{
                form.Close();
                onUpdate();
            });
            update.Place(26,404,428,40);
        }
        return form;
    }
}

internal sealed class BindSheet : Sheet {
    class DetectResult {
        public string id, profileName, suggestedGroup;
        public bool conflict, gpt;
        public string[] groups;
    }
    readonly PaperSelect core, group;
    readonly Label subInfo, error;
    readonly Func<string, ProcessStartInfo> info;
    readonly Func<string,string,string,bool,Task<SettingsReply>> bind;
    readonly PaperButton gpt;
    readonly Label warning;
    DetectResult detected;
    internal BindSheet(Func<string, ProcessStartInfo> engine, bool rebind = false,
        Func<string,string,string,bool,Task<SettingsReply>> request = null)
        : base(rebind ? "修改内核与订阅绑定" : "绑定当前订阅", 456, "生成覆写", true) {
        info = engine;
        bind = request;
        if (CancelButton is Control) {
            var c = (Control)CancelButton;
            c.Text = "保留现状";
            c.Place(244, 456 - 64, 96, 38);
        }
        subInfo = Theme.Label(this, "自动识别 Clash Party 当前在用订阅与 Mihomo 内核", Theme.Small, Theme.Quiet);
        subInfo.Place(26, 58, 428, 24);

        Theme.Label(this, "Mihomo 内核", Theme.Medium, Theme.Ink).Place(26, 94, 428, 22);
        core = new PaperSelect(this, "未检测到运行中的 Mihomo，请点击右侧选择");
        core.AccessibleName = "Mihomo 内核路径";
        core.Place(26, 122, 332, 36);
        var browse = new PaperButton(this, "选择文件", "outline", "", PickCore);
        browse.Place(366, 122, 88, 36);

        Theme.Label(this, "当前订阅策略组", Theme.Medium, Theme.Ink).Place(26, 174, 428, 22);
        group = new PaperSelect(this, "默认使用当前订阅同名组");
        group.AccessibleName = "订阅独有的策略组名";
        group.Place(26, 202, 332, 36);
        var rescan = new PaperButton(this, "重新识别", "outline", "", AutoDetect);
        rescan.Place(366, 202, 88, 36);

        gpt = new PaperButton(this, "同时接管 GPT", "plain", "", null);
        gpt.Place(26,246,428,40);
        gpt.Active = true;
        gpt.AccessibleRole = AccessibleRole.CheckButton;
        gpt.Click += (s,e) => gpt.Active = !gpt.Active;
        warning = Theme.Label(this, "Gemini 与 Antigravity 仅使用三轮合格节点。", Theme.Small, Theme.Quiet);
        warning.TextAlign = ContentAlignment.TopLeft;
        warning.Place(26,295,428,50);
        error = Theme.Label(this, "", Theme.Small, Theme.Red);
        error.TextAlign = ContentAlignment.TopLeft;
        error.Place(26,345,428,44);
        confirm.DialogResult = DialogResult.None;
        confirm.Click += async (s, e) => await CreateOverride();
        if (info != null) AutoDetect();
        ActiveControl = confirm;
    }
    void AutoDetect() {
        error.Text = "";
        detected = null;
        var cores = ProcessLookup.FindMihomoExecutables();
        core.SetItems(cores, cores.Length > 0 ? cores[0] : "");

        group.SetItems(new string[0], "");
        if (info == null) return;
        try {
            using (var proc = Process.Start(info("detect"))) {
                string output = proc.StandardOutput.ReadToEnd(); proc.WaitForExit();
                if (proc.ExitCode == 0 && !string.IsNullOrEmpty(output)) {
                    var res = new JavaScriptSerializer().Deserialize<DetectResult>(output);
                    if (res != null) {
                        detected = res;
                        gpt.Active = res.gpt;
                        warning.Text = res.conflict ? "检测到已有 AI 覆写或策略组。可保留现状，或另行生成独立脚本。不会覆盖原全局脚本。" :
                            "Gemini 与 Antigravity 仅使用三轮合格节点。GPT 共用同一出口。没有候选时拒绝连接。";
                        if (!string.IsNullOrEmpty(res.profileName)) {
                            subInfo.Text = "当前在用订阅 · " + res.profileName;
                            subInfo.ForeColor = Theme.Green;
                        }
                        var list = res.groups ?? new string[0];
                        string pick = !string.IsNullOrEmpty(res.suggestedGroup) ? res.suggestedGroup : (list.Length > 0 ? list[0] : "");
                        group.SetItems(list, pick);
                    }
                }
            }
        } catch { }
    }
    void PickCore() {
        using (var picker = new OpenFileDialog()) {
            picker.Title = "选择 Clash Party 的 Mihomo 内核";
            picker.Filter = "Mihomo|mihomo.exe;mihomo-alpha.exe;mihomo-smart.exe";
            if (picker.ShowDialog(this) == DialogResult.OK) {
                var list = new System.Collections.Generic.List<string>(ProcessLookup.FindMihomoExecutables());
                if (!list.Contains(picker.FileName)) list.Insert(0, picker.FileName);
                core.SetItems(list, picker.FileName);
            }
        }
    }
    async Task CreateOverride() {
        var exe = (core.SelectedValue ?? "").Trim();
        if (!File.Exists(exe) || !Path.IsPathRooted(exe) || !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(exe), @"^mihomo(?:-alpha|-smart)?\.exe$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) {
            error.Text = "未检测到 Mihomo 内核，请先启动 Clash Party 后点“重新识别”，或手动选择文件。"; core.Focus(); return;
        }
        var name = (group.SelectedValue ?? "").Trim();
        if (name.Contains("\"") || name.EndsWith("\\")) { error.Text = "请检查策略组名中的引号或末尾反斜杠。"; group.Focus(); return; }
        if (detected == null || bind == null) { error.Text = "请先重新识别当前订阅。"; return; }
        using (var note = Sheet.Note("确认生成独立覆写", "仅更新本地绑定和导入文件。保留含自定义规则的脚本。新脚本无合格节点时拒绝目标连接。", "确认生成", true)) {
            ((Control)note.CancelButton).Text = "保留现状";
            note.AcceptButton = note.CancelButton;
            if (note.ShowDialog(this) != DialogResult.OK) return;
        }
        Enabled = false;
        var reply = await bind(exe, name, detected.id, gpt.Active);
        if (IsDisposed) return;
        Enabled = true;
        if (reply.error != null) { error.Text = reply.error; return; }
        DialogResult = DialogResult.OK;
    }
}
