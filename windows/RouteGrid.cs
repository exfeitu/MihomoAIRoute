using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed class RouteGrid : DataGridView {
    readonly bool history;
    int hover=-1;
    internal Action<int> Details;
    internal RouteGrid(Control host,bool isHistory){
        history=isHistory;
        AccessibleName=history?"检测历史":"节点排名";
        DoubleBuffered=true;
        ReadOnly=true;
        BorderStyle=BorderStyle.None;
        BackgroundColor=Theme.Paper;
        GridColor=Color.FromArgb(232,230,222);
        CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
        ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
        ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        ColumnHeadersHeight = 36;
        RowHeadersVisible = false;
        RowTemplate.Height = 40;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        MultiSelect = false;
        AllowUserToResizeRows = AllowUserToResizeColumns = AllowUserToAddRows = AllowUserToDeleteRows = false;
        EnableHeadersVisualStyles = false;
        ScrollBars = ScrollBars.Vertical;
        DefaultCellStyle = new DataGridViewCellStyle {
            Font = Theme.Body, ForeColor = Theme.Ink, BackColor = Theme.Paper, Padding = new Padding(6, 0, 6, 0),
            SelectionBackColor = Theme.Warm, SelectionForeColor = Theme.Ink, WrapMode = DataGridViewTriState.False
        };
        ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle {
            BackColor = Theme.Paper, ForeColor = Theme.Quiet, Font = Theme.Small,
            SelectionBackColor = Theme.Paper, SelectionForeColor = Theme.Quiet, Padding = new Padding(6, 0, 6, 0),
            WrapMode = DataGridViewTriState.False
        };
        if(history){
            Add("完成时间",true,false);Add("检测方式",false,false);Add("检测节点",true,true);
            Add("普通 AI 候选",true,true);Add("Gemini 候选",true,true);
        }else{
            Add("顺位",true,true);Add("节点",false,false);Add("地区",true,true);
            Add("普通 AI",false,true);Add("延迟 ms",true,true);Add("评分 ms",true,true);
            Add("三轮耗时 ms",true,true);Add("检测结果",false,false);Add("详情",false,true);
            Columns[0].ToolTipText="Gemini 备用顺序。未入选的线路不显示顺位。";
            Columns[4].ToolTipText="静态资源响应时间，单位为毫秒。";
            Columns[5].ToolTipText="三轮平均值与最大值的均值，越低越优先。";
            Columns[6].ToolTipText="每轮为应用页、登录入口和静态资源耗时之和。";
            CellClick+=(s,e)=>{if(e.RowIndex>=0&&e.ColumnIndex==8)ShowDetails(e.RowIndex);};
            CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0&&e.ColumnIndex!=8)ShowDetails(e.RowIndex);};
            CellPainting+=DrawCell;
        }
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
        ColumnHeadersDefaultCellStyle.BackColor=Theme.Paper;
        ColumnHeadersDefaultCellStyle.ForeColor=Theme.Quiet;
        ColumnHeadersDefaultCellStyle.SelectionBackColor=Theme.Paper;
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
        int width=ClientSize.Width-SystemInformation.VerticalScrollBarWidth-2;
        if(width<430)return;
        int[] sizes=history?
            (width<730?new[]{184,0,54,76,76}:new[]{200,0,126,145,148}):
            new[]{60,0,width>=650?62:-1,76,width>=750?87:-1,width>=660?88:-1,
                width>=955?Math.Min(260,width/5):-1,128,60};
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
            if(sizes[i]>0){Columns[i].Width=sizes[i];free-=sizes[i];}
        }
        Columns[1].Width=Math.Max(40,free);
        Columns[1].AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;
    }
    void HoverRow(int index){
        if(index==hover)return;
        if(hover>=0&&hover<RowCount)InvalidateRow(hover);
        hover=index;
        if(hover>=0&&hover<RowCount)InvalidateRow(hover);
    }
    void StyleRow(object sender,DataGridViewCellFormattingEventArgs e){
        if(e.RowIndex<0)return;
        var style=e.CellStyle;
        if(hover==e.RowIndex)style.BackColor=Theme.Sand;
        if(history)return;
        string value=Convert.ToString(e.Value);
        if(value=="—")style.ForeColor=Theme.Quiet;
        else if(e.ColumnIndex==0)style.ForeColor=Theme.Clay;
        else if(e.ColumnIndex==3&&value=="入选")style.ForeColor=Theme.Green;
        else if(e.ColumnIndex==7){
            if(value=="三轮通过")style.ForeColor=Theme.Green;
            else if(value.Contains("异常")||value.Contains("失败")||value.Contains("限制")||value.Contains("不符"))style.ForeColor=Theme.Red;
            else style.ForeColor=Theme.Quiet;
        }
    }
    void DrawCell(object sender,DataGridViewCellPaintingEventArgs e){
        if(e.RowIndex==-1){
            e.Paint(e.ClipBounds,DataGridViewPaintParts.All);
            using(var p=new Pen(Theme.Line))e.Graphics.DrawLine(p,e.CellBounds.Left,e.CellBounds.Bottom-1,e.CellBounds.Right,e.CellBounds.Bottom-1);
            e.Handled=true;
            return;
        }
        if(e.RowIndex<0)return;
        string val=Convert.ToString(e.Value);
        if(e.ColumnIndex==0&&val!="—"){
            e.PaintBackground(e.ClipBounds,true);
            Theme.DrawPill(e.Graphics,e.CellBounds,val,Theme.NumberSmall,Theme.Clay,Theme.Warm,true);
            e.Handled=true;
            return;
        }
        if(e.ColumnIndex==3&&val=="入选"){
            e.PaintBackground(e.ClipBounds,true);
            Theme.DrawPill(e.Graphics,e.CellBounds,val,Theme.Small,Theme.Green,Theme.GreenSoft,true);
            e.Handled=true;
            return;
        }
        if(e.ColumnIndex==7&&!string.IsNullOrEmpty(val)){
            if(val=="三轮通过"){
                e.PaintBackground(e.ClipBounds,true);
                Theme.DrawPill(e.Graphics,e.CellBounds,val,Theme.Small,Theme.Green,Theme.GreenSoft,false);
                e.Handled=true;
                return;
            }
            if(val.Contains("异常")||val.Contains("失败")||val.Contains("限制")||val.Contains("不符")){
                e.PaintBackground(e.ClipBounds,true);
                Theme.DrawPill(e.Graphics,e.CellBounds,val,Theme.Small,Theme.Red,Theme.RedSoft,false);
                e.Handled=true;
                return;
            }
        }
        if(e.ColumnIndex!=8)return;
        e.PaintBackground(e.ClipBounds,true);
        var r=e.CellBounds;
        Theme.Glyph(e.Graphics,"next",r.Left+(r.Width-16)/2,r.Top+(r.Height-16)/2,Theme.Quiet);
        e.Handled=true;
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
        SuspendLayout();
        try{
            Rows.Clear();
            for(int i=0;i<data.Length;i++)Rows[Rows.Add(data[i])].Tag=keys[i];
            if(data.Length==0)return;
            int current=Array.IndexOf(keys,pick),restored=Array.IndexOf(keys,anchor);
            if(current>=0)CurrentCell=Rows[current].Cells[Columns[col].Visible?col:1];
            else ClearSelection();
            if(Visible&&ClientSize.Height>ColumnHeadersHeight)FirstDisplayedScrollingRowIndex=restored>=0?restored:reset?0:Math.Max(0,Math.Min(first,RowCount-1));
        }finally{ResumeLayout();}
    }
}
