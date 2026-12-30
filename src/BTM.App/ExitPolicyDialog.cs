using BTM.Core;

namespace BTM.App;

internal sealed class ExitPolicyDialog : Form
{
    private readonly ExitPolicyStore store;
    private ExitChoice shown;
    private CatalogRuntime.ExitRound? active;
    private readonly Label state = new() { AutoSize = true };
    private readonly TextBox history = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
    private readonly Button enable = new() { Text = "启用策略…", AutoSize = true };
    private readonly Button pause = new() { Text = "暂停", AutoSize = true };
    private readonly Button revoke = new() { Text = "撤销", AutoSize = true };
    private readonly Button launch = new() { Text = "启动抖音", AutoSize = true };
    private readonly Button exit = new() { Text = "退出抖音", AutoSize = true };
    private bool closing, unknown;
    private CancellationTokenSource? cancellation;

    internal ExitPolicyDialog()
    {
        var profile = CatalogRuntime.ExitRound.Profile();
        store = new(CatalogKeep.Binding(profile));
        shown = store.Read();
        Text = "抖音 · 从本面板退出后核对无窗残留（实验）";
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false;
        Padding = new Padding(16);
        var body = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var options = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        options.Controls.AddRange([enable, pause, revoke]);
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        actions.Controls.AddRange([launch, exit]);
        int width = LogicalToDeviceUnits(490);
        history.Size = new Size(width, LogicalToDeviceUnits(160));
        body.Controls.AddRange([state, options, new Label { AutoSize = true, MaximumSize = new Size(width, 0),
            Text = "只跟随从这里启动并在这里选择退出的新一轮。直接点抖音的 × 不触发清理。\r\n退出前请先完成上传、编辑和下载。应用决定是否退出；若仍在托盘，不处理残留。\r\n暂停、撤销或关面板会停止本轮，已发出的请求无法撤回。" }, actions, history]);
        Controls.Add(body);
        enable.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "仅限抖音 " + profile.Version + "。保存后，每次从此处启动并选择退出，若主程序正常退出，见微会自动核对并结束本轮已核验的无窗专属守护和挂件。可见挂件尚未支持。强制结束可能中断后台工作。此操作不会更改抖音设置。是否启用？",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                Change(ExitMode.Enabled, true);
        };
        pause.Click += (_, _) => Change(shown.Mode == ExitMode.Paused ? ExitMode.Enabled : ExitMode.Paused);
        revoke.Click += (_, _) => Change(ExitMode.Off);
        launch.Click += async (_, _) => await StartRound();
        exit.Click += (_, _) =>
        {
            if (active?.RequestFrom(Handle) == true) { exit.Enabled = false; Note("已选择退出，正在核验原窗口。"); }
            else Note("尚未准备好，未发送退出请求。");
        };
        FormClosing += (_, e) =>
        {
            StopRound();
            if (active != null && e.CloseReason == CloseReason.UserClosing) { closing = true; e.Cancel = true; UpdateMode(); }
        };
        UpdateMode();
    }

    private void StopRound()
    {
        active?.Cancel();
        cancellation?.Cancel();
        if (active != null) Note("正在停止本轮，已发出的请求无法撤回。");
    }

    private void Note(string message) => history.AppendText(message + Environment.NewLine);

    private void UpdateMode()
    {
        if (unknown)
        {
            state.Text = "策略状态未确认";
            enable.Enabled = pause.Enabled = revoke.Enabled = launch.Enabled = exit.Enabled = false;
            return;
        }
        state.Text = shown.Mode switch { ExitMode.Enabled => "仅从本面板启动和退出时自动收尾", ExitMode.Paused => "已暂停", _ => "未启用" };
        enable.Enabled = !closing && active == null && shown.Mode == ExitMode.Off;
        pause.Text = shown.Mode == ExitMode.Paused ? "恢复" : "暂停";
        pause.Enabled = !closing && (shown.Mode == ExitMode.Enabled || shown.Mode == ExitMode.Paused && active == null);
        revoke.Enabled = !closing && shown.Mode != ExitMode.Off;
        launch.Enabled = !closing && active == null && shown.Mode == ExitMode.Enabled;
        exit.Enabled = !closing && active?.CanRequest == true && shown.Mode == ExitMode.Enabled;
    }

    private void Change(ExitMode mode, bool confirm = false)
    {
        StopRound();
        try { shown = store.Change(shown, mode, confirm); UpdateMode(); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            unknown = true;
            Note("策略写入或回读失败，状态未确认。请重新打开面板核对。");
            state.Text = "策略状态未确认";
            enable.Enabled = pause.Enabled = revoke.Enabled = launch.Enabled = exit.Enabled = false;
        }
    }

    private async Task StartRound()
    {
        if (active != null || closing || unknown || shown.Mode != ExitMode.Enabled) return;
        using var cts = new CancellationTokenSource();
        cancellation = cts;
        history.Clear();
        try
        {
            CatalogRuntime.ExitRound? current = null;
            var progress = new Progress<string>(text =>
            {
                if (IsDisposed || active != current || text == current?.Receipt) return;
                Note(text);
                UpdateMode();
            });
            var round = current = new CatalogRuntime.ExitRound(shown, store.Read, ((IProgress<string>)progress).Report, cts.Token);
            active = round; UpdateMode();
            string result = await Task.Run(round.Run);
            if (!IsDisposed) Note(result);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (!IsDisposed)
            {
                if (active != null) Note(active.Receipt);
                Note(e is OperationCanceledException ? "本轮已停止。" : "本轮未完成，未确认最终状态。不会重试。");
            }
        }
        finally
        {
            active = null; cancellation = null;
            if (!IsDisposed) { UpdateMode(); if (closing) Close(); }
        }
    }
}
