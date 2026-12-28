using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// 编辑器只持有草稿。保存前用后台刚读到的订阅、内核和覆写生成预览票据。
internal sealed class LocalRule {
    public string id, source, scope, group, kind, value, target;
    public bool enabled, noResolve, excludeSteam;
}
internal sealed class LocalSettings {
    public int version;
    public bool enabled;
    public Dictionary<string,bool> groups;
    public List<LocalRule> rows;
}
internal sealed class LocalPreview {
    public string profile, revision, summary;
    public bool retired;
    public string[] targets;
    public LocalSettings settings, defaults;
}
internal delegate Task<SettingsReply> RuleRequest(string action, LocalSettings settings, string revision, bool migrate);

internal sealed class LocalRulesSheet : Sheet {
    internal static readonly string[] KeysList={"servers","ranges","games","community","custom"};
    internal static readonly string[] Titles={"Steam 服务器","网段","国内游戏","Steam 社区","自定义"};
    readonly LocalPreview initial;
    readonly RuleRequest request;
    readonly JavaScriptSerializer json=new JavaScriptSerializer();
    readonly DataGridView table=new DataGridView();
    readonly PaperButton master,migration;
    readonly PaperButton[] switches=new PaperButton[5];
    readonly Label hint;
    readonly PaperScrollBar scroll;
    LocalSettings draft;
    bool saving;
    int Index { get { return table.CurrentCell==null?-1:table.CurrentCell.RowIndex; } }

    internal LocalRulesSheet(LocalPreview data, RuleRequest send) : base("本地分流规则",552,"预览更改",true) {
        initial=data;draft=data.settings;request=send;
        ClientSize=Ui.Size(808,552);
        confirm.DialogResult=DialogResult.None;
        confirm.Place(666,488,116,38);
        ((Control)CancelButton).Place(574,488,82,38);
        confirm.Click+=async(s,e)=>await PreviewChanges();
        FormClosing+=(s,e)=>{if(saving)e.Cancel=true;};
        master=new PaperButton(this,"启用本地规则","outline","",()=>{draft.enabled=!draft.enabled;RefreshRows(Index);});
        master.AccessibleRole=AccessibleRole.CheckButton;master.Place(610,18,172,38);
        int left=26;
        int[] widthsByGroup={172,116,148,160,144};
        for(int i=0;i<5;i++){
            int k=i;
            var b=switches[i]=new PaperButton(this,Titles[i],"outline","",()=>{
                string key=KeysList[k];
                draft.groups[key]=!draft.groups[key];
                RefreshRows(Index);
            });
            b.AccessibleRole=AccessibleRole.CheckButton;
            b.Place(left,68,widthsByGroup[i],36);left+=widthsByGroup[i]+4;
        }
        var info=Theme.Label(this,"总开关、分组和单条均开启才会注入。点击状态切换单条，双击其他列编辑。",Theme.Small,Theme.Quiet);
        info.Place(26,110,756,26);
        table.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.None;
        table.RowHeadersVisible=table.AllowUserToAddRows=table.AllowUserToDeleteRows=table.AllowUserToResizeRows=false;
        table.AllowUserToResizeColumns=table.MultiSelect=table.EnableHeadersVisualStyles=false;
        table.ReadOnly=true;table.ScrollBars=ScrollBars.None;
        table.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
        table.BorderStyle=BorderStyle.None;table.BackgroundColor=Theme.Surface;
        table.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
        table.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
        table.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        table.ColumnHeadersHeight=Ui.Px(32);table.RowTemplate.Height=Ui.Px(32);
        table.DefaultCellStyle=new DataGridViewCellStyle{BackColor=Theme.Surface,ForeColor=Theme.Ink,
            SelectionBackColor=Theme.Selected,SelectionForeColor=Theme.Ink,Font=Theme.Small,Padding=new Padding(Ui.Px(4),0,0,0)};
        table.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{BackColor=Theme.Sand,ForeColor=Theme.Ink,Font=Theme.Small,SelectionBackColor=Theme.Sand};
        table.GridColor=Theme.RowRule;
        string[] headers={"单条","分组","条件","匹配值","目标","范围"};
        int[] widths={56,112,148,214,122,86};
        for(int i=0;i<widths.Length;i++)table.Columns.Add(new DataGridViewTextBoxColumn{
            HeaderText=headers[i],Width=Ui.Px(widths[i]),SortMode=DataGridViewColumnSortMode.NotSortable});
        table.Columns[3].AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;
        Controls.Add(table);table.Place(26,144,740,257);
        scroll=new PaperScrollBar("滚动本地规则",n=>{if(n>=0&&n<table.RowCount)table.FirstDisplayedScrollingRowIndex=n;});
        Controls.Add(scroll);scroll.Place(766,176,16,225);
        table.Scroll+=(s,e)=>SyncScroll();
        table.SelectionChanged+=(s,e)=>ShowSource();
        table.CellClick+=(s,e)=>{if(e.RowIndex>=0&&e.ColumnIndex==0)ToggleRow(e.RowIndex);};
        table.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0&&e.ColumnIndex>0)Edit(false);};
        table.KeyDown+=(s,e)=>{
            if(e.KeyCode==Keys.Space&&Index>=0){ToggleRow(Index);e.Handled=true;}
            if(e.KeyCode==Keys.Enter){Edit(false);e.Handled=true;}
        };
        hint=Theme.Label(this,"",Theme.Small,Theme.Quiet);hint.Place(26,402,756,30);
        ButtonAt("新增",26,70,()=>Edit(true));
        ButtonAt("编辑",102,70,()=>Edit(false));
        ButtonAt("删除",178,70,()=>{int i=Index;if(i>=0){draft.rows.RemoveAt(i);RefreshRows(i);}});
        ButtonAt("上移",254,70,()=>MoveRow(-1));ButtonAt("下移",330,70,()=>MoveRow(1));
        ButtonAt("同组全选",406,104,()=>{
            int i=Index;if(i<0)return;
            foreach(var row in draft.rows)if(row.group==draft.rows[i].group && row.scope==draft.rows[i].scope)row.enabled=true;
            RefreshRows(i);
        });
        ButtonAt("导入",516,70,()=>Transfer(false));ButtonAt("导出",592,70,()=>Transfer(true));
        ButtonAt("恢复默认",668,114,()=>{draft=json.Deserialize<LocalSettings>(json.Serialize(initial.defaults));RefreshRows(0);});
        migration=new PaperButton(this,data.retired?"移除已复核的旧登记":"等价接管旧 YAML","outline","",null);
        migration.AccessibleRole=AccessibleRole.CheckButton;migration.Place(26,490,224,34);
        migration.Click+=(s,e)=>migration.Active=!migration.Active;
        Theme.Label(this,"可选，仅处理完全等价的全局直连规则。",Theme.Small,Theme.Quiet).Place(264,490,300,34);
        Shown+=(s,e)=>RefreshRows(0);
    }
    void ButtonAt(string text,int x,int w,Action action){new PaperButton(this,text,"outline","",action).Place(x,435,w,32);}
    void SyncScroll(){scroll.Sync(Math.Max(0,table.FirstDisplayedScrollingRowIndex),table.RowCount,7);}
    void ShowSource(){
        if(hint==null)return;
        var i=Index;
        hint.Text=i<0||i>=draft.rows.Count?"尚无本地规则":draft.rows[i].source+"   ·   "+draft.rows[i].value+(draft.rows[i].noResolve?"   ·   no-resolve":"");
    }
    internal static string Target(string v){return v=="DIRECT"?"直连":v=="INHERIT"?"沿用订阅":v;}
    void RefreshRows(int selection){
        master.Active=draft.enabled;
        for(int i=0;i<5;i++)switches[i].Active=draft.groups[KeysList[i]];
        int first=Math.Max(0,table.FirstDisplayedScrollingRowIndex);
        table.Rows.Clear();
        foreach(var r in draft.rows){
            table.Rows.Add(r.enabled?"开启":"关闭",Titles[Array.IndexOf(KeysList,r.group)],r.kind,r.value,Target(r.target),
                r.scope=="*"?"全局":r.scope==initial.profile?"当前":"其他");
        }
        if(table.RowCount>0){
            int index=Math.Max(0,Math.Min(selection,table.RowCount-1));
            table.FirstDisplayedScrollingRowIndex=Math.Max(0,Math.Min(index,Math.Max(first,index-6)));
            table.CurrentCell=table[3,index];
        }
        SyncScroll();ShowSource();
    }
    void ToggleRow(int i){
        var row=draft.rows[i];row.enabled=!row.enabled;
        table[0,i].Value=row.enabled?"开启":"关闭";
    }
    void MoveRow(int step){
        int i=Index,j=i+step;if(i<0||j<0||j>=draft.rows.Count)return;
        var r=draft.rows[i];draft.rows.RemoveAt(i);draft.rows.Insert(j,r);RefreshRows(j);
    }
    void Edit(bool add){
        int i=Index;if(!add&&i<0)return;
        var row=add?new LocalRule{id=Guid.NewGuid().ToString("N"),source="自定义",scope=initial.profile,
            kind="DOMAIN-SUFFIX",group="custom",target="DIRECT",value="",enabled=true}:draft.rows[i];
        if(row.scope!="*"&&row.scope!=initial.profile){Tell(this,"其他订阅的规则","请在对应订阅下编辑。");return;}
        using(var dialog=new RuleEditor(row,initial)){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            if(add){i=draft.rows.Count;draft.rows.Add(row);}
            RefreshRows(i);
        }
    }
    async void Transfer(bool export){
        using(FileDialog f=export?(FileDialog)new SaveFileDialog():new OpenFileDialog()){
            f.Filter="本地分流规则 (*.json)|*.json";f.FileName="local-rules.json";f.RestoreDirectory=true;
            if(f.ShowDialog(this)!=DialogResult.OK)return;
            try{
                if(export){File.WriteAllText(f.FileName,json.Serialize(draft));return;}
                if(new FileInfo(f.FileName).Length>524288)throw new InvalidDataException();
                var imported=json.Deserialize<LocalSettings>(File.ReadAllText(f.FileName));
                if(imported==null)throw new InvalidDataException();
                Enabled=false;var reply=await request("preview",imported,null,false);
                if(IsDisposed)return;
                Enabled=true;
                if(reply.local==null){Tell(this,"无法导入",reply.error);return;}
                draft=reply.local.settings;RefreshRows(0);
            }catch(Exception){if(!IsDisposed)Tell(this,"无法读写文件","请检查文件格式和权限。");}
            finally{if(!IsDisposed)Enabled=true;}
        }
    }
    async Task PreviewChanges(){
        if(saving)return;
        try{
            saving=true;Enabled=false;
            var reply=await request("preview",draft,null,migration.Active);
            if(IsDisposed)return;
            Enabled=true;saving=false;
            if(reply.local==null){Tell(this,"无法预览",reply.error);return;}
            using(var view=new RuleReview(reply.local.summary)){
                if(view.ShowDialog(this)!=DialogResult.OK)return;
            }
            saving=true;Enabled=false;confirm.Text="校验中…";
            var saved=await request("save",draft,reply.local.revision,migration.Active);
            if(IsDisposed)return;
            saving=false;Enabled=true;
            if(saved.error!=null){Tell(this,"未完成应用",saved.error);return;}
            DialogResult=DialogResult.OK;Close();
        }finally{saving=false;if(!IsDisposed){Enabled=true;confirm.Text="预览更改";}}
    }
}

internal sealed class RuleReview : Sheet {
    internal RuleReview(string summary):base("核对分流变化",482,"确认应用",true){
        ClientSize=Ui.Size(700,482);confirm.Place(562,418,112,38);((Control)CancelButton).Place(464,418,88,38);
        var body=new TextBox{Multiline=true,ReadOnly=true,BorderStyle=BorderStyle.None,ScrollBars=ScrollBars.Vertical,
            Font=Theme.Body,BackColor=Theme.Surface,ForeColor=Theme.Ink,Text=summary};
        Controls.Add(body);body.Place(26,64,648,304);
        Theme.Label(this,"保留磁盘原件。应用时校验新连接，失败将尝试回滚。",Theme.Small,Theme.Quiet).Place(26,374,648,32);
        AcceptButton=null;ActiveControl=body;
    }
}

internal sealed class RuleEditor : Sheet {
    internal RuleEditor(LocalRule row,LocalPreview info):base("编辑本地规则",456,"确定",true){
        var group=SelectField("分组",66,LocalRulesSheet.Titles,LocalRulesSheet.Titles[Array.IndexOf(LocalRulesSheet.KeysList,row.group)]);
        var kind=SelectField("类型",114,new[]{"DOMAIN","DOMAIN-SUFFIX","DOMAIN-KEYWORD","PROCESS-NAME","IP-CIDR","GEOSITE"},row.kind);
        Theme.Label(this,"匹配值",Theme.Body,Theme.Ink).Place(26,162,100,32);
        var input=new TextBox{Text=row.value,Font=Theme.Body,BackColor=Theme.Surface,ForeColor=Theme.Ink,MaxLength=255};
        Controls.Add(input);input.Place(144,166,310,32);
        string[] options=new[]{"沿用订阅","直连"}.Concat(info.targets.Select(t=>"策略组 · "+t)).ToArray();
        var dest=SelectField("目标",210,options,row.target=="DIRECT"?options[1]:row.target=="INHERIT"?options[0]:"策略组 · "+row.target);
        var scope=SelectField("范围",258,new[]{"仅当前订阅","全局"},row.scope=="*"?"全局":"仅当前订阅");
        var noResolve=new PaperButton(this,"跳过域名解析 (no-resolve)","outline","",null);
        noResolve.AccessibleRole=AccessibleRole.CheckButton;noResolve.Active=row.noResolve;
        noResolve.Place(144,306,310,34);noResolve.Click+=(s,e)=>noResolve.Active=!noResolve.Active;
        Action update=()=>noResolve.Enabled=kind.SelectedValue=="IP-CIDR";kind.SelectionChanged=v=>update();update();
        Theme.Label(this,"沿用订阅时不注入此条规则。",Theme.Small,Theme.Quiet).Place(26,349,428,30);
        confirm.Click+=(s,e)=>{
            if(string.IsNullOrWhiteSpace(input.Text)){DialogResult=DialogResult.None;input.Focus();return;}
            row.group=LocalRulesSheet.KeysList[Array.IndexOf(LocalRulesSheet.Titles,group.SelectedValue)];
            row.kind=kind.SelectedValue;row.value=input.Text.Trim();
            row.target=dest.SelectedValue==options[0]?"INHERIT":dest.SelectedValue==options[1]?"DIRECT":dest.SelectedValue.Substring("策略组 · ".Length);
            row.scope=scope.SelectedValue=="全局"?"*":info.profile;
            row.noResolve=noResolve.Enabled&&noResolve.Active;
        };
    }
    PaperSelect SelectField(string label,int y,string[] items,string value){
        Theme.Label(this,label,Theme.Body,Theme.Ink).Place(26,y,108,34);
        var select=new PaperSelect(this,label);select.Place(144,y,310,34);select.SetItems(items,value);return select;
    }
}
