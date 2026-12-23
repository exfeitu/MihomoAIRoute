using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using System.Threading;

class RouteTray : Form {
    class NodeRow {
        public string name,loc,result,rounds;
        public int rank,ms,score;
        public bool ai;
    }
    class Record {
        public string time,kind;
        public int count,ai,gemini;
    }
    class MonitorUpdate {
        public string message,profile,updated,gemini,ai;
        public bool busy,paused;
        public int done,total;
        public NodeRow[] rows;
        public Record[] history;
    }
    static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MihomoAIRoute");
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    readonly NotifyIcon icon=new NotifyIcon();
    readonly Label status=new Label(),gem=new Label(),ai=new Label(),stamp=new Label();
    readonly ProgressBar bar=new ProgressBar();
    readonly ListView table=new ListView(),history=new ListView();
    readonly Button full=new Button(),top=new Button(),pause=new Button();
    readonly CheckBox auto=new CheckBox();
    readonly JavaScriptSerializer json=new JavaScriptSerializer();
    readonly bool quiet;
    Process child;
    bool exitRequested,paused;
    int oldCount=-1;
    static readonly Color Ink=Color.FromArgb(21,39,62),Accent=Color.FromArgb(0,111,105);
    static Font Face(float size, bool bold=false){return new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular);}
    static void Add(Control parent, Control control, int x,int y,int w,int h,string text){
        control.Bounds=new Rectangle(x,y,w,h);control.Text=text;parent.Controls.Add(control);
    }
    void ButtonStyle(Button b,string label,int x,int width,Action fn,bool primary=false){
        Add(this,b,x,185,width,36,label);b.FlatStyle=FlatStyle.Flat;
        b.FlatAppearance.BorderColor=primary?Accent:Color.FromArgb(203,214,222);
        b.ForeColor=primary?Color.White:Ink;b.BackColor=primary?Accent:Color.White;
        b.Click+=(s,e)=>fn();
    }
    void AddTable(TabControl tabs,ListView grid,string name,string[] titles,int[] widths){
        TabPage page=new TabPage(name);tabs.TabPages.Add(page);
        grid.View=View.Details;grid.FullRowSelect=true;grid.MultiSelect=false;grid.BorderStyle=BorderStyle.None;
        grid.Dock=DockStyle.Fill;grid.ForeColor=Ink;grid.HeaderStyle=ColumnHeaderStyle.Nonclickable;
        for(int i=0;i<titles.Length;i++)grid.Columns.Add(titles[i],widths[i]);
        page.Controls.Add(grid);
    }
    RouteTray(bool silent){
        quiet=silent; if(quiet){ShowInTaskbar=false;WindowState=FormWindowState.Minimized;}
        Text="Mihomo AI Route";ClientSize=new Size(994,674);StartPosition=FormStartPosition.CenterScreen;
        AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);Font=Face(9.5f);
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        BackColor=Color.FromArgb(245,248,251);ForeColor=Ink;
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        var title=new Label();Add(this,title,24,20,430,38,Text);title.Font=Face(17,true);
        Add(this,stamp,456,28,512,28,"");stamp.TextAlign=ContentAlignment.MiddleRight;
        Add(this,gem,24,70,467,58,"  Gemini   —");Add(this,ai,504,70,464,58,"  普通 AI   —");
        foreach(var lab in new[]{gem,ai}){
            lab.BackColor=Ink;lab.ForeColor=Color.White;lab.TextAlign=ContentAlignment.MiddleLeft;lab.Font=Face(11,true);lab.AutoEllipsis=true;
        }
        Add(this,status,24,141,940,25,"准备就绪");status.ForeColor=Accent;
        Add(this,bar,24,167,944,5,"");
        ButtonStyle(full,"全量检测",24,112,()=>Send("full"),true);
        ButtonStyle(top,"复测优先节点",146,135,()=>Send("top"));
        ButtonStyle(pause,"暂停",291,90,()=>Send(paused?"resume":"pause"));
        ButtonStyle(new Button(),"本地数据",391,110,()=>Process.Start("explorer.exe","\""+Home+"\""));
        Add(this,auto,840,188,135,30,"登录时启动");
        using(var key=Registry.CurrentUser.OpenSubKey(RunKey))auto.Checked=key!=null&&key.GetValue("MihomoAIRoute")!=null;
        auto.CheckedChanged+=(s,e)=>{
            using(var key=Registry.CurrentUser.CreateSubKey(RunKey)){
                if(auto.Checked)key.SetValue("MihomoAIRoute","\""+Application.ExecutablePath+"\" --tray");
                else key.DeleteValue("MihomoAIRoute",false);
            }
        };
        var tabs=new TabControl();Add(this,tabs,24,240,944,385,"");
        AddTable(tabs,table,"  节点排名  ",new[]{"顺位","节点","地区","AI","静态 ms","评分 ms","三轮合计 ms","结果"},new[]{52,227,56,48,79,78,210,152});
        AddTable(tabs,history,"  检测历史  ",new[]{"时间","类型","检测节点","AI 候选","Gemini 候选"},new[]{235,180,145,150,150});
        Add(this,new Label(),24,637,945,27,"分数越低越优先   ·   仅检测已选订阅   ·   每 6 小时复测优先节点   ·   每天 03:00 全量检测");
        var menu=new ContextMenuStrip();
        menu.Items.Add("打开面板",null,(s,e)=>OpenPanel());
        menu.Items.Add("全量检测",null,(s,e)=>Send("full"));
        menu.Items.Add("退出",null,(s,e)=>Quit());
        icon.Text=Text;icon.Icon=Icon;icon.ContextMenuStrip=menu;icon.DoubleClick+=(s,e)=>OpenPanel();icon.Visible=true;
        FormClosing+=(s,e)=>{
            if(e.CloseReason==CloseReason.UserClosing&&!exitRequested){e.Cancel=true;Hide();}
            else {Send("quit");icon.Dispose();}
        };
        Directory.CreateDirectory(Home);
        Load+=(s,e)=>BeginInvoke((Action)StartEngine);
        Shown+=(s,e)=>{if(quiet)Hide();};
    }
    void OpenPanel(){ShowInTaskbar=true;Show();WindowState=FormWindowState.Normal;Activate();}
    void Quit(){
        if(exitRequested)return;
        exitRequested=true;Send("quit");status.Text="正在停止，等待当前请求结束…";
        if(child==null||child.HasExited)Close();
    }
    ProcessStartInfo Info(string args){
        return new ProcessStartInfo(Path.Combine(Root,"node.exe"),"engine.cjs "+args){
            WorkingDirectory=Root,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8
        };
    }
    bool Setup(){
        using(var dialog=new OpenFileDialog()){
            dialog.Title="选择 Clash Party 的 mihomo.exe";dialog.Filter="Mihomo|mihomo.exe;mihomo-alpha.exe;mihomo-smart.exe";
            if(dialog.ShowDialog()!=DialogResult.OK)return false;
            string group=Microsoft.VisualBasic.Interaction.InputBox("输入当前订阅独有的策略组名，若组名与订阅名相同可留空。","绑定当前订阅","",-1,-1);
            if(group.Contains("\""))return false;
            using(var proc=Process.Start(Info("init \""+dialog.FileName+"\" \""+group+"\""))){
                string result=proc.StandardOutput.ReadToEnd();proc.WaitForExit();
                if(proc.ExitCode!=0){MessageBox.Show(result);return false;}
            }
            Process.Start("explorer.exe","\""+Home+"\"");
            MessageBox.Show("请将此目录的 MihomoAIRoute.js 导入 Clash Party 的本地 JavaScript 覆写，启用全局并重新应用。生效前程序只等待，不会改动配置。",Text);
            return true;
        }
    }
    void StartEngine(){
        try{
            if(!File.Exists(Path.Combine(Home,"state.json"))&&!Setup()){Quit();return;}
            child=new Process {StartInfo=Info("watch"),EnableRaisingEvents=true};
            child.OutputDataReceived+=(s,e)=>{
                if(e.Data==null||IsDisposed)return;
                try{var data=json.Deserialize<MonitorUpdate>(e.Data);BeginInvoke((Action)(()=>RefreshStatus(data)));}catch{}
            };
            child.Exited+=(s,e)=>{if(!IsDisposed)BeginInvoke((Action)(()=>{
                if(exitRequested)Close();else{status.Text="后台已停止，请退出后重启。";icon.Text="Mihomo AI Route · 已停止";}
            }));};
            child.Start();child.BeginOutputReadLine();
        }catch{child=null;status.Text="启动失败，请在解压后的完整目录中运行。";}
    }
    void Send(string cmd){
        try{if(child!=null&&!child.HasExited)child.StandardInput.WriteLine(cmd);}catch(InvalidOperationException){}catch(IOException){}
    }
    static string Number(int n){return n>0?n.ToString():"—";}
    void RefreshStatus(MonitorUpdate u){
        if(exitRequested)return;
        paused=u.paused;pause.Text=paused?"继续":"暂停";full.Enabled=top.Enabled=!paused&&!u.busy;
        stamp.Text=(u.profile??"")+"    上次完成  "+(u.updated??"—");
        gem.Text="   Gemini      "+(u.gemini??"—");ai.Text="   普通 AI      "+(u.ai??"—");
        status.Text=u.message+(u.total>0?"    "+u.done+" / "+u.total:"");
        bar.Maximum=Math.Max(u.total,1);bar.Value=Math.Min(u.done,bar.Maximum);
        if(u.busy&&oldCount>0)return;
        table.BeginUpdate();table.Items.Clear();
        foreach(var row in u.rows??new NodeRow[0]){
            var item=new ListViewItem(new[]{Number(row.rank),row.name,row.loc,row.ai?"✓":"—",Number(row.ms),Number(row.score),row.rounds,row.result});
            if(row.rank>0)item.ForeColor=Accent;
            if(table.Items.Count%2==1)item.BackColor=BackColor;
            table.Items.Add(item);
        }
        oldCount=table.Items.Count;table.EndUpdate();history.Items.Clear();
        foreach(var h in u.history??new Record[0])history.Items.Add(new ListViewItem(new[]{h.time,h.kind,h.count.ToString(),h.ai.ToString(),h.gemini.ToString()}));
    }
    [STAThread]
    static void Main(string[] args){
        bool first;
        using(var singleton=new Mutex(true,@"Local\MihomoAIRoute",out first)){
            if(!first){MessageBox.Show("程序正在运行，请双击系统托盘图标。");return;}
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new RouteTray(Array.IndexOf(args,"--tray")>=0));
        }
    }
}
