namespace BTM.App;

internal static class ExitDeclaration
{
    internal static void Show(Form owner, ObservationLifetime lifetime)
    {
        var intent = lifetime.Intent;
        var targets = intent.Preview();
        if (targets.Length == 0 || lifetime.IsCancellationRequested)
        {
            MessageBox.Show(owner, "仅普通首轮、原主程序与托盘仍在且本轮组件完整时可预约。当前仍按原退出流程处理。", "本次退出");
            return;
        }
        using var form = new Form { Text = "本次退出 · 仅生效一次", StartPosition = FormStartPosition.CenterScreen,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(16), Font = owner.Font,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false };
        var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        form.Controls.Add(panel);
        panel.Controls.Add(new Label { MaximumSize = new Size(450, 0), AutoSize = true, Text =
            "请先选择本次允许处理的组件，再于 30 秒内自行正常退出应用。管家不会关闭主程序。\n\n仅当原实例完整、退出时序与复核均符合要求时，不再弹窗，尝试关闭所选组件，必要时定向强制结束。本次明确选择优先于自动保留。锁屏、超时或异常不沿用。" });
        var list = new CheckedListBox { Width = 445, CheckOnClick = true, HorizontalScrollbar = true };
        foreach (var p in targets) list.Items.Add($"{p.Label} · {p.File} ({p.Pid})", false);
        list.Height = Math.Min(6, targets.Length) * list.ItemHeight + 8;
        panel.Controls.Add(list);
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
        var revoke = new Button { Text = "撤销本轮预约", AutoSize = true, DialogResult = DialogResult.No };
        var approve = new Button { Text = "授权本次退出后清理所选项", AutoSize = true, Enabled = false, DialogResult = DialogResult.Yes };
        buttons.Controls.AddRange([cancel, revoke, approve]);
        panel.Controls.Add(buttons);
        form.AcceptButton = form.CancelButton = cancel;
        using var timer = new System.Windows.Forms.Timer { Interval = 150 };
        timer.Tick += (_, _) =>
        {
            if (lifetime.IsCancellationRequested || intent.Preview().Length == 0) form.Close();
            else approve.Enabled = list.CheckedIndices.Count > 0;
        };
        timer.Start();
        var result = form.ShowDialog(owner);
        timer.Stop();
        if (result == DialogResult.No) intent.Revoke();
        if (result == DialogResult.Yes && !lifetime.IsCancellationRequested)
            intent.Approve(list.CheckedIndices.Cast<int>().Select(i => targets[i]).ToArray());
    }
}
