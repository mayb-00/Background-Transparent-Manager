namespace BTM.App;

// Only the unconfigured public UI reaches this page. Never fall back to a mock
// scan for a command, a broken profile, or a failed real scan.
internal sealed class WelcomeForm : Form
{
    internal BTM.Core.Rule? Selected { get; private set; }

    internal WelcomeForm()
    {
        Text = "后台透明管家 · 开始使用";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.White;
        ClientSize = new Size(540, 354);
        Font = new Font("Microsoft YaHei UI", 10);
        var title = new Label { Text = "先了解应用如何在后台运行", AutoSize = true, Left = 30, Top = 28,
            Font = new Font(Font.FontFamily, 16, FontStyle.Bold), ForeColor = Color.FromArgb(15, 23, 42) };
        var intro = new Label { Left = 32, Top = 86, Width = 478, Height = 86,
            Text = "这是公开只读版，尚未配置本地应用规则。可以用虚构示例体验启动项、后台组件与恢复流程。演示不会扫描或修改本机配置。" };
        var rules = new Label { Left = 32, Top = 177, Width = 478, Height = 86, BackColor = Color.FromArgb(242, 247, 248), Padding = new Padding(12),
            Text = "已有只读规则？可直接打开本机 JSON 文件，无需复制到程序目录。只检查选中的应用，不授予管理权限。" };
        var start = new Button { Text = "打开演示", DialogResult = DialogResult.OK, Left = 364, Top = 284, Width = 146, Height = 40,
            FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(15, 118, 110), ForeColor = Color.White };
        var close = new Button { Text = "应用中心", DialogResult = DialogResult.Retry, Left = 234, Top = 284, Width = 120, Height = 40,
            FlatStyle = FlatStyle.Flat, ForeColor = Color.FromArgb(71, 85, 105) };
        var open = new Button { Text = "打开只读规则…", Left = 32, Top = 284, Width = 192, Height = 40,
            FlatStyle = FlatStyle.Flat, ForeColor = Color.FromArgb(15, 118, 110) };
        open.Click += (_, _) =>
        {
            if (RulePicker.Choose(this) is not { } rule) return;
            Selected = rule;
            DialogResult = DialogResult.OK;
        };
        Controls.AddRange([title, intro, rules, close, open, start]);
        float factor = DeviceDpi / 96f;
        Scale(new SizeF(factor, factor));
        AcceptButton = start;
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }
}
