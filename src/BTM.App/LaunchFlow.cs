using BTM.Core;

namespace BTM.App;

internal sealed record LaunchOutcome(string Text, bool CloseQuietly = false, int ExitCode = 0);

// Called on the WinForms thread by both launch surfaces. Only scans and session work
// run off-thread; the cross-process admission is released on the acquiring thread.
internal static class LaunchFlow
{
    internal static async Task<LaunchOutcome> Run(Form window, LabProfile profile, IProgress<string> progress,
        CancellationToken token, bool trayMode = false)
    {
        ManagedSession.RequireDesktop(profile);
        using var slot = new LaunchSlot(profile.LaunchScope);
        var admission = slot.Enter(requestReopen: true);
        if (admission == LaunchAdmission.ReopenRequested)
        {
            progress.Report("已撤销旧会话的清理许可，正在等待旧观察结束…");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                do
                {
                    await Task.Delay(100, timeout.Token);
                    token.ThrowIfCancellationRequested();
                    admission = slot.Enter(requestReopen: false);
                } while (admission != LaunchAdmission.Acquired);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                return new("旧观察尚未结束，未启动新会话。请稍后重试。", ExitCode: 1);
            }
        }
        if (admission != LaunchAdmission.Acquired) return new("该应用已有受管启动请求或会话，未重复启动。", ExitCode: 1);

        var session = new ManagedSession(profile);
        try
        {
            progress.Report("正在复核启动条件…");
            var approved = await Task.Run(session.Prepare, token);
            token.ThrowIfCancellationRequested();
            var prior = approved.Length == 0 ? "" : "启动前将复核以下接管前组件，身份不符则取消：\n" +
                string.Join("\n", approved.Select(p => $"• {p.File}（PID {p.Pid}）：" +
                    (p.File.Equals(Path.GetFileName(profile.Rule.Task.Target), StringComparison.OrdinalIgnoreCase)
                        ? "结束计划任务守护进程" : "仅请求正常关闭原挂件"))) + "\n\n";
            string surface = trayMode ? "可从 Windows 通知区域的 BTM 图标查看状态或停止观察。" : "请保留管家窗口，可以最小化。";
            if (!Ask(window, "按需运行", prior + $"以普通权限启动{profile.Rule.DisplayName}。{surface}\n\n主程序与托盘结束后，如有符合条件的后台残留，管家会在你确认后尝试关闭；必要时可能强制结束已核验的残留进程。更新、重开或归属不明时跳过。\n\n本地记录会话时间、退出码和清理结果。是否同意？", "同意启动", "取消", trayMode,
                () => token.IsCancellationRequested))
                return new("已取消启动，未处理任何组件。", CloseQuietly: true, ExitCode: 2);
            return await Task.Run(() => session.Run(progress, token, approved, slot, ConfirmExit), token);
        }
        catch (OperationCanceledException) when (slot.Reopened)
        {
            session.Trace("cleanup-stopped-managed-reopen");
            return new("收到受管重开请求，旧会话不再清理。", CloseQuietly: true);
        }
        catch (OperationCanceledException) { return new("会话观察已停止。", CloseQuietly: true, ExitCode: 2); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            session.Trace("paused " + ex.GetType().Name);
            return new("本次会话已暂停：" + ex.Message, ExitCode: 1);
        }

        Task<bool> ConfirmExit()
        {
            var expiry = System.Diagnostics.Stopwatch.StartNew();
            return window.InvokeAsync(() => Ask(window, "确认本次退出",
                $"刚才是你主动退出了{profile.Rule.DisplayName}吗？\n\n从托盘退出，或点击 × 直接退出，都属于主动退出。\n若是闪退、自动重启、已经重新打开或不确定，请选“否”。\n确认后，管家会复查是否重开或更新，再清理本次启动的后台残留。",
                "是，清理残留", "否", trayMode,
                () => token.IsCancellationRequested || slot.Reopened || expiry.Elapsed >= TimeSpan.FromMinutes(2),
                () => session.Trace("exit-confirm-shown")));
        }
    }

    private static bool Ask(Form owner, string title, string text, string accept, string decline,
        bool trayMode, Func<bool> cancelled, Action? shown = null)
    {
        if (cancelled()) return false;
        using var prompt = new Form
        {
            Text = title, TopMost = trayMode || shown != null, ShowInTaskbar = trayMode,
            StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(18), Font = owner.Font
        };
        var no = new Button { Text = decline, DialogResult = DialogResult.No, AutoSize = true };
        var yes = new Button { Text = accept, DialogResult = DialogResult.Yes, AutoSize = true };
        var layout = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        layout.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(480, 0), Text = text });
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right };
        actions.Controls.AddRange([no, yes]);
        layout.Controls.Add(actions);
        prompt.Controls.Add(layout);
        prompt.AcceptButton = prompt.CancelButton = no;
        using var watch = new System.Windows.Forms.Timer { Interval = 100 };
        watch.Tick += (_, _) => { if (cancelled()) prompt.DialogResult = DialogResult.No; };
        prompt.Shown += (_, _) => { no.Focus(); shown?.Invoke(); watch.Start(); };
        return prompt.ShowDialog(owner) == DialogResult.Yes && !cancelled();
    }
}
