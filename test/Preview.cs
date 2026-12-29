using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;

// Render the real controls with synthetic data. Never run the application Load handler.
class Preview : RouteTray {
    Preview():base(false){}
    protected override void OnLoad(EventArgs e){}
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static readonly Type App=typeof(RouteTray);
    static string output;
    T Read<T>(string key){return (T)App.GetField(key,Flags).GetValue(this);}
    void Call(string method,object arg){App.GetMethod(method,Flags).Invoke(this,new object[]{arg});}
    static void Require(bool ok,string msg){if(!ok)throw new Exception(msg);}
    static void Open(Form form){
        form.StartPosition=FormStartPosition.Manual;
        form.Location=new Point(-30000,-30000);
        form.ShowInTaskbar=false;
        form.Show();Application.DoEvents();
    }
    static void RenderShot(Control c,string name){
        Console.WriteLine("Rendering " + name);
        Application.DoEvents();c.Refresh();
        using(var bitmap=new Bitmap(c.Width,c.Height)){
            c.DrawToBitmap(bitmap,new Rectangle(0,0,c.Width,c.Height));
            if(c is Form){
                var f=(Form)c;
                var client=f.RectangleToScreen(f.ClientRectangle);
                client.Offset(-f.Left,-f.Top);
                // A non-interactive desktop can report off-screen coordinates outside the bitmap.
                // Keep the full frame in that case. GDI+ reports an invalid crop as OutOfMemory.
                if(new Rectangle(Point.Empty,bitmap.Size).Contains(client) && client.Width>0 && client.Height>0){
                    using(var crop=bitmap.Clone(client,bitmap.PixelFormat)){
                        crop.Save(Path.Combine(output,name+".png"));
                    }
                    return;
                }
            }
            bitmap.Save(Path.Combine(output,name+".png"));
        }
    }
    void Data(int count,bool busy=false,bool paused=false,bool fail=false,bool swap=false){
        var names=new[]{"🇯🇵日本 · 东京 01","🇯🇵 日本 · 大阪 02","🇺🇸美国 · 洛杉矶 03","🇰🇷韩国 · 首尔 01","🇸🇬 新加坡 · 滨海 02","加拿大 · 温哥华 01","澳大利亚 · 悉尼 07","日本 · 东京 04","荷兰 · 阿姆斯特丹 01","德国 · 法兰克福 02","韩国 · 首尔 05","英国 · 伦敦 01","新加坡 · 滨海 09"};
        var region=new[]{"JP","JP","US","KR","SG","CA","AU","JP","NL","DE","KR","GB","SG"};
        var rows=Enumerable.Range(0,count).Select(i=>new {
            name=i<names.Length?names[i]:"日本 · 东京高速测试线路，长名称自动省略和完整详情 "+i,
            rank=i<6?i+1:0,ai=i<10,loc=region[i%region.Length],ms=i<10?85+i*17:0,
            score=i<6?2080+i*311:0,rounds=i<6?(1860+i*333)+" / "+(1982+i*312)+" / "+(2150+i*373):"—",
            result=i<6?"三轮通过":i<8?"应用页异常":i<10?"仅基础通过":i==10?"地区不符":"仅基础检查"
        }).ToArray();
        if(swap)Array.Reverse(rows);
        var log=Enumerable.Range(0,count==0?0:5).Select(i=>new {
            time="2026-12-23 "+(16-i).ToString("00")+":15:03",kind=i%2==0?"全量检测":"增量检测",count=i%2==0?count:2,ai=10,gemini=6
        });
        string headline=fail?"请先导入并全局启用生成的覆写，或检查覆写是否已被修改":busy?"全量检测":paused?"已暂停监测":"正在监测 · 下次全量检测 12-26 03:00";
        var state=new {busy,paused,profile=fail?"":"示例订阅",updated=fail?"—":"2026-12-23 16:15:03",
            gemini=count>0?names[0]:"—",ai=count>0?names[0]:"—",gpt=true,rows=fail?null:rows,history=log,message=headline,done=busy?17:0,total=busy?42:0};
        var js=new JavaScriptSerializer();
        Call("RefreshStatus",js.Deserialize(js.Serialize(state),App.GetNestedType("MonitorUpdate",Flags)));
        Application.DoEvents();
    }
    void CheckSize(){
        var grid=Read<RouteGrid>("table");
        int total=grid.Columns.Cast<DataGridViewColumn>().Where(c=>c.Visible).Sum(c=>c.Width);
        Require(total<=grid.ClientSize.Width+2,"horizontal overflow");
        Require(grid.RowTemplate.Height==Ui.Px(40),"row DPI mismatch");
        Require(grid.Columns[4].Visible,"latency missing at narrow width");
        var gem=Read<OutletButton>("gem");
        var ai=Read<OutletButton>("ai");
        Require(gem.Visible && ai.Visible && gem.Right<=ai.Left && gem.Bottom<=grid.Top,"outlet layout");
        var label=Read<Control>("title");
        Require(label.Right<=Read<Control>("top").Left,"title overlap");
        Require(TextRenderer.MeasureText(label.Text,label.Font).Width<=label.Width,"title clipped");
        Require(Read<Control>("traffic").Right<=Read<Control>("filter").Left,"filters overlap");
        Require(Read<Control>("status").Right<Read<Control>("pause").Left,"footer overlap");
        var visible=new[]{"title","profile","records","nodes","traffic","top","full","filter","fold","settings","appearance","gem","ai","status","pause","stamp"}
          .Select(name=>Read<Control>(name)).Where(c=>c.Visible).ToArray();
        foreach(var button in visible)
            Require(ClientRectangle.Contains(button.Bounds) && !visible.Any(c=>c!=button&&button.Bounds.IntersectsWith(c.Bounds)),
                "layout overlap at "+ClientSize+" "+button.Text);
    }
    void CheckMeterEncoding(){
        var start=(ProcessStartInfo)App.GetMethod("Info",Flags).Invoke(this,new object[]{"watch"});
        start.FileName="node.exe";
        start.Arguments="-e \"process.stdin.pipe(process.stdout)\"";
        var field=App.GetField("child",Flags);
        using(var echo=Process.Start(start)){
            field.SetValue(this,echo);
            try{
                const string name="示例·Link 🇯🇵";
                Call("SendMeterQuery",new Dictionary<string,object>{{"sub",name}});
                var reply=echo.StandardOutput.ReadLineAsync();
                Require(reply.Wait(5000),"engine input not flushed");
                Call("Send","quit");
                echo.StandardInput.Close();
                Require(echo.WaitForExit(5000),"engine pipe timeout");
                var data=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(reply.Result);
                var args=(Dictionary<string,object>)data["params"];
                Require((string)args["sub"]==name && echo.StandardOutput.ReadLine()=="quit","UTF-8 engine input");
            }finally{field.SetValue(this,null);}
        }
    }
    static double Luminance(Color c){
        Func<double,double> linear=v=>v<=0.04045?v/12.92:Math.Pow((v+0.055)/1.055,2.4);
        return 0.2126*linear(c.R/255.0)+0.7152*linear(c.G/255.0)+0.0722*linear(c.B/255.0);
    }
    static double Contrast(Color a,Color b){
        double ratio=(Luminance(a)+0.05)/(Luminance(b)+0.05);
        return Math.Max(ratio,1/ratio);
    }
    static void CheckPalette(){
        foreach(Color bg in new[]{Theme.Paper,Theme.Sidebar,Theme.Sand,Theme.Selected,Theme.Warm,Theme.Surface}){
            Require(Contrast(Theme.Ink,bg)>=4.5 && Contrast(Theme.Quiet,bg)>=4.5,"text contrast");
            Require(Contrast(Theme.Clay,bg)>=4.5,"accent contrast");
        }
        Require(Contrast(Theme.Paper,Theme.Primary)>=4.5,"primary button contrast");
    }
    static void CheckChart(){
        Require(Contrast(Theme.UploadBar,Theme.DownloadBar)>=3,"stack contrast");
        foreach(Color fill in new[]{Theme.UploadBar,Theme.DownloadBar})
            Require(Contrast(fill,Theme.Paper)>=3,"bar contrast");
        foreach(Color ink in new[]{Theme.UploadText,Theme.DownloadText})
            Require(Contrast(ink,Theme.Paper)>=4.5,"metric contrast");
        using(var chart=new TrafficChart()){
            var bins=Enumerable.Range(0,24).Select(i=>new MeterTrendBin{label=i.ToString("00")+":00",ts=i*3600}).ToArray();
            foreach(int i in new[]{0,9,10,11,23}){bins[i].d=132;bins[i].u=528;}
            bins[15].u=1;bins[16].d=1;bins[17].u=bins[17].d=1;
            chart.SetBins(bins);
            foreach(int width in new[]{581,247,414}){
                chart.Size=Ui.Size(width,116);
                using(var bmp=new Bitmap(chart.Width,chart.Height)){
                    chart.DrawToBitmap(bmp,chart.ClientRectangle);
                    if(width==581)bmp.Save(Path.Combine(output,Theme.Dark?"traffic-stack-dark.png":"traffic-stack.png"));
                    var plot=(Rectangle)typeof(TrafficChart).GetProperty("Plot",Flags).GetValue(chart,null);
                    int y0=Ui.Px(12),y1=Ui.Px(86);
                    int runs=0,peakX=0,smallUp=0,smallDown=0,smallStack=0;
                    bool prev=false;
                    for(int x=0;x<bmp.Width;x++){
                        bool blue=bmp.GetPixel(x,y0).ToArgb()==Theme.UploadBar.ToArgb();
                        bool green=bmp.GetPixel(x,y1).ToArgb()==Theme.DownloadBar.ToArgb();
                        Require(blue==green,"upload/download edges differ at x="+x+" width="+width);
                        if(blue && !prev)runs++;
                        if(blue && runs==3)peakX=x;
                        int bottom=bmp.GetPixel(x,plot.Bottom-1).ToArgb();
                        if(bottom==Theme.UploadBar.ToArgb())smallUp++;
                        if(!green && bottom==Theme.DownloadBar.ToArgb()){
                            int top=bmp.GetPixel(x,plot.Bottom-2*Ui.Px(2)).ToArgb();
                            if(top==Theme.UploadBar.ToArgb())smallStack++;
                            else smallDown++;
                        }
                        prev=blue;
                    }
                    Require(smallUp>0 && smallUp==smallDown && smallStack==smallDown,"small upload/download bars missing or uneven");
                    Require(runs==5,"missing stacked column");
                    int seam=0;
                    for(int y=y0;y<=y1;y++){
                        int color=bmp.GetPixel(peakX,y).ToArgb();
                        if(color==Theme.Paper.ToArgb())seam++;
                        else Require(color==(seam==0?Theme.UploadBar:Theme.DownloadBar).ToArgb(),"unexpected stack boundary");
                    }
                    Require(seam==Ui.Px(1),"wrong separator thickness");
                    var move=typeof(TrafficChart).GetMethod("OnMouseMove",Flags);
                    move.Invoke(chart,new object[]{new MouseEventArgs(MouseButtons.None,0,peakX,y0,0)});
                    Require((int)typeof(TrafficChart).GetField("hoverIndex",Flags).GetValue(chart)==10,"wrong hour on hover");
                    if(width==581)RenderShot(chart,Theme.Dark?"traffic-stack-dark-hover":"traffic-stack-hover");
                    typeof(TrafficChart).GetMethod("OnMouseLeave",Flags).Invoke(chart,new object[]{EventArgs.Empty});
                }
            }
        }
    }
    static void CheckChartZoom(){
        using(var host=new Form())
        using(var panel=new TrafficPanel(host)){
            panel.Size=Ui.Size(1028,560);
            var chart=panel.Controls.OfType<TrafficChart>().Single();
            var type=typeof(TrafficChart);
            var data=Enumerable.Range(0,24).Select(i=>new MeterTrendBin{ts=i*3600,label=i.ToString("00")+":00",d=78,u=24}).ToArray();
            chart.SetBins(data);
            panel.RequestQuery();
            long today=chart.FromSec, end=chart.ToSec;
            var plot=(Rectangle)type.GetProperty("Plot",Flags).GetValue(chart,null);
            int x=plot.Left+plot.Width*3/8, y=plot.Top+10;
            Func<double> anchor=()=>chart.FromSec+(double)(chart.ToSec-chart.FromSec)*(x-plot.Left)/plot.Width;
            Action<int> wheel=delta=>{
                var e=new HandledMouseEventArgs(MouseButtons.None,0,x,y,delta);
                type.GetMethod("OnMouseWheel",Flags).Invoke(chart,new object[]{e});
                Require(e.Handled,"chart did not consume wheel");
            };
            double at=anchor();
            wheel(60);
            Require(chart.FromSec==today,"partial tick");
            wheel(60);
            Require(chart.SpanMinutes==720 && Math.Abs(anchor()-at)<=150,"zoom anchor moved");
            wheel(-120);
            Require(chart.FromSec==today && chart.ToSec==end,"wheel out did not reset");
            wheel(-360);
            Require(chart.SpanMinutes==7*1440 && chart.ToSec==end,"cannot zoom past today");
            long week=chart.FromSec;
            panel.OnQuery=q=>Require((long)q["fromSec"]==week && (long)q["toSec"]==end,"query ignored chart");
            panel.RequestQuery();
            panel.OnQuery=null;
            chart.SetBins(data);
            Require(chart.FromSec==week && chart.ToSec==end,"refresh moved range");
            wheel(-240);
            Require(chart.SpanMinutes==30*1440,"month zoom");
            wheel(-6000);
            Require(chart.SpanMinutes==90*1440,"retention limit");
            wheel(6000);
            Require(chart.SpanMinutes==15,"minimum window");
            long left=chart.FromSec;
            x=plot.Left;wheel(-120);
            Require(chart.FromSec==left,"left edge drift");
            type.GetMethod("OnMouseDown",Flags).Invoke(chart,new object[]{new MouseEventArgs(MouseButtons.Left,1,x,y,0)});
            type.GetMethod("OnMouseMove",Flags).Invoke(chart,new object[]{new MouseEventArgs(MouseButtons.Left,0,x+plot.Width*10000,y,0)});
            chart.Capture=false;
            Require(TrafficChart.Local(chart.FromSec)==DateTime.Today.AddDays(-89),"pan beyond earliest date");
            type.GetMethod("OnMouseDown",Flags).Invoke(chart,new object[]{new MouseEventArgs(MouseButtons.Left,2,x,y,0)});
            Require(chart.FromSec==today && chart.ToSec==end,"double click reset");
            x=plot.Right;wheel(360);
            Require(chart.ToSec==end,"right edge drift");
            chart.SetBins(new MeterTrendBin[0]);
            wheel(-6000);
            Require(chart.SpanMinutes==90*1440,"empty range cannot zoom back");
        }
    }
    static void CheckChartPan(TrafficPanel panel) {
        var type=typeof(TrafficChart);
        var chart=panel.Controls.OfType<TrafficChart>().Single();
        var rect=(Rectangle)type.GetProperty("Plot",Flags).GetValue(chart,null);
        int x=rect.Left+rect.Width/2, shift=rect.Width/5;
        Action<string,int> mouse=(name,pos)=>type.GetMethod("OnMouse"+name,Flags).Invoke(chart,
            new object[]{new MouseEventArgs(MouseButtons.Left,1,pos,10,0)});
        Action<int> scroll=delta=>{
            Point pt=chart.PointToScreen(new Point(x,12));
            var msg=Message.Create(chart.Handle,0x020e,(IntPtr)(delta<<16),(IntPtr)((pt.Y<<16)|(pt.X&65535)));
            type.GetMethod("WndProc",Flags).Invoke(chart,new object[]{msg});
        };
        Action<int,int> touch=(msg,pos)=>type.GetMethod("TouchPan",Flags).Invoke(chart,new object[]{msg,7u,pos,false});
        Action refresh=()=>{
            panel.RequestQuery();
            DateTime first=TrafficChart.Local(chart.FromSec);
            var data=Enumerable.Range(0,30).Select(i=>{
                var day=first.AddDays(i*3);
                return new MeterTrendBin{ts=new DateTimeOffset(day).ToUnixTimeSeconds(),label=day.ToString("MM-dd"),
                    d=day.Date==DateTime.Today.AddDays(-2)?2500:0,u=day.Date==DateTime.Today.AddDays(-2)?1450:0};
            }).ToArray();
            chart.SetBins(data,3*86400);
        };
        long today=chart.FromSec;
        mouse("Down",x);mouse("Move",x+rect.Width/10);mouse("Up",x+rect.Width/10);
        Require(chart.FromSec<today && today-chart.FromSec<6*3600,"short drag stuck in day view");
        chart.ResetRequested();
        type.GetMethod("OnMouseWheel",Flags).Invoke(chart,new object[]{new HandledMouseEventArgs(MouseButtons.None,0,x,10,-1200)});
        refresh();
        long start=chart.FromSec;
        mouse("Down",x);
        mouse("Move",x-Ui.Px(3));
        Require((int)type.GetMethod("Offset",Flags).Invoke(chart,new object[]{rect})==-Ui.Px(3),"missing immediate drag feedback");
        mouse("Move",x-shift);mouse("Up",x-shift);
        Require(!chart.Capture && chart.FromSec>start && chart.SpanMinutes==90*1440,"90-day drag locked");
        refresh();RenderShot(chart,"traffic-pan");
        long moved=chart.FromSec;
        mouse("Move",x+shift);
        Require(chart.FromSec==moved,"drag continued after release");
        mouse("Down",x);mouse("Move",x+shift);mouse("Up",x+shift);
        Require(chart.FromSec==start,"reverse drag drift");
        for(int i=0;i<12;i++)scroll(-10);
        Require(chart.FromSec<start && chart.SpanMinutes==90*1440,"touchpad deltas lost");
        scroll(120);
        Require(chart.FromSec==start,"touchpad direction");
        touch(0x0246,x);touch(0x0245,x-shift);touch(0x0247,x-shift);
        Require(chart.FromSec==moved,"touch pan differs from mouse");
        touch(0x0246,x);touch(0x024c,x);touch(0x0245,x+shift);
        Require(chart.FromSec==moved,"lost touch capture");
        mouse("Down",x);mouse("Move",x+rect.Width*2);mouse("Up",x+rect.Width*2);
        Require(TrafficChart.Local(chart.FromSec)==DateTime.Today.AddDays(-134),"90-day left boundary");
        refresh();RenderShot(chart,"traffic-pan-left");
        mouse("Down",x);mouse("Move",x-rect.Width*2);mouse("Up",x-rect.Width*2);
        Require(TrafficChart.Local(chart.ToSec)==DateTime.Today.AddDays(46),"90-day right boundary");
        chart.ResetRequested();
        Require(chart.FromSec==today,"reset after touch");
    }
    static void ScrollMouse(PaperScrollBar bar, string action, int y) {
        var args = new MouseEventArgs(MouseButtons.Left, 1, 1, y, 0);
        typeof(PaperScrollBar).GetMethod("OnMouse" + action, Flags).Invoke(bar, new object[]{args});
    }
    static void CheckScroll(PaperScrollBar bar, Func<int> position, int last) {
        Application.DoEvents();
        Require(bar.Visible && bar.Width >= Ui.Px(14), "missing scrollbar or narrow target "+bar.Bounds+" "+bar.Visible+" "+last);
        Require(Contrast(Theme.Paper, Theme.ScrollThumb) >= 3, "scroll thumb too faint");
        int slim = bar.Thumb.Width, top = bar.Thumb.Top;
        ScrollMouse(bar,"Enter",top);
        Require(bar.Thumb.Width > slim, "scroll hover");
        ScrollMouse(bar,"Down",top+2);
        ScrollMouse(bar,"Move",bar.Height+10);
        ScrollMouse(bar,"Up",bar.Height+10);
        Require(position()==last, "drag to bottom " + position() + "/" + last);
        ScrollMouse(bar,"Move",0);
        Require(position()==last,"drag continued after mouse up");
        ScrollMouse(bar,"Down",bar.Thumb.Top+2);
        ScrollMouse(bar,"Move",-10);
        ScrollMouse(bar,"Up",-10);
        Require(position()==0,"drag to top");
        if (SystemInformation.MouseWheelScrollLines != 0) {
            var wheel = new HandledMouseEventArgs(MouseButtons.None,0,1,top,-120);
            typeof(PaperScrollBar).GetMethod("OnMouseWheel",Flags).Invoke(bar,new object[]{wheel});
            Require(wheel.Handled && position()>0 && bar.Thumb.Top>top,"scroll wheel");
            ScrollMouse(bar,"Down",bar.Thumb.Top+2);
            ScrollMouse(bar,"Move",-10);
            ScrollMouse(bar,"Up",-10);
        }
        ScrollMouse(bar,"Down",bar.Height-1);
        ScrollMouse(bar,"Up",bar.Height-1);
        Require(position()>0,"track click");
        ScrollMouse(bar,"Leave",0);
        Require(bar.Thumb.Width==slim,"scroll leave");
    }
    static void CheckGridTheme(DataGridView grid) {
        using(var bmp=new Bitmap(grid.Width,grid.Height)){
            grid.DrawToBitmap(bmp,grid.ClientRectangle);
            int y=grid.ColumnHeadersHeight + Ui.Px(5);
            int bg=bmp.GetPixel(Ui.Px(5),y).ToArgb();
            Require(bg==Theme.Paper.ToArgb() || bg==Theme.Warm.ToArgb() || bg==Theme.Sand.ToArgb(),
                "stale row background "+grid.AccessibleName);
        }
    }
    static void CheckGridScroll(DataGridView grid) {
        grid.Refresh();
        var bar=grid.Controls.OfType<PaperScrollBar>().Single();
        CheckScroll(bar,()=>grid.FirstDisplayedScrollingRowIndex,
            grid.RowCount-(grid.Height-grid.ColumnHeadersHeight)/grid.RowTemplate.Height);
        grid.FirstDisplayedScrollingRowIndex=0;
    }
    void Run(){
        CheckMeterEncoding();
        CheckPalette();
        CheckChart();
        CheckChartZoom();
        Bitmap flag;
        Require(FlagIcon.Prepare("🇯🇵日本",out flag)=="日本" && flag!=null,"missing JP flag");
        Require(FlagIcon.Prepare("🇸🇬 新加坡",out flag)=="新加坡" && flag!=null,"missing SG flag");
        Require(FlagIcon.Prepare("🇿🇿测试",out flag)=="ZZ 测试" && flag==null,"missing flag fallback");
        Require(FlagIcon.Prepare("线路 🇺🇸",out flag)=="线路 US" && flag==null,"inline flag fallback");
        Require(FlagIcon.Prepare("日本 · 东京",out flag)=="日本 · 东京" && flag==null,"plain name changed");
        Console.WriteLine("UI scale: {0:P0}",Ui.Scale);
        // Start expanded even when the runner's desktop is narrower than the automatic breakpoint.
        App.GetField("expanded",Flags).SetValue(this,true);
        Open(this);ClientSize=Ui.Size(1060,722);Data(42);CheckSize();
        Call("RefreshMeterStatus",new MeterStatus{status="running",sub="示例订阅",downSpeed=2457600,upSpeed=184320,today=new MeterSummary{proxyTotal=1610612736L}});
        RenderShot(this,"dashboard");
        Read<PaperButton>("fold").PerformClick();
        Application.DoEvents();CheckSize();
        Require(Read<Control>("nodes").Width==Ui.Px(40),"collapsed navigation");
        RenderShot(this,"collapsed");
        Read<PaperButton>("fold").PerformClick();
        Require(Read<Control>("nodes").Width>Ui.Px(120),"expanded navigation");
        ClientSize=Ui.Size(750,540);Application.DoEvents();CheckSize();
        App.GetField("expanded",Flags).SetValue(this,null);
        ClientSize=Ui.Size(1060,722);Application.DoEvents();CheckSize();
        var grid=Read<RouteGrid>("table");
        Require((string)grid.Rows[0].Cells[1].Value=="🇯🇵日本 · 东京 01","raw name changed");
        CheckGridScroll(grid);
        var details=grid.Details;
        int opened=-1;
        grid.Details=i=>opened=i;
        grid.CurrentCell=grid.Rows[1].Cells[1];
        typeof(RouteGrid).GetMethod("ProcessCmdKey",Flags).Invoke(grid,new object[]{new Message(),Keys.Enter});
        Require(opened==1,"Enter did not open selected node");
        grid.Details=details;
        typeof(RouteGrid).GetMethod("HoverRow",Flags).Invoke(grid,new object[]{3});
        RenderShot(this,"hover");
        Hide();Show();Application.DoEvents();CheckSize();
        grid.CurrentCell=grid.Rows[19].Cells[1];
        grid.FirstDisplayedScrollingRowIndex=14;
        Close();Application.DoEvents();
        Require(!Visible && grid.RowCount==0 && Read<RouteGrid>("history").RowCount==0,"tray retained node grids");
        Data(42);
        Require(grid.RowCount==0,"hidden update rebuilt node grid");
        Show();Application.DoEvents();
        Require(grid.RowCount==42 && grid.CurrentRow.Index==19 && grid.FirstDisplayedScrollingRowIndex==14,"node position after reopening");
        Data(42,true);
        Require(grid.FirstDisplayedScrollingRowIndex==14,"refresh position");
        Data(42,false,false,false,true);
        Require(grid.FirstDisplayedScrollingRowIndex==27&&grid.CurrentRow.Index==22,"anchor lost after reorder");
        Data(42);
        Call("FilterBy",1);Require(grid.Rows.Count==6,"priority filter");
        Call("FilterBy",2);Require(grid.Rows.Count==4,"basic only must exclude the six ranked candidates");
        Call("FilterBy",3);Require(grid.Rows.Count==32,"excluded filter");
        Require(Read<OutletButton>("gem").Enabled && Read<OutletButton>("ai").Enabled,"hidden route details");
        Call("FilterBy",0);
        ClientSize=Ui.Size(1440,900);Data(42,true);
        CheckSize();RenderShot(this,"wide");
        foreach(int size in new[]{530,570,630,699,740,749,750,800,940,1000,1039,1040,1100,1200}){
            ClientSize=Ui.Size(size,540);Application.DoEvents();CheckSize();
        }
        ClientSize=Ui.Size(530,510);Data(42,false,true);RenderShot(this,"narrow");
        Call("SelectPage",true);RenderShot(this,"small-history");
        Call("SelectPage",false);Data(1);Call("FilterBy",3);RenderShot(this,"empty");
        Call("FilterBy",0);Data(0,false,false,true);RenderShot(this,"error");
        App.GetMethod("HandleEngineLine",Flags).Invoke(this,new object[]{"{\"bindingCode\":\"script_mismatch\",\"reason\":\"覆写内容不匹配\",\"nextStep\":\"请先保留原覆写，确认后生成独立脚本。\"}",Read<Process>("child")});
        Application.DoEvents();
        var waiting=(RouteStatus)App.GetMethod("HandleCommand",Flags).Invoke(this,new object[]{RouteCommand.Status});
        Require(waiting.bindingCode=="script_mismatch" && waiting.error==null &&
            Read<Label>("status").Text==waiting.reason && Read<Label>("empty").Text.Contains(waiting.nextStep),"missing binding guidance");
        RenderShot(this,"binding-waiting");
        ClientSize=Ui.Size(1060,620);Data(42);Read<PaperButton>("records").PerformClick();RenderShot(this,"history");
        var history = Read<RouteGrid>("history");
        Require(history.Visible,"history not visible");
        history.Height=Ui.Px(144);
        CheckGridScroll(history);
        Call("SelectPage",false);Data(0,true);RenderShot(this,"loading");
        // Verify Traffic Ledger tab in both Light & Dark mode
        ClientSize=Ui.Size(1080,740);Data(42);
        Call("SelectTab",2);
        var panel=Read<TrafficPanel>("trafficPanel");
        OnActivated(EventArgs.Empty);
        Require(Read<bool>("viewingTraffic"),"foreground ledger should request fast sampling");
        OnDeactivate(EventArgs.Empty);
        Require(!Read<bool>("viewingTraffic"),"inactive ledger should release fast sampling");
        OnActivated(EventArgs.Empty);
        Call("SelectTab",0);
        Require(!Read<bool>("viewingTraffic"),"rankings should release fast sampling");
        Call("SelectTab",2);
        Require(Read<bool>("viewingTraffic"),"returning to ledger should restore fast sampling");
        var reportJson=new JavaScriptSerializer().Serialize(new {
            since=1798000000,step=3600,activeSub="主订阅 120G",status="running",paused=false,
            downSpeed=2457600,upSpeed=184320,filteredTotal=1610612736L,
            summary=new { proxyD=1450000000L, proxyU=160612736L, proxyTotal=1610612736L, billTotal=1920000000L, directTotal=524288000L, unassignedTotal=12582912L },
            trend=Enumerable.Range(0,12).Select(i=>new { label=(8+i).ToString("00")+":00", ts=1798000000+i*3600, d=(i%4+1)*120000000L, u=(i%3+1)*18000000L }).ToArray(),
            budgets=new [] {
                new { name="主订阅 120G", billingMode="monthly", usageKnown=true, remainingDays=12, deadlineDate="2027-01-01", resetDay=1, active=true, usedBytes=102L*1073741824L, totalBytes=120L*1073741824L, remainingBytes=18L*1073741824L, percent=85.0, dailyAvgBytes=5153960755L, dailyAllowanceBytes=1610612736L, exhaustDate="2026-12-27", expireDate="2027-01-01" },
                new { name="备用订阅", billingMode="usage", usageKnown=true, remainingDays=0, deadlineDate="", resetDay=0, active=false, usedBytes=12L*1073741824L, totalBytes=50L*1073741824L, remainingBytes=38L*1073741824L, percent=24.0, dailyAvgBytes=536870912L, dailyAllowanceBytes=2147483648L, exhaustDate="", expireDate="2027-02-15" }
            },
            rankings=new [] {
                new { name="Antigravity", raw="Antigravity", d=820000000L, u=95000000L, total=915000000L, bill=1098000000L, mult=1.2, share=0.568 },
                new { name="Chrome", raw="Chrome", d=410000000L, u=45000000L, total=455000000L, bill=455000000L, mult=1.0, share=0.282 },
                new { name="Steam", raw="Steam", d=220000000L, u=20612736L, total=240612736L, bill=367000000L, mult=1.5, share=0.150 }
            },
            subscriptions=new [] { "主订阅 120G", "备用订阅" }
        });
        var sample=new JavaScriptSerializer().Deserialize<MeterReport>(reportJson);
        panel.ApplyReport(sample);
        Application.DoEvents();
        RenderShot(this,"traffic-light");
        CheckChartPan(panel);
        panel.ApplyReport(sample);
        var trend=panel.Controls.OfType<TrafficChart>().Single();
        var wheelEvent=new HandledMouseEventArgs(MouseButtons.None,0,trend.Width/2,10,-360);
        typeof(TrafficChart).GetMethod("OnMouseWheel",Flags).Invoke(trend,new object[]{wheelEvent});
        panel.RequestQuery();
        Require(wheelEvent.Handled && trend.SpanMinutes==7*1440,"week navigation");
        var weekReport=new JavaScriptSerializer().Deserialize<MeterReport>(reportJson);
        weekReport.step=86400;
        weekReport.trend=Enumerable.Range(0,7).Select(i=>{
            DateTime day=DateTime.Today.AddDays(i-6);
            return new MeterTrendBin { ts=new DateTimeOffset(day).ToUnixTimeSeconds(),label=day.ToString("MM-dd"),
                d=(i%4+1)*85000000L,u=(i%3+1)*18000000L };
        }).ToArray();
        panel.ApplyReport(weekReport);
        RenderShot(this,"traffic-week");
        trend.ResetRequested();
        panel.ApplyReport(sample);
        foreach (int size in new[]{530,749,750,840,1039,1040,1080}){
            ClientSize=Ui.Size(size,740);Application.DoEvents();
            var toolbar=panel.Controls.Cast<Control>().Where(c=>c.Visible && c.Top<Ui.Px(35)).ToArray();
            foreach (var control in toolbar)
                Require(!toolbar.Any(c=>c!=control && control.Bounds.IntersectsWith(c.Bounds)),"traffic toolbar overlap");
            var heading=Read<Control>("title");
            Require(heading.Visible && heading.Parent==(panel.HeaderInset>0?(Control)panel:this),"hidden traffic title");
            Require(Read<Control>("fold").Parent==heading.Parent,"detached sidebar switch");
            if(size==530)RenderShot(this,"traffic-narrow");
            if(size==750){
                var footer=panel.Controls.OfType<Label>().Single(c=>c.Text.StartsWith("直连"));
                Require(footer.Text.Contains("\n峰值") && footer.Height>=Ui.Px(34),"clipped trend peak");
                RenderShot(this,"traffic-rail");
            }
        }
        var ranking=panel.Controls.OfType<DataGridView>().Single();
        var many=new JavaScriptSerializer().Deserialize<MeterReport>(reportJson);
        many.rankings=Enumerable.Range(0,60).Select(i=>new MeterRankItem{name="程序 "+i,raw="app"+i}).ToArray();
        many.budgets = sample.budgets.Concat(Enumerable.Range(1,4).Select(i=>new MeterBudget {
            name="备用线路 "+i, usageKnown=true, billingMode="usage", totalBytes=10737418240L, remainingBytes=10737418240L
        })).ToArray();
        panel.ApplyReport(many);
        RenderShot(this,"scroll-light");
        CheckGridScroll(ranking);
        var budgetBar = panel.Controls.OfType<PaperScrollBar>().Single();
        var box = (Panel)typeof(TrafficPanel).GetField("budgetBox",Flags).GetValue(panel);
        CheckScroll(budgetBar, ()=>-box.AutoScrollPosition.Y, box.DisplayRectangle.Height-box.ClientSize.Height);
        int oldTop = budgetBar.Thumb.Top;
        typeof(Panel).GetMethod("OnMouseWheel",Flags).Invoke(box,new object[]{
            new HandledMouseEventArgs(MouseButtons.None,0,10,10,120)});
        Require(budgetBar.Thumb.Top < oldTop, "budget content wheel desync");
        int before = box.AutoScrollPosition.Y;
        panel.ApplyReport(many);
        Require(box.AutoScrollPosition.Y==before,"budget refresh changed position");
        ranking.CurrentCell=ranking.Rows[19].Cells[1];
        ranking.FirstDisplayedScrollingRowIndex=14;
        Require(ranking.VirtualMode && (string)ranking.Rows[19].Cells[1].Value=="程序 19","virtual ranking value");
        Close();Application.DoEvents();
        Require(!Visible && !IsDisposed && ranking.RowCount==0 && box.Controls.Count==0,"tray retained ledger controls");
        Require(typeof(TrafficPanel).GetField("report",Flags).GetValue(panel)==null && Read<int>("latestMeterQuery")==0,"tray retained ledger data");
        Show();Application.DoEvents();
        panel.ApplyReport(many);
        Require(ranking.CurrentRow.Index==19 && ranking.FirstDisplayedScrollingRowIndex==14,"ledger position after reopening");
        Require(box.AutoScrollPosition.Y==before,"budget position after reopening");
        Array.Reverse(many.rankings);
        panel.ApplyReport(many);
        Require(ranking.FirstDisplayedScrollingRowIndex==45 && ranking.CurrentRow.Index==40,"traffic anchor lost");
        panel.ApplyReport(sample);
        ClientSize=Ui.Size(530,510);
        Application.DoEvents();
        RenderShot(this,"traffic-compact");
        var ranges=(PaperSelect)typeof(TrafficPanel).GetField("rangeSelect",Flags).GetValue(panel);
        ranges.SelectionChanged("昨天");
        Require(ranges.SelectedValue=="昨天","range selection");
        ranges.SelectionChanged("自定义");
        ClientSize=Ui.Size(530,430);
        var enter=new KeyEventArgs(Keys.Enter);
        typeof(DataGridView).GetMethod("OnKeyDown",Flags).Invoke(ranking,new object[]{enter});
        Application.DoEvents();
        Require(enter.Handled && panel.Controls.OfType<FlowLayoutPanel>().Single().Visible,"ranking keyboard drill");
        Require(ranking.Height>=ranking.ColumnHeadersHeight+ranking.RowTemplate.Height && ranking.Bottom<=panel.Height,"short window hides ranking");
        var filtered=new JavaScriptSerializer().Deserialize<MeterReport>(reportJson);
        filtered.rankings=new[]{new MeterRankItem{name="example.com",raw="example.com",total=915000000L,d=820000000L,u=95000000L,share=1.0}};
        filtered.filteredTotal=915000000L;
        panel.ApplyReport(filtered);
        RenderShot(this,"traffic-minimum");
        panel.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<PaperButton>().Single().PerformClick();
        panel.Controls.OfType<PaperButton>().Single(c=>c.Text=="应用").PerformClick();
        ranges.SelectionChanged("今天");
        panel.RequestQuery();
        ClientSize=Ui.Size(1080,740);
        panel.ApplyReport(sample);
        Theme.SetDark(true);App.GetMethod("ApplyTheme",Flags).Invoke(this,null);
        Application.DoEvents();
        Require(Contrast(Read<Control>("status").ForeColor,Theme.Paper)>=4.5,"dark status contrast");
        RenderShot(this,"traffic-dark");
        Require(!ranking.Controls.OfType<PaperScrollBar>().Single().Visible,"short grid shows thumb");
        panel.RequestQuery();
        panel.ApplyReport(many);
        Application.DoEvents();
        CheckGridScroll(ranking);
        ScrollMouse(budgetBar,"Enter",8);
        RenderShot(this,"scroll-dark");
        ScrollMouse(budgetBar,"Leave",8);
        CheckPalette();
        CheckChart();
        Call("SelectTab",0);
        CheckSize();
        RenderShot(this,"dashboard-dark");
        CheckGridTheme(Read<RouteGrid>("table"));
        Call("SelectTab",1);
        CheckGridTheme(Read<RouteGrid>("history"));
        Call("SelectTab",2);
        CheckGridTheme(ranking);
        Read<PaperButton>("fold").PerformClick();
        Require(Read<Control>("title").Parent==panel && panel.HeaderInset>0,"ledger collapsed");
        Read<PaperButton>("fold").PerformClick();
        Call("SelectTab",0);
        Theme.SetDark(false);App.GetMethod("ApplyTheme",Flags).Invoke(this,null);
        var menu=Read<ContextMenuStrip>("tray");
        Require(Text=="Clash AI Route" && Read<NotifyIcon>("icon").Text.StartsWith(Text),"window or tray name");
        Require(menu.Items[menu.Items.Count-2].Text=="重启应用" && menu.Items[menu.Items.Count-1].Text=="退出应用",
            "restart and exit order");
        CheckTrayMenu(menu);
        Console.WriteLine("Size, tab, filter, live update, traffic ledger and scroll checks passed.");
    }
    void CheckTrayMenu(ContextMenuStrip menu){
        Data(12);
        var sample = new MeterStatus { status="running", sub="示例订阅", downSpeed=2457600, upSpeed=184320,
            activeBudget=new MeterBudget { name="示例订阅", usageKnown=true, totalBytes=500L<<30, remainingBytes=487L<<30 },
            today=new MeterSummary { proxyTotal=1610612736L, billTotal=1790612736L } };
        Call("RefreshMeterStatus",sample);
        var palette=menu.Items.OfType<ToolStripMenuItem>().Single(i=>i.Text=="图标配色");
        var icon=Read<NotifyIcon>("icon");
        var timer=Read<Timer>("trayClick");
        var mouse=new MouseEventArgs(MouseButtons.Left,1,0,0,0);
        var click=typeof(NotifyIcon).GetMethod("OnMouseClick",Flags);
        Require(icon.ContextMenuStrip==menu, "right click menu");
        click.Invoke(icon,new object[]{new MouseEventArgs(MouseButtons.Right,1,0,0,0)});
        Require(!timer.Enabled,"right click scheduled a second popup");
        click.Invoke(icon,new object[]{mouse});
        Require(timer.Enabled,"left click not scheduled");
        // 模拟系统计时器到期，测试窗口不注册真实托盘图标。
        App.GetField("trayAnchor",Flags).SetValue(this,new Point(-30000,-30000));
        typeof(Timer).GetMethod("OnTick",Flags).Invoke(timer,new object[]{EventArgs.Empty});
        Application.DoEvents();
        Require(menu.Visible && !timer.Enabled,"left click menu");
        Require(menu.Width>=menu.Items[0].Width && menu.Region!=null,"clipped tray text or missing corners");
        var monitor=Read<ToolStripMenuItem>("trayPause");
        var meter=Read<ToolStripMenuItem>("trayMeterPause");
        Require(monitor.Checked && meter.Checked && Read<ToolStripMenuItem>("trayTop").Enabled,"active tray state");
        menu.Items[0].Select();RenderShot(menu,"tray");
        palette.Select();palette.ShowDropDown();RenderShot(palette.DropDown,"tray-colors");
        var colors=palette.DropDownItems.OfType<ToolStripMenuItem>().Where(i=>i.Tag is IconPalette).ToArray();
        Require(colors.Length==IconPalette.All.Length && colors.Single(i=>i.Checked).Tag==Read<IconPalette>("activePalette"),"tray palette");
        palette.HideDropDown();
        typeof(ContextMenuStrip).GetMethod("ProcessDialogKey",Flags).Invoke(menu,new object[]{Keys.Escape});
        Application.DoEvents();
        Require(!menu.Visible && !timer.Enabled,"tray did not dismiss");
        click.Invoke(icon,new object[]{mouse});
        typeof(NotifyIcon).GetMethod("OnMouseDoubleClick",Flags).Invoke(icon,new object[]{
            new MouseEventArgs(MouseButtons.Left,2,0,0,0)});
        Require(!timer.Enabled && !menu.Visible && Visible,"double click should only show panel");
        Theme.SetDark(true);
        menu.Show(new Point(-30000,-30000));palette.Select();RenderShot(menu,"tray-dark");
        int width=menu.Width;
        Data(12,false,true);
        sample.paused=true;
        sample.activeBudget.name="订阅名称很长的示例 · Long subscription";
        Call("RefreshMeterStatus",sample);
        RenderShot(menu,"tray-paused");
        Require(!monitor.Checked && !meter.Checked && !Read<ToolStripMenuItem>("trayTop").Enabled,"paused tray state");
        Require(menu.Width==width && Read<TrayMenu.InfoRow>("traySub").AccessibleName.Contains(487.0.ToString("0.0")+" GiB"),"long subscription");
        menu.Close();Theme.SetDark(false);
    }

    // 在独立目录切换全部配色，不启动监测进程，也不写用户的设置。
    static void CheckLocalRules(){
        var sample=new LocalSettings {version=1,groups=LocalRulesSheet.KeysList.ToDictionary(k=>k,k=>false),
            rows=Enumerable.Range(1,27).Select(i=>new LocalRule {id=i.ToString(),scope="*",kind=i==1?"DOMAIN-SUFFIX":"IP-CIDR",group=i==1?"servers":"ranges",
            value=i==1?"steamserver.net":"192.0.2."+i+"/32",target="DIRECT",source="未登记 #4 · + rules"}).ToList()};
        var data=new LocalPreview{settings=sample,defaults=sample,targets=new[]{"示例策略"},profile="sample"};
        foreach(var dark in new[]{false,true}){
            Theme.SetDark(dark);
            using(var form=new LocalRulesSheet(data,(a,b,c,m)=>{throw new Exception("unexpected apply");})){
                Open(form);var grid=form.Controls.OfType<DataGridView>().Single();
                Require(grid.RowCount==27 && !sample.enabled,"local rule defaults");
                form.Controls.OfType<PaperButton>().Single(x=>x.Text=="Steam 服务器").PerformClick();
                Require(sample.groups["servers"]!=dark && !sample.enabled,"group toggle should not enable master");
                RenderShot(form,dark?"local-dark":"local-rules");
                grid.CurrentCell=grid[3,26];
                form.Controls.OfType<PaperButton>().Single(x=>x.Text=="上移").PerformClick();
                Require(grid.CurrentCell.RowIndex==25,"rule reorder");
            }
            using(var form=new RuleEditor(sample.rows[1],data)){
                Open(form);RenderShot(form,dark?"local-edit-dark":"local-edit");
            }
        }
        Theme.SetDark(false);
    }

    static void CheckIcons() {
        var root = Path.Combine(output, "icon-test");
        var home = Path.Combine(root, "data");
        Directory.CreateDirectory(home);
        File.WriteAllText(Path.Combine(home, "icon-color.txt"), "obsolete");
        Require(IconPalette.Load(home).id == "gold", "unknown icon did not fall back to gold");
        // 检查真实 ICO 帧、缓存和通知正文，不在 CI 注册应用或向用户发送通知。
        var notices = new TrayNotifications(home);
        var files = new HashSet<string>();
        foreach (var color in IconPalette.All) {
            string png = notices.LogoPath(color);
            Require(files.Add(png), "notification icon cache collision");
            using (var bitmap = new Bitmap(png))
                Require(bitmap.Width==128 && bitmap.Height==128, "wrong logo resolution");
            File.WriteAllText(png, "invalid");
            Require(File.ReadAllBytes(notices.LogoPath(color)).SequenceEqual(color.NotificationPng()), "damaged logo not restored");
            var content = TrayNotifications.Content(png, "通知 & 提醒", "<测试>");
            var logo = (Windows.Data.Xml.Dom.XmlElement)content.GetElementsByTagName("image")[0];
            Require(logo.GetAttribute("placement")=="appLogoOverride" &&
                new Uri(logo.GetAttribute("src")).LocalPath==png, "wrong logo placement");
            Require(content.GetElementsByTagName("text")[1].InnerText=="<测试>", "unescaped toast body");
        }
        Console.WriteLine("Notification logo, cache recovery and XML checked for " + files.Count + " colors");
        using (var app = new Preview())
        using (var sheet = new IconSheet(home, color => app.Call("ApplyIcon", color))) {
            Open(sheet);
            RenderShot(sheet, "icon-colors");
            var buttons = sheet.Controls.OfType<IconSheet.IconChoice>().ToArray();
            Require(buttons.Length == IconPalette.All.Length && buttons.Length >= 8, "missing icon choices");
            var tray = app.Read<NotifyIcon>("icon");
            var first = tray.Icon;
            using (File.Open(Path.Combine(home, "icon-color.txt"), FileMode.Open, FileAccess.Read, FileShare.Read)) {
                buttons[1].PerformClick();
                Require(buttons[0].Checked && tray.Icon == first, "failed save changed the active icon");
                Require(sheet.Controls.OfType<Label>().Any(l => l.Text.StartsWith("未能保存")), "missing save error");
            }
            foreach (var button in buttons.Skip(1)) {
                var previous = tray.Icon;
                button.PerformClick();
                Require(buttons.Single(b => b.Checked) == button, "selection not unique");
                Require(IconPalette.Load(home) == button.Color, "icon not persisted");
                Require(previous != tray.Icon && tray.Icon.Size == SystemInformation.SmallIconSize, "stale tray icon");
                Require(app.Icon.Size == SystemInformation.IconSize, "wrong title bar icon size");
            }
            buttons[0].PerformClick();
            buttons[0].Focus();
            typeof(IconSheet).GetMethod("ProcessCmdKey", Flags).Invoke(sheet, new object[] { new Message(), Keys.Down });
            Require(buttons[4].Checked && IconPalette.Load(home).id == "mint", "keyboard selection");
            RenderShot(sheet, "icon-colors-applied");
        }
        Theme.SetDark(true);
        using (var sheet = new IconSheet(home, color => {})) {
            Open(sheet);
            Require(sheet.Controls.OfType<IconSheet.IconChoice>().Single(b => b.Checked).Color.id == "mint", "saved icon not restored");
            RenderShot(sheet, "icon-colors-dark");
        }
        using (var update = new UpdateWindow(root)) {
            Open(update);
            RenderShot(update, "update-mint");
        }
        Theme.SetDark(false);
    }
    static void CheckSchedule() {
        var rules=new Dictionary<string,ScheduleRule>{
            {"check",new ScheduleRule{mode="daily",value="09:00"}},
            {"top",new ScheduleRule{mode="daily",value="15:00"}},
            {"full",new ScheduleRule{mode="daily",value="03:00"}}
        };
        var times=new[]{"2026-12-28 09:00:00","2026-12-29 09:00:00","2026-12-30 09:00:00"};
        ScheduleRequest send=(action,key,rule)=>{
            var reply=new SettingsReply{rules=rules,times=times};
            if(rule!=null && rule.value=="invalid")reply.error="请填写五段 Cron，例如 0 9 * * 1-5。";
            else if(action=="save")rules[key]=rule;
            return System.Threading.Tasks.Task.FromResult(reply);
        };
        CheckLoginStartup(send);
        using(var d=new ScheduleSheet("检查订阅变化","check",rules["check"],send)){
            Open(d);RenderShot(d,"schedule-daily");
            var buttons=d.Controls.OfType<PaperButton>().ToDictionary(b=>b.Text);
            buttons["固定间隔"].PerformClick();
            RenderShot(d,"schedule-interval");
            buttons["高级 Cron"].PerformClick();
            var expr=(TextBox)typeof(ScheduleSheet).GetField("cron",Flags).GetValue(d);
            expr.Text="invalid";
            buttons["保存"].PerformClick();
            Require(d.Visible && d.Saved==null && d.Controls.OfType<Label>().Any(l=>l.ForeColor==Theme.Red),"invalid cron");
            expr.Text="0 9 * * 1-5";
            buttons["测试计划"].PerformClick();
            Require(rules["check"].mode=="daily" && d.Controls.OfType<Label>().Any(l=>l.Text.Contains(times[2])),"preview changed settings");
            RenderShot(d,"schedule-cron");
            buttons["保存"].PerformClick();
            Require(d.Saved.mode=="cron" && d.Saved.value=="0 9 * * 1-5","cron save");
        }
        Theme.SetDark(true);
        using(var d=new ScheduleSheet("检查订阅变化","check",rules["check"],send)){
            Open(d);RenderShot(d,"schedule-dark");
            d.Controls.OfType<PaperButton>().Single(b=>b.Text=="仅手动").PerformClick();
            RenderShot(d,"schedule-manual");
        }
        Theme.SetDark(false);
    }
    // 用随机测试子键模拟启动项，避免把 Preview.exe 加进真实登录启动列表。
    static void CheckLoginStartup(ScheduleRequest send) {
        string key = @"Software\MihomoAIRoute-Test-" + Guid.NewGuid().ToString("N");
        string runKey = key + @"\Run", prefs = key + @"\Preferences";
        string home = Path.Combine(output, Guid.NewGuid().ToString("N"));
        const string exe = @"C:\Program Files\Mihomo AI Route\MihomoAIRoute.exe";
        var user = Microsoft.Win32.Registry.CurrentUser;
        try {
            var startup = new LoginStartup(exe, runKey, prefs);
            startup.ApplyFirstRunDefault(output);
            Require(!startup.Enabled, "upgrade must preserve disabled startup");
            startup.ApplyFirstRunDefault(home);
            using (var run = user.OpenSubKey(runKey))
                Require(run != null && (string)run.GetValue("MihomoAIRoute") == "\"" + exe + "\" --tray",
                    "missing or unquoted first-run startup command");
            using (var d = Sheet.Settings(output, startup, send, ()=>{}, ()=>{}, owner=>{}, owner=>{}, owner=>{})) {
                Open(d);
                RenderShot(d, "settings");
                Require(d.Controls.OfType<PaperButton>().Count(b=>b.Enabled&&b.Text.StartsWith("每天 "))==3,"plan buttons");
                var toggle = d.Controls.OfType<PaperButton>().Single(b=>b.Text=="登录时启动");
                Require(toggle.Active, "first-run toggle is off");
                toggle.PerformClick();
                Require(!toggle.Active && !startup.Enabled, "startup not disabled");
                RenderShot(d, "settings-startup-off");
                var next = new LoginStartup(exe, runKey, prefs);
                next.ApplyFirstRunDefault(home);
                Require(!next.Enabled, "restart restored disabled startup");
                toggle.PerformClick();
                Require(toggle.Active && next.Enabled, "startup not re-enabled");
                next.ApplyFirstRunDefault(output);
                Require(next.Enabled, "upgrade lost enabled startup");
            }
            user.DeleteSubKey(prefs);
            var other = new LoginStartup(@"D:\Portable\MihomoAIRoute.exe", runKey, prefs);
            other.ApplyFirstRunDefault(home);
            Require(!other.Enabled && startup.Enabled, "portable copy took over startup");
        } finally {
            user.DeleteSubKey(runKey, false);
            user.DeleteSubKey(prefs, false);
            user.DeleteSubKey(key, false);
        }
    }
    static void CheckGeminiRegions() {
        var counts = new Dictionary<string, int>{{"JP", 7}, {"US", 2}, {"SG", 3}};
        string[] saved = null;
        Func<string[], System.Threading.Tasks.Task<SettingsReply>> save = regions => {
            saved = regions;
            return System.Threading.Tasks.Task.FromResult(new SettingsReply());
        };
        using (var d = new GeminiSheet(null, counts, save)) {
            Open(d);
            RenderShot(d, "gemini-score");
            var buttons = d.Controls.OfType<PaperButton>();
            buttons.Single(b => b.AccessibleName == "新加坡，设为优先").PerformClick();
            buttons.Single(b => b.AccessibleName == "日本，设为优先").PerformClick();
            buttons.Single(b => b.AccessibleName == "上移日本").PerformClick();
            Require(saved == null, "editing must not save");
            RenderShot(d, "gemini-custom");
            d.AcceptButton.PerformClick();
            Require(saved.SequenceEqual(new[]{"JP","SG"}), "save custom region order");
        }
        Theme.SetDark(true);
        using (var d = new GeminiSheet(saved, counts, save)) {
            Open(d);
            RenderShot(d, "gemini-dark");
            d.Controls.OfType<PaperButton>().Single(b => b.Text == "恢复按评分").PerformClick();
            d.AcceptButton.PerformClick();
            Require(saved.Length == 0, "restore global score order");
        }
        Theme.SetDark(false);
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    static void CheckUpdateClose() {
        // 发送与标题栏 × 相同的 WM_SYSCOMMAND / SC_CLOSE。用闸门固定时序，不访问网络。
        int original=Application.OpenForms.Count;
        for(int phase=0;phase<3;phase++) {
            using(var d=new UpdateWindow(output))
            using(var started=new System.Threading.ManualResetEventSlim())
            using(var finish=new System.Threading.ManualResetEventSlim()) {
                bool cancelled=false, applied=false;
                Open(d);
                Require(d.Text=="Clash AI Route","update title");
                if(phase>0) {
                    d.Offer(new Version(0,7,2),new Version(0,8,0),(v,token)=>{
                        started.Set();
                        if(!finish.Wait(5000))throw new TimeoutException();
                        cancelled=token.IsCancellationRequested;
                        if(phase==1)token.ThrowIfCancellationRequested();
                        applied=true;
                    });
                    d.AcceptButton.PerformClick();
                    Require(started.Wait(5000),"install did not start");
                }
                SendMessage(d.Handle,0x112,new IntPtr(0xf060),IntPtr.Zero);
                Require(!d.Visible && d.IsDisposed,"update window blocked close");
                finish.Set();
                d.WaitForWorker();
                Application.DoEvents();
                Require(Application.OpenForms.Count==original,"dialog reopened");
                Require(cancelled==(phase>0) && applied==(phase==2),"wrong close behaviour");
            }
        }
        using(var d=new UpdateWindow(output)) {
            Open(d);
            d.Offer(new Version(0,8,0),new Version(0,8,0));
            d.AcceptButton.PerformClick();
            Require(d.IsDisposed,"reopen and finish");
        }
        Console.WriteLine("SC_CLOSE, cancellation, background completion and explicit reopen passed.");
    }

    [STAThread]
    public static void Main(string[] args){
        output=args[0];Directory.CreateDirectory(output);
        // Report exceptions in the job log instead of opening a modal error dialog on the runner.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        try{
            using(var form=new Preview())form.Run();
            using(var d=new BindSheet(null)){
                Open(d);RenderShot(d,"bind");
                var gpt=d.Controls.OfType<PaperButton>().Single(b=>b.Text=="同时接管 GPT");
                Require(gpt.Active,"GPT should default on");
                gpt.PerformClick();Require(!gpt.Active,"GPT opt out");
                d.AcceptButton.PerformClick();
                Require(d.Visible && d.DialogResult==DialogResult.None,"invalid input accepted");
                typeof(Sheet).GetMethod("ProcessCmdKey",Flags).Invoke(d,new object[]{new Message(),Keys.Escape});
                Require(!d.Visible,"escape did not close the window");
            }
            CheckLocalRules();
            CheckIcons();
            CheckGeminiRegions();
            CheckSchedule();
            CheckUpdateClose();
            using(var d=new UpdateWindow(output)){
                d.Offer(new Version(0,6,0),new Version(0,7,0));
                Open(d);RenderShot(d,"update");
                Require(d.AcceptButton!=null && d.Controls.OfType<PaperButton>().Any(b=>b.Text=="一键更新"),"missing update button");
                d.Offer(new Version(0,7,0),new Version(0,7,0));
                Require(d.Controls.OfType<PaperButton>().Any(b=>b.Text=="完成"),"same version offered");
            }
            using(var d=Sheet.Note("导入全局覆写","在 Clash Party 中导入本地文件 MihomoAIRoute.js。\r\n启用全局覆写并重新应用配置，监测将自动开始。","打开目录",true)){Open(d);RenderShot(d,"note");}
            using(var d=Sheet.Details("🇯🇵日本 · 东京 01","JP","通过","1","85 ms","2080 ms","1860 / 1982 / 2150 ms","三轮通过")){Open(d);RenderShot(d,"details");}
            var settings=new MeterSettings();
            settings.subscriptions["主订阅 120G"]=new MeterSubSetting{billingMode="monthly"};
            settings.subscriptions["备用订阅"]=new MeterSubSetting{billingMode="usage"};
            using(var d=new TrafficSettingsSheet(settings, new[]{"主订阅 120G","备用订阅"})){
                Open(d);RenderShot(d,"traffic-settings");
                var alerts=d.Controls.OfType<PaperButton>().Single(b=>b.Text=="流量提醒");
                Require(!alerts.Active, "alerts must default off");
                alerts.PerformClick();
                Require(alerts.Active && d.Result.alertsEnabled && !settings.alertsEnabled,"notification switch draft");
                var type=typeof(TrafficSettingsSheet);
                var sampling=(PaperSelect)type.GetField("samplingSelect",Flags).GetValue(d);
                var intervals=(List<string>)type.GetField("samplingOptions",Flags).GetValue(d);
                Require(sampling.SelectedValue==intervals[0] && intervals.Count==11,"adaptive sampling default");
                sampling.SelectedValue=intervals[5];
                var sub=(PaperSelect)type.GetField("subSelect",Flags).GetValue(d);
                var mode=(PaperSelect)type.GetField("modeSelect",Flags).GetValue(d);
                var reset=(TextBox)type.GetField("subResetBox",Flags).GetValue(d);
                Require(mode.SelectedValue=="按月重置" && reset.Visible,"monthly mode not loaded");
                reset.Text="32";
                d.AcceptButton.PerformClick();
                Require(d.Visible && d.DialogResult==DialogResult.None,"invalid reset accepted");
                reset.Text="31";
                sub.SelectedValue="备用订阅";sub.SelectionChanged(sub.SelectedValue);
                Require(mode.SelectedValue=="按量计费" && !reset.Visible,"usage mode not loaded");
                RenderShot(d,"traffic-settings-usage");
                d.AcceptButton.PerformClick();
                Require(d.Result.subscriptions["主订阅 120G"].resetDay==31 && !settings.subscriptions["主订阅 120G"].resetDay.HasValue,"monthly draft");
                Require(d.Result.subscriptions["备用订阅"].billingMode=="usage" && !d.Result.subscriptions["备用订阅"].resetDay.HasValue,"usage draft");
                Require(d.Result.sampleIntervalMs==2500 && settings.sampleIntervalMs==0,"fixed sampling draft");
                using(var reopen=new TrafficSettingsSheet(d.Result,null)){
                    Open(reopen);
                    var choice=(PaperSelect)type.GetField("samplingSelect",Flags).GetValue(reopen);
                    Require(choice.SelectedValue==intervals[5],"fixed sampling not restored");
                    choice.SelectedValue=intervals[0];
                    reopen.AcceptButton.PerformClick();
                    Require(reopen.Result.sampleIntervalMs==0 && d.Result.sampleIntervalMs==2500,"return to adaptive");
                }
            }
        }catch(Exception ex){Console.Error.WriteLine(ex);Environment.ExitCode=1;}
    }
}
