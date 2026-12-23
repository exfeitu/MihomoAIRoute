using System;
using System.Drawing;
using System.Windows.Forms;
using System.IO;
using System.Diagnostics;
using System.Web.Script.Serialization;
using Microsoft.Win32;

internal class Sheet : Form {
    protected readonly int inset=26;
    protected readonly PaperButton confirm;
    protected Sheet(string title,int height,string action,bool cancel){
        Text="Mihomo AI Route";
        BackColor=Theme.Paper;ForeColor=Theme.Ink;Font=Theme.Body;
        FormBorderStyle=FormBorderStyle.FixedDialog;StartPosition=FormStartPosition.CenterParent;
        ShowInTaskbar=false;MaximizeBox=MinimizeBox=false;ShowIcon=false;
        ClientSize=new Size(480,height);
        Theme.Label(this,title,Theme.Heading,Theme.Ink).SetBounds(inset,22,426,35);
        confirm=new PaperButton(this,action,"primary","",()=>{});
        confirm.SetBounds(350,height-64,104,38);
        confirm.DialogResult=DialogResult.OK;AcceptButton=confirm;
        if(cancel){
            var back=new PaperButton(this,"取消","plain","",()=>{});
            back.SetBounds(258,height-64,82,38);back.DialogResult=DialogResult.Cancel;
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
        text.SetBounds(26,73,428,76);
        return form;
    }
    internal static void Tell(Form owner,string title,string body){
        using(var note=Note(title,body)){
            if(owner==null){note.ShowInTaskbar=true;note.StartPosition=FormStartPosition.CenterScreen;note.ShowDialog();}
            else note.ShowDialog(owner);
        }
    }
    protected void Field(string title,string value,int y,bool number=false){
        Theme.Label(this,title,Theme.Small,Theme.Quiet).SetBounds(inset,y,138,32);
        var v=Theme.Label(this,value,number?Theme.Number:Theme.Body,Theme.Ink);
        v.SetBounds(164,y,290,32);v.TextAlign=ContentAlignment.MiddleRight;
        var sep=new Panel{BackColor=Theme.Line};
        sep.SetBounds(inset,y+32,428,1);
        Controls.Add(sep);
    }
    internal static Sheet Details(string name,string region,string ai,string rank,string delay,string score,string rounds,string result){
        var form=new Sheet("节点详情",434,"关闭",false);
        var line=Theme.Label(form,name,Theme.Em,Theme.Ink);
        line.SetBounds(26,59,428,52);line.TextAlign=ContentAlignment.TopLeft;
        form.Field("出口地区",region,116);
        form.Field("普通 AI",ai,148);
        form.Field("Gemini 顺位",rank,180);
        form.Field("静态资源延迟",delay,212,true);
        form.Field("三轮耗时",rounds,244,true);
        form.Field("综合评分",score,276,true);
        form.Field("检测结果",result,308);
        return form;
    }
    internal static Sheet Settings(string dataPath,string keyPath,Action onRebind=null){
        var form=new Sheet("监测设置",onRebind!=null?424:376,"完成",false);
        form.Field("检查订阅变化","每分钟",66);
        form.Field("复测优先节点","每 6 小时",98);
        form.Field("全量检测","每天 03:00",130);
        var toggle=new PaperButton(form,"登录时启动","outline","",()=>{});
        toggle.SetBounds(26,181,428,44);
        using(var key=Registry.CurrentUser.OpenSubKey(keyPath))
            toggle.Active=key!=null&&key.GetValue("MihomoAIRoute")!=null;
        toggle.AccessibleRole=AccessibleRole.CheckButton;
        Action refresh=()=>{
            toggle.Text="登录时启动";
            toggle.AccessibleName="登录时启动，"+(toggle.Active?"已开启":"已关闭");
        };
        refresh();
        toggle.Click+=(s,e)=>{
            try{
                using(var key=Registry.CurrentUser.CreateSubKey(keyPath)){
                    if(!toggle.Active)key.SetValue("MihomoAIRoute","\""+Application.ExecutablePath+"\" --tray");
                    else key.DeleteValue("MihomoAIRoute",false);
                }
                toggle.Active=!toggle.Active;refresh();
            }catch(Exception ex){
                if(!(ex is IOException||ex is UnauthorizedAccessException||ex is System.Security.SecurityException))throw;
                Tell(form,"无法更改启动设置","请检查当前用户是否有权限修改 Windows 启动项。");
            }
        };
        var local=new PaperButton(form,"打开本地数据目录","outline","",()=>{
            try{Process.Start("explorer.exe","\""+dataPath+"\"");}
            catch(System.ComponentModel.Win32Exception){Tell(form,"无法打开本地目录","请在文件资源管理器中打开程序目录下的 data 文件夹。");}
        });
        local.SetBounds(26,236,428,40);
        if(onRebind!=null){
            var rebind=new PaperButton(form,"修改内核路径 / 重新绑定订阅","outline","",()=>{
                form.Close();
                onRebind();
            });
            rebind.SetBounds(26,286,428,40);
        }
        return form;
    }
}

internal sealed class BindSheet : Sheet {
    class DetectResult {
        public string profileName, suggestedGroup;
        public string[] groups;
    }
    readonly PaperSelect core, group;
    readonly Label subInfo, error;
    readonly Func<string, ProcessStartInfo> info;
    readonly bool rebindMode;
    internal BindSheet(Func<string, ProcessStartInfo> engine, bool rebind = false) : base(rebind ? "修改内核与订阅绑定" : "绑定当前订阅", 398, "生成覆写", true) {
        info = engine;
        rebindMode = rebind;
        if (CancelButton is Control) {
            var c = (Control)CancelButton;
            c.Text = "暂不绑定";
            c.SetBounds(244, 398 - 64, 96, 38);
        }
        subInfo = Theme.Label(this, "自动识别 Clash Party 当前在用订阅与 Mihomo 内核", Theme.Small, Theme.Quiet);
        subInfo.SetBounds(26, 58, 428, 24);

        Theme.Label(this, "Mihomo 内核", Theme.Medium, Theme.Ink).SetBounds(26, 94, 428, 22);
        core = new PaperSelect(this, "未检测到运行中的 Mihomo，请点击右侧选择");
        core.AccessibleName = "Mihomo 内核路径";
        core.SetBounds(26, 122, 332, 36);
        var browse = new PaperButton(this, "选择文件", "outline", "", PickCore);
        browse.SetBounds(366, 122, 88, 36);

        Theme.Label(this, "当前订阅策略组", Theme.Medium, Theme.Ink).SetBounds(26, 174, 428, 22);
        group = new PaperSelect(this, "默认使用当前订阅同名组");
        group.AccessibleName = "订阅独有的策略组名";
        group.SetBounds(26, 202, 332, 36);
        var rescan = new PaperButton(this, "重新识别", "outline", "", AutoDetect);
        rescan.SetBounds(366, 202, 88, 36);

        Theme.Label(this, "如暂时仅使用流量账本，点击“暂不绑定”即可直接进入。", Theme.Tiny, Theme.Quiet).SetBounds(26, 250, 428, 24);
        error = Theme.Label(this, "", Theme.Small, Theme.Red); error.SetBounds(26, 280, 428, 34);
        confirm.DialogResult = DialogResult.None;
        confirm.Click += (s, e) => CreateOverride();
        if (info != null) AutoDetect();
        ActiveControl = confirm;
    }
    void AutoDetect() {
        error.Text = "";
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
    void CreateOverride() {
        var exe = (core.SelectedValue ?? "").Trim();
        if (!File.Exists(exe) || !Path.IsPathRooted(exe) || !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(exe), @"^mihomo(?:-alpha|-smart)?\.exe$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) {
            error.Text = "未检测到 Mihomo 内核，请先启动 Clash Party 后点“重新识别”，或手动选择文件。"; core.Focus(); return;
        }
        var name = (group.SelectedValue ?? "").Trim();
        if (name.Contains("\"") || name.EndsWith("\\")) { error.Text = "请检查策略组名中的引号或末尾反斜杠。"; group.Focus(); return; }
        using (var proc = Process.Start(info((rebindMode ? "reinit \"" : "init \"") + exe + "\" \"" + name + "\""))) {
            string result = proc.StandardOutput.ReadToEnd(); proc.WaitForExit();
            if (proc.ExitCode != 0) {
                error.Text = "绑定失败，请检查当前订阅和策略组名。";
                try {
                    var response = new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string, string>>(result);
                    if (response.ContainsKey("message")) error.Text = response["message"];
                } catch (ArgumentException) { } catch (InvalidOperationException) { }
                return;
            }
        }
        DialogResult = DialogResult.OK;
    }
}
