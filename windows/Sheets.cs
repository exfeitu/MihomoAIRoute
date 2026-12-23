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
        Theme.Label(this,title,Theme.Small,Theme.Quiet).SetBounds(inset,y,128,32);
        var v=Theme.Label(this,value,number?Theme.Number:Theme.Body,Theme.Ink);
        v.SetBounds(156,y,298,32);v.TextAlign=ContentAlignment.MiddleRight;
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
    internal static Sheet Settings(string dataPath,string keyPath){
        var form=new Sheet("监测设置",376,"完成",false);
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
        return form;
    }
}

internal sealed class BindSheet : Sheet {
    class DetectResult {
        public string profileName, suggestedGroup;
        public string[] groups;
    }
    readonly ComboBox core = new ComboBox(), group = new ComboBox();
    readonly Label subInfo, error;
    readonly Func<string, ProcessStartInfo> info;
    internal BindSheet(Func<string, ProcessStartInfo> engine) : base("绑定当前订阅", 412, "生成覆写", true) {
        info = engine;
        if (CancelButton is Control) {
            var c = (Control)CancelButton;
            c.Text = "暂不绑定";
            c.SetBounds(244, 412 - 64, 96, 38);
        }
        subInfo = Theme.Label(this, "自动识别 Clash Party 当前正在使用的订阅与 Mihomo 内核。", Theme.Body, Theme.Quiet);
        subInfo.SetBounds(26, 60, 428, 28);

        Theme.Label(this, "Mihomo 内核（已自动识别运行中的进程）", Theme.Medium, Theme.Ink).SetBounds(26, 98, 428, 24);
        core.DropDownStyle = ComboBoxStyle.DropDown;
        core.Font = Theme.Small;
        core.BackColor = Theme.Surface;
        core.ForeColor = Theme.Ink;
        core.AccessibleName = "Mihomo 内核路径";
        core.SetBounds(26, 128, 332, 32);
        Controls.Add(core);
        var browse = new PaperButton(this, "选择文件", "outline", "", PickCore);
        browse.SetBounds(366, 124, 88, 34);

        Theme.Label(this, "当前订阅策略组（自动读取在用订阅）", Theme.Medium, Theme.Ink).SetBounds(26, 178, 428, 24);
        group.DropDownStyle = ComboBoxStyle.DropDown;
        group.Font = Theme.Body;
        group.BackColor = Theme.Surface;
        group.ForeColor = Theme.Ink;
        group.AccessibleName = "订阅独有的策略组名";
        group.SetBounds(26, 208, 332, 32);
        Controls.Add(group);
        var rescan = new PaperButton(this, "重新识别", "outline", "", AutoDetect);
        rescan.SetBounds(366, 204, 88, 34);

        Theme.Label(this, "留空将默认使用当前订阅同名组；若仅需流量统计可点“暂不绑定”。", Theme.Small, Theme.Quiet).SetBounds(26, 252, 428, 38);
        error = Theme.Label(this, "", Theme.Small, Theme.Red); error.SetBounds(26, 294, 428, 34);
        confirm.DialogResult = DialogResult.None;
        confirm.Click += (s, e) => CreateOverride();
        if (info != null) AutoDetect();
        ActiveControl = core;
    }
    void AutoDetect() {
        error.Text = "";
        core.Items.Clear();
        var cores = ProcessLookup.FindMihomoExecutables();
        foreach (var c in cores) core.Items.Add(c);
        if (core.Items.Count > 0) core.SelectedIndex = 0;

        group.Items.Clear();
        if (info == null) return;
        try {
            using (var proc = Process.Start(info("detect"))) {
                string output = proc.StandardOutput.ReadToEnd(); proc.WaitForExit();
                if (proc.ExitCode == 0 && !string.IsNullOrEmpty(output)) {
                    var res = new JavaScriptSerializer().Deserialize<DetectResult>(output);
                    if (res != null) {
                        if (!string.IsNullOrEmpty(res.profileName)) {
                            subInfo.Text = "当前在用订阅：" + res.profileName;
                            subInfo.ForeColor = Theme.Green;
                        }
                        if (res.groups != null) {
                            foreach (var g in res.groups) group.Items.Add(g);
                        }
                        if (!string.IsNullOrEmpty(res.suggestedGroup)) {
                            int idx = group.Items.IndexOf(res.suggestedGroup);
                            if (idx >= 0) group.SelectedIndex = idx;
                            else group.Text = res.suggestedGroup;
                        } else if (group.Items.Count > 0) {
                            group.SelectedIndex = 0;
                        }
                    }
                }
            }
        } catch { }
    }
    void PickCore() {
        using (var picker = new OpenFileDialog()) {
            picker.Title = "选择 Clash Party 的 Mihomo 内核";
            picker.Filter = "Mihomo|mihomo.exe;mihomo-alpha.exe;mihomo-smart.exe";
            if (picker.ShowDialog(this) == DialogResult.OK) core.Text = picker.FileName;
        }
    }
    void CreateOverride() {
        var exe = core.Text.Trim();
        if (!File.Exists(exe) || !Path.IsPathRooted(exe) || !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(exe), @"^mihomo(?:-alpha|-smart)?\.exe$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) {
            error.Text = "未检测到 Mihomo 内核，请先启动 Clash Party 后点“重新识别”，或手动选择文件。"; core.Focus(); return;
        }
        var name = group.Text.Trim();
        if (name.Contains("\"") || name.EndsWith("\\")) { error.Text = "请检查策略组名中的引号或末尾反斜杠。"; group.Focus(); return; }
        using (var proc = Process.Start(info("init \"" + exe + "\" \"" + name + "\""))) {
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
