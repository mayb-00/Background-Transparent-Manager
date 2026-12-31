namespace BTM.App;

internal sealed class LifeView : Form
{
    internal readonly ListView Apps = new()
    {
        View = View.Details,
        MultiSelect = false,
        FullRowSelect = true,
        HideSelection = false,
        Dock = DockStyle.Fill,
        AccessibleName = "软件列表"
    };
    internal readonly TextBox Detail = new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Dock = DockStyle.Fill,
        AccessibleName = "所选软件详情"
    };
    internal readonly Button Pause = new() { Text = "暂停", AutoSize = true };
    internal readonly Button RefreshNow = new() { Text = "立即刷新", AutoSize = true };
    internal readonly Button Login = new() { Text = "登录时启动…", AutoSize = true, Enabled = false };
    internal readonly Button NativeLogin = new() { Text = "原生开机启动…", AutoSize = true, Visible = false };
    internal readonly Button CheckViewer = new() { Text = "核对监听窗口", AutoSize = true, Visible = false };
    internal readonly Button ExitPanel = new() { Text = "退出策略…", AutoSize = true, Enabled = false };
    internal readonly Button OwnLogin = new() { Text = "见微登录启动…", AutoSize = true };
    internal readonly Button ResumeChecks = new() { Text = "解除重开保护…", AutoSize = true, Visible = false };
    internal readonly Button Quit = new() { Text = "退出后台", AutoSize = true };
    internal readonly Label Status = new() { AutoSize = true, Dock = DockStyle.Fill };

    internal LifeView()
    {
        SuspendLayout();
        Text = "启动与退出";
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Microsoft YaHei UI", 10);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(840, 555);
        AutoScroll = true;

        Apps.Columns.Add("软件", 200);
        Apps.Columns.Add("运行情况", 180);
        Apps.Columns.Add("策略", 260);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        actions.Controls.AddRange([Pause, RefreshNow, Login, NativeLogin, CheckViewer, ExitPanel, ResumeChecks]);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        footer.Controls.AddRange([OwnLogin, Quit, new Label { Text = "最小化留在任务栏，关闭收进托盘。退出后台不撤销已保存的设置。", AutoSize = true, Margin = new Padding(8, 9, 0, 0) }]);

        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            MinimumSize = new Size(420, 340),
            Padding = new Padding(10),
            ColumnCount = 1,
            RowCount = 5
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 65));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.Controls.Add(actions, 0, 0);
        body.Controls.Add(Apps, 0, 1);
        body.Controls.Add(Detail, 0, 2);
        body.Controls.Add(Status, 0, 3);
        body.Controls.Add(footer, 0, 4);
        Controls.Add(body);
        ResumeLayout(true);
    }
}
