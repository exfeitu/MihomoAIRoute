using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

class RouteTray : Form {
    class NodeRow {
        public string name,loc,result,rounds;
        public int rank,ms,score;
        public bool ai;
        public string[] Values(){
            return new[]{Number(rank),name,loc,ai?"入选":"—",Number(ms),Number(score),rounds,result,"查看详情"};
        }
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
    readonly JavaScriptSerializer json=new JavaScriptSerializer();
    readonly NotifyIcon icon=new NotifyIcon();
    readonly ToolTip hint=new ToolTip();
    readonly RouteGrid table,history;
    readonly Label title,profile,gemTitle,aiTitle,gem,ai,stamp,status,empty;
    readonly PaperButton full,top,settings,pause,nodes,records,filter;
    readonly ContextMenuStrip filters=Theme.Menu(),tray=Theme.Menu();
    readonly ToolStripMenuItem trayScan,trayTop,trayPause;
    readonly string[] modes={"全部节点","Gemini 候选","普通 AI 候选","未入选"};
    NodeRow[] shown=new NodeRow[0];
    MonitorUpdate current=new MonitorUpdate();
    Process child;
    bool exitRequested,paused,stopped,showHistory;
    int mode;
    string lastRows,lastHistory;

    internal RouteTray(bool silent){
        Text="Mihomo AI Route";
        if(silent){ShowInTaskbar=false;WindowState=FormWindowState.Minimized;}
        AutoScaleMode=AutoScaleMode.None;Font=Theme.Body;
        BackColor=Theme.Paper;ForeColor=Theme.Ink;
        DoubleBuffered=true;ResizeRedraw=true;
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition=FormStartPosition.CenterScreen;
        MinimumSize=new Size(546,470);
        var space=Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize=new Size(Math.Min(1060,space.Width-44),Math.Min(722,space.Height-72));

        title=Theme.Label(this,Text,Theme.Brand,Theme.Ink);
        profile=Theme.Label(this,"",Theme.Body,Theme.Quiet);
        top=new PaperButton(this,"复测优先节点","outline","",()=>Send("top"));
        full=new PaperButton(this,"全量检测","primary","scan",()=>Send("full"));
        settings=new PaperButton(this,"","plain","more",Settings);
        settings.AccessibleName="监测设置与本地数据";
        hint.SetToolTip(settings,"监测设置与本地数据");
        hint.SetToolTip(top,"复测 Gemini 优先候选");
        gemTitle=Theme.Label(this,"Gemini",Theme.Small,Theme.Quiet);
        aiTitle=Theme.Label(this,"普通 AI",Theme.Small,Theme.Quiet);
        gem=Theme.Label(this,"—",Theme.Em,Theme.Ink);
        ai=Theme.Label(this,"—",Theme.Em,Theme.Ink);

        nodes=new PaperButton(this,"节点排名","tab","",()=>SelectPage(false));
        records=new PaperButton(this,"检测历史","tab","",()=>SelectPage(true));
        nodes.Active=true;
        filter=new PaperButton(this,modes[0],"outline","down",()=>filters.Show(filter,new Point(0,filter.Height+3)));
        for(int i=0;i<modes.Length;i++){
            int pick=i;
            Theme.Item(filters,modes[pick],()=>FilterBy(pick));
        }
        table=new RouteGrid(this,false);history=new RouteGrid(this,true);
        table.Details=ShowDetails;history.Hide();
        empty=Theme.Label(this,"正在读取监测状态…",Theme.Body,Theme.Quiet);
        empty.TextAlign=ContentAlignment.MiddleCenter;

        status=Theme.Label(this,"正在启动…",Theme.Small,Theme.Quiet);
        stamp=Theme.Label(this,"",Theme.Small,Theme.Quiet);
        stamp.TextAlign=ContentAlignment.MiddleRight;
        pause=new PaperButton(this,"暂停","plain","pause",TogglePause);
        pause.Enabled=full.Enabled=top.Enabled=false;

        Theme.Item(tray,"打开面板",OpenPanel);
        trayScan=Theme.Item(tray,"全量检测",()=>Send("full"));
        trayTop=Theme.Item(tray,"复测优先节点",()=>Send("top"));
        trayPause=Theme.Item(tray,"暂停监测",TogglePause);
        Theme.Item(tray,"监测设置",()=>{OpenPanel();Settings();});
        tray.Items.Add(new ToolStripSeparator());
        Theme.Item(tray,"退出",Quit);
        trayScan.Enabled=trayTop.Enabled=trayPause.Enabled=false;
        icon.Text=Text;icon.Icon=Icon;icon.ContextMenuStrip=tray;
        icon.DoubleClick+=(s,e)=>OpenPanel();
        FormClosing+=(s,e)=>{
            if(e.CloseReason==CloseReason.UserClosing&&!exitRequested){e.Cancel=true;Hide();}
            else {Send("quit");icon.Visible=false;}
        };
        Load+=(s,e)=>{
            icon.Visible=true;
            BeginInvoke((Action)StartEngine);
        };
        Shown+=(s,e)=>{if(silent)Hide();};
        SizeChanged+=(s,e)=>Arrange();
        Arrange();
    }
    protected override void Dispose(bool disposing){
        if(disposing){
            icon.Dispose();hint.Dispose();filters.Dispose();tray.Dispose();
            if(child!=null)child.Dispose();
        }
        base.Dispose(disposing);
    }
    void Arrange(){
        if(WindowState==FormWindowState.Minimized)return;
        int w=ClientSize.Width,h=ClientSize.Height;
        bool small=w<750;
        int l=small?15:26,r=w-l,half=w/2;
        SuspendLayout();
        title.SetBounds(l+35,13,222,39);
        settings.SetBounds(r-36,15,36,36);
        full.SetBounds(r-152,15,110,36);
        top.SetBounds(r-(small?230:290),15,small?70:130,36);
        top.Text=small?"复测":"复测优先节点";top.AccessibleName="复测优先节点";
        profile.SetBounds(l+265,15,Math.Max(0,top.Left-l-277),36);
        profile.Visible=!small;
        gemTitle.SetBounds(l+3,76,half-l-17,21);
        aiTitle.SetBounds(half+20,76,half-l-20,21);
        gem.SetBounds(gemTitle.Left,99,gemTitle.Width,29);
        ai.SetBounds(aiTitle.Left,99,aiTitle.Width,29);
        nodes.SetBounds(l-5,143,118,44);records.SetBounds(nodes.Right+1,143,98,44);
        filter.SetBounds(r-140,146,140,34);
        table.SetBounds(l,187,w-2*l,table.RowCount>0?h-239:36);
        history.SetBounds(l,187,w-2*l,history.RowCount>0?h-239:36);
        empty.SetBounds(l+14,table.Top+42,table.Width-28,Math.Max(58,h-295));
        pause.SetBounds(r-79,h-43,80,34);
        stamp.SetBounds(pause.Left-245,h-43,234,34);
        stamp.Visible=!small;
        status.SetBounds(l+17,h-43,(small?pause.Left:stamp.Left)-l-23,34);
        ResumeLayout();
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        if(table==null)return;
        var g=e.Graphics;
        int l=table.Left,w=ClientSize.Width,h=ClientSize.Height;
        Theme.Glyph(g,"route",l,20,Theme.Clay);
        using(var p=new Pen(Theme.Line)){
            g.DrawLine(p,0,64,w,64);
            g.DrawLine(p,w/2,81,w/2,126);
            g.DrawLine(p,l,186,w-l,186);
            g.DrawLine(p,0,h-51,w,h-51);
        }
        if(current.busy&&current.total>0){
            using(var p=new Pen(Theme.Clay,3))g.DrawLine(p,0,h-51,w*current.done/current.total,h-51);
        }
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using(var b=new SolidBrush(status.ForeColor))g.FillEllipse(b,l+1,h-30,8,8);
    }
    void Settings(){using(var dialog=Sheet.Settings(Home,RunKey))dialog.ShowDialog(this);}
    void OpenPanel(){ShowInTaskbar=true;Show();WindowState=FormWindowState.Normal;Activate();}
    void Quit(){
        if(exitRequested)return;
        exitRequested=true;Send("quit");status.Text="等待当前请求结束…";
        trayScan.Enabled=trayTop.Enabled=trayPause.Enabled=full.Enabled=top.Enabled=pause.Enabled=false;
        if(child==null||child.HasExited)Close();
    }
    void TogglePause(){Send(paused?"resume":"pause");}
    void SelectPage(bool log){
        showHistory=log;
        records.Active=log;nodes.Active=!log;
        records.AccessibleName=log?"检测历史，当前页":"检测历史";
        nodes.AccessibleName=log?"节点排名":"节点排名，当前页";
        table.Visible=filter.Visible=!log;history.Visible=log;
        UpdateEmpty();
    }
    void FilterBy(int choice){
        if(mode==choice)return;
        mode=choice;filter.Text=modes[mode];
        RenderRows(true);filter.Focus();
    }
    void ShowDetails(int index){
        if(index>=shown.Length)return;
        var r=shown[index];
        using(var dialog=Sheet.Details(r.name,r.loc,r.ai?"入选":"未入选",r.rank>0?r.rank.ToString():"未入选",
            Duration(r.ms),Duration(r.score),r.rounds=="—"?"—":r.rounds+" ms",r.result))dialog.ShowDialog(this);
    }
    void UpdateEmpty(){
        if(WindowState!=FormWindowState.Minimized){
            table.Height=table.RowCount==0?36:ClientSize.Height-239;
            history.Height=history.RowCount==0?36:ClientSize.Height-239;
        }
        empty.Visible=(showHistory?history:table).RowCount==0;
        if(showHistory)empty.Text="还没有检测记录。完成一次检测后，结果会显示在这里。";
        else if(current.rows!=null&&current.rows.Length>0)empty.Text="没有符合条件的节点。选择“全部节点”查看完整列表。";
        else if(current.busy)empty.Text="正在检测线路，完成后会显示节点排名。";
        else if(stopped)empty.Text="请从托盘菜单退出，然后重新启动程序。";
        else if(current.message!=null)empty.Text=paused?"继续监测后将检查当前订阅。":current.message;
    }

    ProcessStartInfo Info(string args){
        return new ProcessStartInfo(Path.Combine(Root,"node.exe"),"engine.cjs "+args){
            WorkingDirectory=Root,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8
        };
    }
    bool Setup(){
        OpenPanel();
        using(var setup=new BindSheet(Info))if(setup.ShowDialog(this)!=DialogResult.OK)return false;
        using(var note=Sheet.Note("导入全局覆写","在 Clash Party 中导入本地文件 MihomoAIRoute.js。\r\n启用全局覆写并重新应用配置，监测将自动开始。","打开目录",true)){
            if(note.ShowDialog(this)==DialogResult.OK)Process.Start("explorer.exe","\""+Home+"\"");
        }
        return true;
    }
    void StartEngine(){
        try{
            Directory.CreateDirectory(Home);
            if(!File.Exists(Path.Combine(Home,"state.json"))&&!Setup()){Quit();return;}
            child=new Process {StartInfo=Info("watch"),EnableRaisingEvents=true};
            child.OutputDataReceived+=(s,e)=>{
                if(e.Data==null||IsDisposed)return;
                try{
                    var data=json.Deserialize<MonitorUpdate>(e.Data);
                    if(data!=null)BeginInvoke((Action)(()=>RefreshStatus(data)));
                }catch(ArgumentException){}catch(InvalidOperationException){}
            };
            child.Exited+=(s,e)=>{
                if(!IsDisposed)BeginInvoke((Action)(()=>{
                    if(exitRequested)Close();else Stopped("后台已停止，请从托盘退出后重启。");
                }));
            };
            child.Start();child.BeginOutputReadLine();
        }catch{
            child=null;
            Stopped("启动失败，请检查程序目录中的 node.exe 和 engine.cjs。");
        }
    }
    void Stopped(string reason){
        stopped=true;
        RefreshStatus(new MonitorUpdate{message=reason});
        icon.Text=Text+" · 已停止";
    }
    void Send(string cmd){
        try{if(child!=null&&!child.HasExited)child.StandardInput.WriteLine(cmd);}
        catch(InvalidOperationException){}catch(IOException){}
    }
    static string Number(int n){return n>0?n.ToString():"—";}
    static string Duration(int n){return n>0?n+" ms":"—";}
    void RenderRows(bool reset){
        var rows=current.rows??new NodeRow[0];
        string version=json.Serialize(rows);
        if(reset||version!=lastRows){
            lastRows=version;
            shown=rows.Where(x=>mode==0||mode==1&&x.rank>0||mode==2&&x.ai||mode==3&&!x.ai).ToArray();
            table.Replace(shown.Select(r=>r.Values()).ToArray(),shown.Select(r=>r.name).ToArray(),reset);
        }
        var log=current.history??new Record[0];
        string logVersion=json.Serialize(log);
        if(lastHistory!=logVersion){
            lastHistory=logVersion;
            history.Replace(log.Select(r=>new[]{r.time,r.kind,r.count.ToString(),r.ai.ToString(),r.gemini.ToString()}).ToArray(),
                log.Select(r=>r.time).ToArray(),false);
        }
        nodes.Text="节点排名  "+rows.Length;
        gemTitle.Text="Gemini"+(current.rows==null?"":"   ·   "+rows.Count(x=>x.rank>0)+" 个候选");
        aiTitle.Text="普通 AI"+(current.rows==null?"":"   ·   "+rows.Count(x=>x.ai)+" 个候选");
        UpdateEmpty();
    }
    void RefreshStatus(MonitorUpdate u){
        if(exitRequested)return;
        current=u;paused=u.paused;
        pause.Text=paused?"继续":"暂停";pause.Glyph=paused?"play":"pause";
        trayPause.Text=paused?"继续监测":"暂停监测";
        trayPause.Enabled=pause.Enabled=!stopped;
        trayScan.Enabled=trayTop.Enabled=full.Enabled=top.Enabled=!paused&&!u.busy&&!stopped&&u.rows!=null;
        profile.Text=u.profile??"";
        stamp.Text=String.IsNullOrEmpty(u.updated)||u.updated=="—"?"":"上次完成  "+u.updated;
        gem.Text=u.gemini??"—";ai.Text=u.ai??"—";
        string message=u.message??"正在启动…";
        status.Text=message+(u.total>0?"    "+u.done+" / "+u.total:"");
        status.ForeColor=paused||u.busy?Theme.Clay:message.StartsWith("正在监测")||message.StartsWith("已更新")?Theme.Green:Theme.Red;
        if(u.rows==null&&!u.busy)status.Text=stopped?"监测已停止":"等待监测条件就绪";
        if(paused&&!message.StartsWith("已暂停"))status.Text="已暂停监测";
        hint.SetToolTip(status,status.Text);
        hint.SetToolTip(pause,(paused?"继续":"暂停")+"监测");
        hint.SetToolTip(gem,gem.Text);hint.SetToolTip(ai,ai.Text);
        RenderRows(false);
        Invalidate();
    }
    [STAThread]
    static void Main(string[] args){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        bool first;
        using(var singleton=new Mutex(true,@"Local\MihomoAIRoute",out first)){
            if(!first){Sheet.Tell(null,"监测程序已在运行","双击系统托盘中的 Mihomo AI Route 图标即可打开面板。");return;}
            Application.Run(new RouteTray(Array.IndexOf(args,"--tray")>=0));
        }
    }
}
