using BTM.Core;

namespace BTM.App;

internal sealed class NativeWatchForm : Form
{
    private const string Scope = "仅限抖音 8.8.1。启用后自动跟踪已在运行或后来打开、有主窗口的实例。无需从面板启动或退出抖音。\r\n" +
        "不猜测点击意图。主程序正常退出、状态稳定 5 秒并核实后，可能强制结束其专属的无窗守护和桌面挂件（包括可见挂件），可能中断后台工作。\r\n" +
        "暂停、撤销或退出后台可停止跟踪，已发出的请求无法撤回。";

    internal const string ShowRequest = @"Local\BTM.NativeWatch.Show";
    private readonly EventWaitHandle showRequest = new(false, EventResetMode.AutoReset, ShowRequest);
    private readonly ExitPolicyStore store;
    private readonly Func<ExitChoice, Func<ExitChoice>, Action<string>, CancellationToken, Task> watch;
    private readonly Label state = new() { AutoSize = true };
    private readonly TextBox status = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
    private readonly Button enable = new() { AutoSize = true, Text = "启用…" };
    private readonly Button pause = new() { AutoSize = true, Text = "暂停" };
    private readonly Button revoke = new() { AutoSize = true, Text = "撤销" };
    private readonly ContextMenuStrip menu = new();
    private readonly NotifyIcon tray = new();
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 250 };
    private ExitChoice? choice;
    private Session? active;
    private bool quitting;
    private Task worker = Task.CompletedTask;
    private readonly Queue<string> events = new();

    internal NativeWatchForm(string binding, Func<ExitChoice, Func<ExitChoice>, Action<string>, CancellationToken, Task> watch)
    {
        store = new(binding);
        this.watch = watch;
        Text = "见微 · 抖音退出跟踪（普通权限）";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);
        int width = LogicalToDeviceUnits(480);
        Label Paragraph(string text) => new() { AutoSize = true, MaximumSize = new Size(width, 0), Text = text };
        var body = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var quit = new Button { AutoSize = true, Text = "退出后台" };
        actions.Controls.AddRange([enable, pause, revoke, quit]);
        status.Size = new Size(width, LogicalToDeviceUnits(96));
        var login = new Button { AutoSize = true };
        void RefreshLogin()
        {
            try { login.Text = NativeWatchLogin.Registered() ? "取消见微的登录启动…" : "让见微随登录启动…"; }
            catch (Exception e) when (e is not OutOfMemoryException)
            { login.Text = "登录启动不可用，请核对安装位置或现有登记"; login.Enabled = false; }
        }
        RefreshLogin();
        login.Click += (_, _) =>
        {
            try
            {
                bool enableLogin = !NativeWatchLogin.Registered();
                string prompt = enableLogin ? "登录 Windows 后打开见微，按已保存的抖音策略运行？不会修改抖音的开机设置。" :
                    "删除本程序创建的见微登录启动登记？不影响当前跟踪。";
                if (MessageBox.Show(this, prompt, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                NativeWatchLogin.Change(enableLogin);
                MessageBox.Show(this, enableLogin ? "已核对登记。实际登录启动还取决于 Windows 设置。" : "已核对登记移除。", Text);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            { MessageBox.Show(this, "未确认登录登记结果，请核对 Windows 启动应用。", Text); }
            finally { RefreshLogin(); }
        };
        body.Controls.AddRange([state, Paragraph(Scope), actions, status, login,
            Paragraph("最小化或关闭窗口收至托盘。双击托盘图标或再次打开入口显示面板。退出后台保留设置，不退出抖音。登录启动单独选择。")]);
        Controls.Add(body);

        menu.Items.Add("显示面板", null, (_, _) => RestorePanel());
        menu.Items.Add("退出后台", null, (_, _) => Quit());
        tray.ContextMenuStrip = menu;
        tray.Icon = Icon ?? SystemIcons.Application;
        tray.DoubleClick += (_, _) => RestorePanel();
        quit.Click += (_, _) => Quit();
        enable.Click += (_, _) =>
        {
            if (MessageBox.Show(this, Scope + "\r\n\r\n是否保存并启用自动跟踪？", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                Apply(ExitMode.Enabled, confirmed: true);
        };
        pause.Click += (_, _) => Apply(choice?.Mode == ExitMode.Paused ? ExitMode.Enabled : ExitMode.Paused);
        revoke.Click += (_, _) => Apply(ExitMode.Off);
        refresh.Tick += (_, _) =>
        {
            if (!quitting && showRequest.WaitOne(0)) RestorePanel();
            if (active?.TakeStatus() is string message)
            {
                events.Enqueue(message);
                while (events.Count > 8) events.Dequeue();
                status.Lines = events.ToArray();
                status.SelectionStart = status.TextLength;
                status.ScrollToCaret();
            }
        };
        Shown += (_, _) =>
        {
            Apply();
            tray.Visible = true;
            refresh.Start();
        };
        Resize += (_, _) =>
        {
            if (!quitting && tray.Visible && WindowState == FormWindowState.Minimized) Hide();
        };
        FormClosing += (_, e) =>
        {
            if (!quitting && tray.Visible && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            quitting = true;
            StopWatching();
        };
    }

    private void RestorePanel()
    {
        if (quitting) return;
        WindowState = FormWindowState.Normal;
        Show();
        Activate();
    }

    private void Quit()
    {
        quitting = true;
        Close();
    }

    private void Apply(ExitMode? next = null, bool confirmed = false)
    {
        if (quitting) return;
        StopWatching();
        try
        {
            choice = next is null ? store.Read() : store.Change(choice!, next.Value, confirmed);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            choice = null;
            status.Text = "无法核实保存的设置。已停止跟踪，请退出后台后重新打开面板核对。";
            UpdateState();
            return;
        }
        events.Clear();
        status.Text = choice.Mode == ExitMode.Enabled ? "正在查找符合条件的主窗口…" : "当前不跟踪抖音。";
        if (choice.Mode == ExitMode.Enabled) StartWatching(choice);
        UpdateState();
    }

    private void UpdateState()
    {
        var mode = choice?.Mode;
        state.Text = tray.Text = "抖音 8.8.1 · " + (mode switch
        {
            ExitMode.Off => "未启用",
            ExitMode.Paused => "已暂停",
            ExitMode.Enabled => active is null ? "已启用，但跟踪已停止" : "跟踪中",
            _ => "设置未确认"
        });
        enable.Enabled = mode == ExitMode.Off;
        pause.Text = mode == ExitMode.Paused ? "恢复" : "暂停";
        pause.Enabled = revoke.Enabled = mode is ExitMode.Enabled or ExitMode.Paused;
    }

    private async void StartWatching(ExitChoice initial)
    {
        await using var session = active = new Session();
        var token = session.Source.Token;
        ExitChoice ReadCurrent()
        {
            token.ThrowIfCancellationRequested();
            var current = store.Read();
            token.ThrowIfCancellationRequested();
            return current;
        }

        string result = "跟踪已结束。";
        try
        {
            var prior = worker;
            worker = Task.Run(async () =>
            {
                await prior.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                token.ThrowIfCancellationRequested();
                await watch(initial, ReadCurrent, session.Report, token);
            });
            await worker;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            result = "跟踪中断，未确认最终状态。";
        }
        if (active != session || quitting) return;
        active = null;
        status.Text = result + "如需重新跟踪，请先暂停再恢复。";
        UpdateState();
        RestorePanel();
    }

    private void StopWatching()
    {
        var previous = active;
        active = null;
        lock (CatalogRuntime.ExitRound.NativeDispatch) previous?.Cancel();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            quitting = true;
            StopWatching();
            refresh.Dispose();
            showRequest.Dispose();
            tray.Dispose();
            menu.Dispose();
        }
        base.Dispose(disposing);
    }

    // Each run owns one bounded status slot; late reports never enter the UI queue.
    private sealed class Session : IAsyncDisposable
    {
        internal CancellationTokenSource Source { get; } = new();
        private Task? cancellation;
        private string? latest;

        internal void Report(string text) => Interlocked.Exchange(ref latest,
            text is { Length: > 512 } ? text[..511] + "…" : text);

        internal string? TakeStatus() => Interlocked.Exchange(ref latest, null);
        internal void Cancel() => cancellation ??= CancelAsync();

        private async Task CancelAsync()
        {
            try { await Source.CancelAsync().ConfigureAwait(false); }
            catch (AggregateException) { /* Cancellation is final even if a callback failed. */ }
        }

        public async ValueTask DisposeAsync()
        {
            // Also invalidate retained read callbacks when the watcher returns by itself.
            await (cancellation ??= CancelAsync());
            Source.Dispose();
        }
    }
}
