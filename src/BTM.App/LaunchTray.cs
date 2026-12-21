namespace BTM.App;

// The CLI gets one WinForms message loop and no normal window. The hidden
// form only dispatches UI work and owns confirmation dialogs on this thread.
internal sealed class LaunchTray : ApplicationContext
{
    private readonly Form anchor = new() { ShowInTaskbar = false };
    private readonly ObservationLifetime lifetime = new();
    private readonly ContextMenuStrip menu = new();
    private readonly ToolStripMenuItem line = new("正在检查…") { Enabled = false };
    private readonly ToolStripMenuItem stop = new("停止观察（不退出应用）");
    private readonly ToolStripMenuItem details = new("查看完整状态…") { Visible = false };
    private readonly System.Windows.Forms.Timer finish = new() { Interval = 10000 };
    private readonly NotifyIcon tray;
    private readonly Icon? icon;
    private readonly LabProfile profile;
    private bool done, disposed;
    internal int Result { get; private set; } = 1;

    internal LaunchTray(LabProfile profile)
    {
        this.profile = profile;
        // Application.Run automatically shows ApplicationContext.MainForm.
        // Keep this dispatcher off that property and own its lifetime explicitly.
        _ = anchor.Handle;
        anchor.FormClosing += (_, _) => { if (!disposed) lifetime.Cancel(StopSource.HostClosing); };
        menu.Items.Add(new ToolStripMenuItem(profile.Rule.DisplayName + " · 后台透明管家") { Enabled = false });
        menu.Items.Add(line);
        menu.Items.Add(new ToolStripSeparator());
        if (Environment.ProcessPath is string path && Path.GetFileName(path).Equals("BTM.exe", StringComparison.OrdinalIgnoreCase))
        {
            // The user explicitly opens a normal window. Its lifetime is independent
            // of this observer, so ending observation won't close the dashboard.
            void OpenDashboard()
            {
                try
                {
                    using var opened = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path)
                        { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory });
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { ShowStatus("无法打开管家，请从安装目录启动。"); }
            }
            menu.Items.Add("打开管家概览", null, (_, _) => OpenDashboard());
        }
        menu.Items.Add(details);
        if (profile is { Host: not null, LaunchId: string id })
        {
            if (profile.Session.AllowLockResume && !profile.Session.ExtendedLockWait)
                menu.Items.Add("本次退出预约 / 撤销…", null, (_, _) => ExitDeclaration.Show(anchor, lifetime));
            PreferenceMenu.AddTo(menu, anchor, id, profile.Session.AllowPreservedStart);
        }
        menu.Items.Add(stop);
        stop.Click += (_, _) =>
        {
            if (done) { ExitThread(); return; }
            lifetime.Cancel(StopSource.TrayMenu);
            stop.Enabled = false;
            ShowStatus("正在停止观察…");
        };
        finish.Tick += (_, _) => ExitThread();
        icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        tray = new() { Icon = icon ?? SystemIcons.Application, Text = "BTM · 按次观察", ContextMenuStrip = menu };
        Application.Idle += Start;
    }

    private async void Start(object? sender, EventArgs e)
    {
        Application.Idle -= Start;
        LaunchOutcome outcome;
        try
        {
            tray.Visible = true;
            var progress = new Progress<string>(text => { if (!disposed && !done && !lifetime.IsCancellationRequested) ShowStatus(text); });
            outcome = await LaunchFlow.Run(anchor, profile, progress, lifetime, trayMode: true, onQueueChanged: queued =>
            {
                if (disposed) return;
                tray.Text = queued ? "BTM · 等待重新启动" : "BTM · 按次观察";
                stop.Text = queued ? "取消排队（不影响上次收尾）" : "停止观察（不退出应用）";
                if (queued) tray.ShowBalloonTip(4000, "已收到启动请求", "正在完成上次退出，核验通过后继续启动，无需重复点击。", ToolTipIcon.Info);
            });
        }
        catch (OperationCanceledException) { outcome = new("会话观察已停止。", CloseQuietly: true, ExitCode: 2); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { outcome = new("未完成受管启动：" + ex.Message, ExitCode: 1); }
        if (disposed) return;
        done = true;
        Result = lifetime.IsCancellationRequested ? 2 : outcome.ExitCode;
        if (outcome.CloseQuietly || lifetime.IsCancellationRequested) { ExitThread(); return; }
        ShowStatus(outcome.Text);
        stop.Text = "关闭状态提示";
        details.Visible = true;
        details.Click += (_, _) =>
        {
            finish.Stop();
            MessageBox.Show(anchor, outcome.Text, "后台透明管家", MessageBoxButtons.OK, MessageBoxIcon.Information);
            ExitThread();
        };
        tray.BalloonTipClicked += (_, _) => details.PerformClick();
        tray.ShowBalloonTip(8000, "后台透明管家", outcome.Text, ToolTipIcon.Info);
        finish.Start();
    }

    private void ShowStatus(string text)
    {
        string oneLine = text.ReplaceLineEndings(" ");
        line.Text = oneLine.Length > 64 ? oneLine[..63] + "…" : oneLine;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            Application.Idle -= Start;
            finish.Dispose();
            tray.Visible = false;
            tray.Dispose();
            menu.Dispose();
            icon?.Dispose();
            lifetime.Cancel(StopSource.Disposing);
            anchor.Dispose();
            base.Dispose(disposing);
            lifetime.Dispose();
            return;
        }
        base.Dispose(disposing);
    }
}
