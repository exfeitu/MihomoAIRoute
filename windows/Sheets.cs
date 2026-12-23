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
            catch(System.ComponentModel.Win32Exception){Tell(form,"无法打开本地目录","请在文件资源管理器中打开 %LOCALAPPDATA%\\MihomoAIRoute。");}
        });
        local.SetBounds(26,236,428,40);
        return form;
    }
}

internal sealed class BindSheet : Sheet {
    readonly TextBox core=new TextBox(),group=new TextBox();
    readonly Label error;
    readonly Func<string,ProcessStartInfo> info;
    internal BindSheet(Func<string,ProcessStartInfo> engine):base("绑定当前订阅",383,"生成覆写",true){
        info=engine;
        Theme.Label(this,"先在 Clash Party 中选中要监测的订阅，切换到规则模式。",Theme.Body,Theme.Quiet).SetBounds(26,62,428,28);
        Theme.Label(this,"Mihomo 内核",Theme.Medium,Theme.Ink).SetBounds(26,104,428,24);
        MakeField(core,134,334,"Mihomo 内核路径");
        var browse=new PaperButton(this,"选择文件","outline","",PickCore);
        browse.SetBounds(368,134,86,38);
        Theme.Label(this,"策略组名",Theme.Medium,Theme.Ink).SetBounds(26,186,428,24);
        MakeField(group,216,428,"订阅独有的策略组名");
        Theme.Label(this,"填写该订阅独有的组名。与订阅名相同时可留空。",Theme.Small,Theme.Quiet).SetBounds(26,259,428,24);
        error=Theme.Label(this,"",Theme.Small,Theme.Red);error.SetBounds(26,282,428,30);
        confirm.DialogResult=DialogResult.None;
        confirm.Click+=(s,e)=>CreateOverride();
        ActiveControl=core;
    }
    void MakeField(TextBox box,int y,int width,string accessible){
        var panel=new Panel{BackColor=Theme.Paper};
        Controls.Add(panel);panel.SetBounds(inset,y,width,38);
        panel.Paint+=(s,e)=>{
            e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Theme.Box(e.Graphics,panel.ClientRectangle,8,Theme.Surface,box.Focused?Theme.Clay:Theme.Line);
        };
        panel.Controls.Add(box);box.SetBounds(11,9,width-22,22);
        box.BorderStyle=BorderStyle.None;box.BackColor=Theme.Surface;box.ForeColor=Theme.Ink;
        box.AccessibleName=accessible;
        box.GotFocus+=(s,e)=>panel.Invalidate();
        box.LostFocus+=(s,e)=>panel.Invalidate();
    }
    void PickCore(){
        using(var picker=new OpenFileDialog()){
            picker.Title="选择 Clash Party 的 Mihomo 内核";
            picker.Filter="Mihomo|mihomo.exe;mihomo-alpha.exe;mihomo-smart.exe";
            if(picker.ShowDialog(this)==DialogResult.OK)core.Text=picker.FileName;
        }
    }
    void CreateOverride(){
        var exe=core.Text.Trim();
        if(!File.Exists(exe)||!Path.IsPathRooted(exe)||!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(exe),@"^mihomo(?:-alpha|-smart)?\.exe$",System.Text.RegularExpressions.RegexOptions.IgnoreCase)){
            error.Text="请选择 Clash Party 目录下的 Mihomo 内核。";core.Focus();return;
        }
        var name=group.Text.Trim();
        if(name.Contains("\"")||name.EndsWith("\\")){error.Text="请检查策略组名中的引号或末尾反斜杠。";group.Focus();return;}
        using(var proc=Process.Start(info("init \""+exe+"\" \""+name+"\""))){
            string result=proc.StandardOutput.ReadToEnd();proc.WaitForExit();
            if(proc.ExitCode!=0){
                error.Text="绑定失败，请检查当前订阅和策略组名。";
                try{
                    var response=new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,string>>(result);
                    if(response.ContainsKey("message"))error.Text=response["message"];
                }catch(ArgumentException){}catch(InvalidOperationException){}
                return;
            }
        }
        DialogResult=DialogResult.OK;
    }
}
