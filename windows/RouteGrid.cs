using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed class RouteGrid : PaperGrid {
    readonly bool history;
    int hover=-1;
    internal Action<int> Details;
    internal RouteGrid(Control host,bool isHistory){
        history=isHistory;
        AccessibleName=history?"检测历史":"节点排名";
        ReadOnly=true;
        BorderStyle=BorderStyle.None;
        BackgroundColor=Theme.Paper;
        GridColor=Theme.Line;
        CellBorderStyle=DataGridViewCellBorderStyle.None;
        ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
        ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        ColumnHeadersHeight = Ui.Px(36);
        RowHeadersVisible = false;
        RowTemplate.Height = Ui.Px(40);
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        MultiSelect = false;
        AllowUserToResizeRows = AllowUserToResizeColumns = AllowUserToAddRows = AllowUserToDeleteRows = false;
        EnableHeadersVisualStyles = false;
        DefaultCellStyle = new DataGridViewCellStyle {
            Font = Theme.Body, ForeColor = Theme.Ink, BackColor = Theme.Paper, Padding = new Padding(6, 0, 6, 0),
            SelectionBackColor = Theme.Warm, SelectionForeColor = Theme.Ink, WrapMode = DataGridViewTriState.False
        };
        ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle {
            BackColor = Theme.Sand, ForeColor = Theme.Quiet, Font = Theme.Small,
            SelectionBackColor = Theme.Sand, SelectionForeColor = Theme.Quiet, Padding = new Padding(6, 0, 6, 0),
            WrapMode = DataGridViewTriState.False
        };
        if(history){
            Add("完成时间",true,false);Add("检测方式",false,false);Add("检测节点",true,true);
            Add("普通 AI 候选",true,true);Add("Gemini 候选",true,true);
        }else{
            Add("顺位",true,true);Add("节点",false,false);Add("地区",true,true);
            Add("普通 AI",false,true);Add("延迟 ms",true,true);Add("评分 ms",true,true);
            Add("三轮耗时 ms",true,true);Add("检测结果",false,false);Add("详情",false,true);
            foreach(int i in new[]{4,5}){
                Columns[i].DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleRight;
                Columns[i].HeaderCell.Style.Alignment=DataGridViewContentAlignment.MiddleRight;
            }
            Columns[0].ToolTipText="Gemini 备用顺序。未入选的线路不显示顺位。";
            Columns[4].ToolTipText="静态资源响应时间，单位为毫秒。";
            Columns[5].ToolTipText="三轮平均值与最大值的均值，越低越优先。";
            Columns[6].ToolTipText="每轮为应用页、登录入口和静态资源耗时之和。";
            CellClick+=(s,e)=>{if(e.RowIndex>=0&&e.ColumnIndex==8)ShowDetails(e.RowIndex);};
            CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0&&e.ColumnIndex!=8)ShowDetails(e.RowIndex);};
        }
        CellPainting+=DrawCell;
        host.Controls.Add(this);
        CellMouseEnter+=(s,e)=>{
            HoverRow(e.RowIndex);
            Cursor=!history&&e.ColumnIndex==8&&e.RowIndex>=0?Cursors.Hand:Cursors.Default;
        };
        MouseLeave+=(s,e)=>HoverRow(-1);
        Scroll+=(s,e)=>HoverRow(-1);
        CellFormatting+=StyleRow;
        SizeChanged+=(s,e)=>Fit();
        Fit();
    }
    internal void ApplyTheme(){
        BackgroundColor=Theme.Paper;
        GridColor=Theme.Line;
        DefaultCellStyle.BackColor=Theme.Paper;
        DefaultCellStyle.ForeColor=Theme.Ink;
        DefaultCellStyle.SelectionBackColor=Theme.Warm;
        DefaultCellStyle.SelectionForeColor=Theme.Ink;
        ColumnHeadersDefaultCellStyle.BackColor=Theme.Sand;
        ColumnHeadersDefaultCellStyle.ForeColor=Theme.Quiet;
        ColumnHeadersDefaultCellStyle.SelectionBackColor=Theme.Sand;
        ColumnHeadersDefaultCellStyle.SelectionForeColor=Theme.Quiet;
        Invalidate();
    }
    void Add(string title,bool numeric,bool centered){
        var column=new DataGridViewTextBoxColumn{HeaderText=title,Name=title,SortMode=DataGridViewColumnSortMode.NotSortable};
        if(numeric)column.DefaultCellStyle.Font=Theme.Number;
        if(centered){
            column.DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleCenter;
            column.HeaderCell.Style.Alignment=DataGridViewContentAlignment.MiddleCenter;
        }
        Columns.Add(column);
    }
    void Fit(){
        int width=Ui.Dip(ClientSize.Width-SystemInformation.VerticalScrollBarWidth)-2;
        if(width<430)return;
        int[] sizes=history?
            (width<730?new[]{184,0,54,76,76}:new[]{200,0,126,145,148}):
            width>=778 && width<925 ? new[]{46,0,50,70,74,74,Math.Min(186,width/5),106,46} :
            new[]{width<650?44:54,0,width>=720?58:-1,width<650?60:76,width<650?72:84,width>=620?84:-1,
                width>=925?Math.Min(248,width/5):-1,width<650?94:124,width<650?42:54};
        if(history&&width<730){
            string[] titles={"完成时间","方式","节点","普通 AI","Gemini"};
            for(int i=0;i<5;i++)Columns[i].HeaderText=titles[i];
        }else if(history){
            foreach(DataGridViewColumn col in Columns)col.HeaderText=col.Name;
        }
        int free=width;
        for(int i=0;i<sizes.Length;i++){
            if(sizes[i]==0)continue;
            Columns[i].Visible=sizes[i]>0;
            if(sizes[i]>0){Columns[i].Width=Ui.Px(sizes[i]);free-=sizes[i];}
        }
        Columns[1].Width=Ui.Px(Math.Max(40,free));
        Columns[1].AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;
    }
    void HoverRow(int index){
        if(index==hover)return;
        if(hover>=0&&hover<RowCount)InvalidateRow(hover);
        hover=index;
        if(hover>=0&&hover<RowCount)InvalidateRow(hover);
    }
    static bool IsFailure(string value){
        return value.Contains("异常")||value.Contains("失败")||value.Contains("限制")||value.Contains("不符");
    }
    void StyleRow(object sender,DataGridViewCellFormattingEventArgs e){
        if(e.RowIndex<0)return;
        var style=e.CellStyle;
        style.BackColor=hover==e.RowIndex?Theme.Sand:Theme.Paper;
        style.ForeColor=Theme.Ink;
        if(history)return;
        string value=Convert.ToString(e.Value);
        if(value=="—")style.ForeColor=Theme.Quiet;
        else if(e.ColumnIndex==0)style.ForeColor=Theme.Quiet;
        else if(e.ColumnIndex==3&&value=="入选")style.ForeColor=Theme.Green;
        else if(e.ColumnIndex==7){
            if(value=="三轮通过")style.ForeColor=Theme.Green;
            else if(IsFailure(value))style.ForeColor=Theme.Red;
            else style.ForeColor=Theme.Quiet;
        }
    }
    void DrawCell(object sender,DataGridViewCellPaintingEventArgs e){
        if(history || e.RowIndex<0){Theme.PaintCell(e,true,e.RowIndex<0?Theme.Line:Theme.RowRule);return;}
        string val=Convert.ToString(e.Value);
        bool failed=e.ColumnIndex==7&&IsFailure(val);
        bool arrow=e.ColumnIndex==8;
        Theme.PaintCell(e,!failed&&!arrow,Theme.RowRule);
        var r=e.CellBounds;
        if(failed)Theme.DrawWarning(e.Graphics,r,val);
        if(arrow){
            var saved=e.Graphics.Save();
            Ui.Canvas(e.Graphics);
            Theme.Glyph(e.Graphics,"next",Ui.Dip(r.Left+r.Width/2)-8,Ui.Dip(r.Top+r.Height/2)-8,Theme.Quiet);
            e.Graphics.Restore(saved);
        }
    }
    void ShowDetails(int index){if(Details!=null)Details(index);}
    protected override bool ProcessCmdKey(ref Message m,Keys keys){
        if(!history&&keys==Keys.Enter&&CurrentRow!=null){ShowDetails(CurrentRow.Index);return true;}
        return base.ProcessCmdKey(ref m,keys);
    }
    // Preserve the visible node across periodic refreshes, including a new ranking.
    internal void Replace(string[][] data,string[] keys,bool reset){
        int first=FirstDisplayedScrollingRowIndex,selected=SelectedRows.Count==0?-1:SelectedRows[0].Index;
        string anchor=first<0||reset?null:Rows[first].Tag as string;
        string pick=selected<0||reset?null:Rows[selected].Tag as string;
        int col=CurrentCell==null?1:CurrentCell.ColumnIndex;
        HoverRow(-1);
        BeginRows();
        try{
            Rows.Clear();
            for(int i=0;i<data.Length;i++)Rows[Rows.Add(data[i])].Tag=keys[i];
            if(data.Length==0)return;
            int current=Array.IndexOf(keys,pick),restored=Array.IndexOf(keys,anchor);
            if(current>=0)CurrentCell=Rows[current].Cells[Columns[col].Visible?col:1];
            else ClearSelection();
            if(Visible&&ClientSize.Height>ColumnHeadersHeight)FirstDisplayedScrollingRowIndex=restored>=0?restored:reset?0:Math.Max(0,Math.Min(first,RowCount-1));
        }finally{EndRows();}
    }
}
