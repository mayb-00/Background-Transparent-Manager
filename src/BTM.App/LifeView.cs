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
    internal readonly Button CheckViewer = new() { Text = "核对监听窗口", AutoSize = true, Visible = false };
    internal readonly Button ExitPanel = new() { Text = "退出策略…", AutoSize = true, Enabled = false };
    internal readonly Label Status = new() { AutoSize = true, Dock = DockStyle.Fill };

    internal LifeView()
    {
        SuspendLayout();
        Text = "启动与退出";
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Microsoft YaHei UI", 10);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(720, 480);
        AutoScroll = true;

        Apps.Columns.Add("软件", 200);
        Apps.Columns.Add("运行情况", 180);
        Apps.Columns.Add("策略", 260);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        actions.Controls.AddRange([Pause, RefreshNow, Login, CheckViewer, ExitPanel]);

        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            MinimumSize = new Size(420, 340),
            Padding = new Padding(10),
            ColumnCount = 1,
            RowCount = 4
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 65));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.Controls.Add(actions, 0, 0);
        body.Controls.Add(Apps, 0, 1);
        body.Controls.Add(Detail, 0, 2);
        body.Controls.Add(Status, 0, 3);
        Controls.Add(body);
        ResumeLayout(true);
    }
}
