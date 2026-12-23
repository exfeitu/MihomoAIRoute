using System;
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
        Application.DoEvents();c.Refresh();
        using(var bitmap=new Bitmap(c.Width,c.Height)){
            c.DrawToBitmap(bitmap,new Rectangle(0,0,c.Width,c.Height));
            if(c is Form){
                var f=(Form)c;
                using(var crop=bitmap.Clone(new Rectangle(f.PointToScreen(Point.Empty).X-f.Left,f.PointToScreen(Point.Empty).Y-f.Top,f.ClientSize.Width,f.ClientSize.Height),bitmap.PixelFormat)){
                    crop.Save(Path.Combine(output,name+".png"));
                }
            }else bitmap.Save(Path.Combine(output,name+".png"));
        }
    }
    void Data(int count,bool busy=false,bool paused=false,bool fail=false,bool swap=false){
        var names=new[]{"日本 · 东京 01","日本 · 大阪 02","美国 · 洛杉矶 03","韩国 · 首尔 01","新加坡 · 滨海 02","加拿大 · 温哥华 01","澳大利亚 · 悉尼 07","日本 · 东京 04","荷兰 · 阿姆斯特丹 01","德国 · 法兰克福 02","韩国 · 首尔 05","英国 · 伦敦 01","新加坡 · 滨海 09"};
        var region=new[]{"JP","JP","US","KR","SG","CA","AU","JP","NL","DE","KR","GB","SG"};
        var rows=Enumerable.Range(0,count).Select(i=>new {
            name=i<names.Length?names[i]:"日本 · 东京高速测试线路，长名称自动省略和完整详情 "+i,
            rank=i<6?i+1:0,ai=i<10,loc=region[i%region.Length],ms=i<10?85+i*17:0,
            score=i<6?2080+i*311:0,rounds=i<6?(1860+i*333)+" / "+(1982+i*312)+" / "+(2150+i*373):"—",
            result=i<6?"三轮通过":i<8?"应用页异常":i<10?"普通 AI 地区":i==10?"地区不符":"仅基础检查"
        }).ToArray();
        if(swap)Array.Reverse(rows);
        var log=Enumerable.Range(0,count==0?0:5).Select(i=>new {
            time="2026-12-23 "+(16-i).ToString("00")+":15:03",kind=i%2==0?"全量检测":"增量检测",count=i%2==0?count:2,ai=10,gemini=6
        });
        string headline=fail?"请先导入并全局启用生成的覆写，或检查覆写是否已被修改":busy?"全量检测":paused?"已暂停监测":"正在监测 · 每分钟检查订阅变化";
        var state=new {busy,paused,profile=fail?"":"示例订阅",updated=fail?"—":"2026-12-23 16:15:03",
            gemini=count>0?names[0]:"—",ai=count>0?names[4]:"—",rows=fail?null:rows,history=log,message=headline,done=busy?17:0,total=busy?42:0};
        var js=new JavaScriptSerializer();
        Call("RefreshStatus",js.Deserialize(js.Serialize(state),App.GetNestedType("MonitorUpdate",Flags)));
        Application.DoEvents();
    }
    void CheckSize(){
        var grid=Read<RouteGrid>("table");
        int total=grid.Columns.Cast<DataGridViewColumn>().Where(c=>c.Visible).Sum(c=>c.Width);
        Require(total<=grid.ClientSize.Width+2,"horizontal overflow");
        var label=Read<Control>("title");
        Require(label.Right<=Read<Control>("top").Left,"title overlap");
        Require(TextRenderer.MeasureText(label.Text,label.Font).Width<=label.Width,"title clipped");
        Require(Read<Control>("records").Right<=Read<Control>("filter").Left,"filters overlap");
        Require(Read<Control>("status").Right<Read<Control>("pause").Left,"footer overlap");
    }
    void Run(){
        Open(this);ClientSize=new Size(1060,722);Data(42);CheckSize();
        RenderShot(this,"dashboard");
        var grid=Read<RouteGrid>("table");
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
        Data(42,true);
        Require(grid.FirstDisplayedScrollingRowIndex==14,"refresh position");
        Data(42,false,false,false,true);
        Require(grid.FirstDisplayedScrollingRowIndex==27&&grid.CurrentRow.Index==22,"anchor lost after reorder");
        Data(42);
        Call("FilterBy",1);Require(grid.Rows.Count==6,"priority filter");
        Call("FilterBy",2);Require(grid.Rows.Count==10,"AI filter");
        Call("FilterBy",3);Require(grid.Rows.Count==32,"excluded filter");
        Call("FilterBy",0);
        ClientSize=new Size(1440,900);Data(42,true);
        CheckSize();RenderShot(this,"wide");
        foreach(int size in new[]{530,570,630,699,740,750,800,940,1000,1040,1100,1200}){
            ClientSize=new Size(size,540);Application.DoEvents();CheckSize();
        }
        ClientSize=new Size(530,510);Data(42,false,true);RenderShot(this,"narrow");
        Call("SelectPage",true);RenderShot(this,"small-history");
        Call("SelectPage",false);Data(1);Call("FilterBy",3);RenderShot(this,"empty");
        Call("FilterBy",0);Data(0,false,false,true);RenderShot(this,"error");
        ClientSize=new Size(1060,620);Data(42);Read<PaperButton>("records").PerformClick();RenderShot(this,"history");
        Require(Read<RouteGrid>("history").Visible,"history not visible");
        Call("SelectPage",false);Data(0,true);RenderShot(this,"loading");
        var menu=Read<ContextMenuStrip>("tray");
        menu.Show(new Point(-30000,-30000));menu.Items[0].Select();RenderShot(menu,"tray");menu.Close();
        Console.WriteLine("Size, tab, filter, live update and scroll checks passed.");
    }
    [STAThread]
    public static void Main(string[] args){
        output=args[0];Directory.CreateDirectory(output);
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        try{
            using(var form=new Preview())form.Run();
            using(var d=new BindSheet(null)){
                Open(d);RenderShot(d,"bind");
                d.AcceptButton.PerformClick();
                Require(d.Visible && d.DialogResult==DialogResult.None,"invalid input accepted");
                typeof(Sheet).GetMethod("ProcessCmdKey",Flags).Invoke(d,new object[]{new Message(),Keys.Escape});
                Require(!d.Visible,"escape did not close the window");
            }
            using(var d=Sheet.Settings(output,@"Software\Example\Missing")){Open(d);RenderShot(d,"settings");}
            using(var d=Sheet.Note("导入全局覆写","在 Clash Party 中导入本地文件 MihomoAIRoute.js。\r\n启用全局覆写并重新应用配置，监测将自动开始。","打开目录",true)){Open(d);RenderShot(d,"note");}
            using(var d=Sheet.Details("日本 · 东京 01","JP","入选","1","85 ms","2080 ms","1860 / 1982 / 2150 ms","三轮通过")){Open(d);RenderShot(d,"details");}
        }catch(Exception ex){Console.Error.WriteLine(ex);Environment.ExitCode=1;}
    }
}
