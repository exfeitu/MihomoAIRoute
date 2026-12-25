using System;
using System.Drawing;
using System.Windows.Forms;

// RouteTray 的窗口布局。Arrange 放置控件，OnPaint 画侧栏和状态，业务逻辑在 Tray.cs。
partial class RouteTray {
    void Arrange() {
        if (Disposing || IsDisposed || WindowState == FormWindowState.Minimized) return;
        int w = Ui.Dip(ClientSize.Width), h = Ui.Dip(ClientSize.Height);
        // 用逻辑像素决定布局，避免同一窗口在高 DPI 屏幕上错误展开侧栏。
        bool narrow = w < 750;
        sidebar = narrow ? 0 : (expanded ?? w >= 1040) ? 190 : 64;
        int pad = narrow ? 15 : w < 900 ? 18 : 24;
        int l = sidebar + pad, r = w - pad, body = r-l;
        int y = narrow ? 10 : 18, intro = narrow ? 100 : 70;
        routeY = narrow ? 170 : 154;
        SuspendLayout();
        var nav = new[] { nodes, records, traffic, appearance, settings };
        for (int i = 0; i < nav.Length; i++) {
            var button = nav[i];
            button.InSidebar = !narrow;
            if (!narrow)
                button.Place(12, i < 3 ? 76 + i * 42 : h - 14 - (5 - i) * 42, sidebar - 24, 38);
            button.Invalidate();
        }
        if (narrow) {
            nodes.Place(l, 54, 128, 34);
            records.Place(l+132, 54, 103, 34);
            traffic.Place(l+239, 54, 103, 34);
            appearance.Place(r-74, y, 34, 34);
            settings.Place(r-36, y, 34, 34);
        }
        bool ledgerHeader = activePage == 2 && !narrow && body >= 650;
        Control header = ledgerHeader ? (Control)trafficPanel : this;
        if (fold.Parent != header) {
            fold.Parent = header;
            title.Parent = header;
        }
        fold.Visible = !narrow;
        fold.Place(ledgerHeader ? 0 : l, ledgerHeader ? 0 : y, 32, 34);
        hint.SetToolTip(fold, fold.AccessibleName = sidebar == 64 ? "展开侧栏" : "收起侧栏");
        title.Font = narrow ? Theme.Brand : Theme.Heading;
        title.Text = narrow ? Text : pages[activePage];
        title.Place(ledgerHeader ? 40 : l+(narrow ? 34 : 40), ledgerHeader ? 0 : y, narrow ? 165 : 88, 34);
        top.Visible = full.Visible = !ledgerHeader;
        int edge = narrow ? r-82 : r;
        full.Place(edge-112, y, 112, 34);
        top.Place(edge-(narrow ? 192 : 246), y, narrow ? 72 : 126, 34);
        top.Text = narrow ? "复测" : "复测优先节点";
        top.AccessibleName = "复测优先节点";
        int filterX = narrow ? r-134 : edge-394;
        filter.Place(filterX, narrow ? 54 : y, 134, 34);
        int nameWidth = (activePage == 0 ? filterX : edge-246) - l - 144;
        profile.Visible = !narrow && !ledgerHeader && nameWidth >= 72;
        profile.Place(l+130, y, Math.Max(0,nameWidth), 34);

        int gap = narrow ? 10 : 14, half = (body-gap)/2;
        gem.Place(l, intro, half, routeY-intro-12);
        ai.Place(l+half+gap, intro, body-half-gap, routeY-intro-12);
        int gridHeight = h - routeY - Footer;
        table.Place(l, routeY, body, table.RowCount > 0 ? gridHeight : 36);
        history.Place(l, routeY, body, history.RowCount > 0 ? gridHeight : 36);
        int ledgerY = ledgerHeader ? y : intro;
        trafficPanel.PlaceLedger(l, ledgerY, body, h - ledgerY - Footer - 2, ledgerHeader);
        empty.Place(l+14, routeY+40, body-28, Math.Max(58,gridHeight-44));
        pause.Place(r - 77, h - 39, 78, 34);
        stamp.Place(r - 324, h - 39, 234, 34);
        stamp.Visible = body >= 680;
        status.Place(l + 17, h - 39, body - (body >= 680 ? 324 : 79) - 23, 34);
        ResumeLayout();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        if (table == null) return;
        var g = e.Graphics;
        int w = Ui.Dip(ClientSize.Width), h = Ui.Dip(ClientSize.Height);
        if (sidebar > 0) {
            using (var fill = new SolidBrush(Theme.Sidebar)) g.FillRectangle(fill, 0, 0, Ui.Px(sidebar), ClientSize.Height);
        }
        int catX = sidebar > 0 ? 19 : 15;
        g.DrawIcon(headerIcon, new Rectangle(Ui.Px(catX), Ui.Px(sidebar > 0 ? 22 : 14), Ui.Px(26), Ui.Px(26)));
        Ui.Canvas(g);
        int l = Ui.Dip(table.Left);
        if (sidebar == 190) {
            Ui.Caption(g, Text, Theme.Brand, new Rectangle(52,17,132,36), Theme.Ink);
            if (h >= 470 && meterStatus.status != null) DrawUsage(g, h-222);
        }
        using (var p = new Pen(Theme.Line, 1f / Ui.Scale)) {
            if (sidebar > 0) g.DrawLine(p,sidebar,0,sidebar,h);
            g.DrawLine(p,sidebar,h-Footer,w,h-Footer);
        }
        if (current.busy && current.total > 0) {
            using (var p = new Pen(Theme.Clay, 2)) g.DrawLine(p, sidebar, h-Footer,
                sidebar + (w-sidebar)*current.done/current.total, h-Footer);
        }
        using (var b = new SolidBrush(status.ForeColor)) g.FillEllipse(b,l+1,h-26,8,8);
    }

    void DrawUsage(Graphics g, int y) {
        var ms = meterStatus;
        Ui.Caption(g, meterPaused ? "今日代理流量 · 已暂停" : "今日代理流量", Theme.Tiny, new Rectangle(23,y,150,20), Theme.Quiet);
        Ui.Caption(g, ms.today == null ? "—" : Theme.FormatBytes(ms.today.proxyTotal), Theme.Metric,
            new Rectangle(22,y+21,154,29), Theme.Ink);
        for (int i=0;i<2;i++) {
            int row = y+55+i*23;
            Ui.Caption(g, i==0 ? "↓  下载" : "↑  上传", Theme.Small, new Rectangle(23,row,64,20),
                i==0 ? Theme.DownloadText : Theme.UploadText);
            Ui.Caption(g, meterPaused ? "—" : Theme.FormatSpeed(i==0 ? ms.downSpeed : ms.upSpeed),
                Theme.NumberSmall, new Rectangle(82,row,85,20), Theme.Quiet, StringAlignment.Far);
        }
        using(var pen=new Pen(Theme.Line,1f/Ui.Scale)) g.DrawLine(pen,22,y+111,sidebar-22,y+111);
    }
}
