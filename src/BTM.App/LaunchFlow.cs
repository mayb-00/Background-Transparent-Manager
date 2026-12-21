using BTM.Core;

namespace BTM.App;

internal sealed record LaunchOutcome(string Text, bool CloseQuietly = false, int ExitCode = 0, bool ExplicitKeep = false);

// Called on the WinForms thread by both launch surfaces. Only scans and session work
// run off-thread; the cross-process admission is released on the acquiring thread.
internal static class LaunchFlow
{
    internal static async Task<LaunchOutcome> Run(Form window, LabProfile profile, IProgress<string> progress,
        ObservationLifetime lifetime, bool trayMode = false, Action<bool>? onQueueChanged = null)
    {
        var token = lifetime.Token;
        ManagedSession.RequireDesktop(profile);
        using var slot = new LaunchSlot(profile.LaunchScope);
        var admission = slot.Enter(requestReopen: true, allowForward: profile.Host != null &&
            profile.LaunchId != null && profile.Session.AllowContinuousReopen);
        if (admission == LaunchAdmission.Forwarded)
            return new("已将重开请求交给原观察窗口，请在原窗口确认。", CloseQuietly: true);
        bool queued = admission == LaunchAdmission.Queued;
        bool reopening = admission == LaunchAdmission.ReopenRequested;
        if (queued || reopening)
        {
            if (queued) onQueueChanged?.Invoke(true);
            progress.Report(queued ? "已排队 · 上次退出正在收尾，完成后将继续启动…" : "已撤销旧确认，正在等待旧观察结束…");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(queued ? 60 : 10));
            try
            {
                do
                {
                    await Task.Delay(100, timeout.Token);
                    token.ThrowIfCancellationRequested();
                    admission = slot.Enter(requestReopen: false);
                } while (admission == LaunchAdmission.Busy);
                if (admission == LaunchAdmission.CleanupIncomplete)
                    return new("上次收尾未能确认完成，已取消排队启动。请打开管家重新检查。", ExitCode: 1);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                return new("旧观察尚未结束，未启动新会话。请稍后重试。", ExitCode: 1);
            }
            finally { if (queued) onQueueChanged?.Invoke(false); }
        }
        if (admission != LaunchAdmission.Acquired) return new("该应用已有受管启动请求或会话，未重复启动。", ExitCode: 1);

        var session = new ManagedSession(profile);
        string? saveKeep = null;
        try
        {
            progress.Report(queued ? "上次收尾已完成，正在重新核对启动条件…" : "正在复核启动条件…");
            var preparation = await Task.Run(() => session.Prepare(queued, reopening), token);
            token.ThrowIfCancellationRequested();
            var prior = preparation.ReleaseBeforeStart.Length == 0 ? "" : "启动前将复核以下接管前组件，身份不符则取消：\n" +
                string.Join("\n", preparation.ReleaseBeforeStart.Select(p => $"• {p.File}（PID {p.Pid}）：" +
                    (p.File.Equals(Path.GetFileName(profile.Rule.Task.Target), StringComparison.OrdinalIgnoreCase)
                        ? "结束计划任务守护进程" : "仅请求正常关闭原挂件"))) + "\n\n";
            bool preserving = preparation.Keep.Length != 0;
            if (preserving)
                prior = "以下组件已在运行，本次不会关闭它们。退出后它们可能继续运行：\n" +
                    string.Join("\n", preparation.Keep.Select(x => $"• {x.Instance.File}（PID {x.Instance.Pid}）")) + "\n\n";
            string? scope = LaunchPreference.Scope(profile.LaunchId, profile.LaunchScope, profile.Version,
                typeof(LaunchFlow).Module.ModuleVersionId, session.ManagedSince, profile.Host != null,
                queued, reopening, preparation.ReleaseBeforeStart.Length, preparation.Keep.Length);
            var store = scope == null ? null : new LaunchPreferenceStore(profile.LaunchId!);
            bool quick = store?.Matches(scope) == true;
            string surface = trayMode ? "可从 Windows 通知区域的 BTM 图标查看状态或停止观察。" : "请保留管家窗口，可以最小化。";
            bool remember = false;
            if (!quick && Ask(window, "按需运行", prior + $"以普通权限启动{profile.Rule.DisplayName}。{surface}\n\n主程序与托盘结束后，只对本次新启动且已核验的后台残留，在你确认后尝试关闭，必要时可能强制结束。更新、外部重开或归属不明时跳过。\n\n本地记录会话时间、退出码和清理结果。是否同意？", preserving ? "保留并启动" : "同意启动", "取消", trayMode,
                () => token.IsCancellationRequested, rememberChoice: scope == null ? null : value => remember = value) != DialogResult.Yes)
                return new("已取消启动，未处理任何组件。", CloseQuietly: true, ExitCode: 2);
            token.ThrowIfCancellationRequested();
            if (remember && store != null && scope != null && !store.Remember(scope))
                MessageBox.Show(window, "无法核对启动偏好是否保存。本次仍按你的确认启动，可在管家恢复启动询问。", "按需运行");
            var keepStore = scope == null ? null : new LaunchPreferenceStore(profile.LaunchId!, keepOnly: true);
            var outcome = await Task.Run(() => session.Run(progress, token, preparation, slot,
                (ticket, targets, gone, eligible) => ConfirmExit(preserving, ticket, targets, gone,
                    eligible ? LaunchPreference.KeepScope(scope, ticket, targets.Select(t => t.Path)) : null,
                    keepStore), ConfirmRestart, queued,
                quick ? () => store!.Matches(scope) : null), token);
            // A late click may have lost to a reopen, cancellation or all targets exiting.
            if (outcome.ExplicitKeep && saveKeep != null && !token.IsCancellationRequested && !slot.Reopened &&
                keepStore?.Remember(saveKeep) != true)
                return new("本次已保留组件，但无法确认偏好是否保存。如需取消自动保留，请在管家恢复退出询问。");
            return outcome;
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

        finally
        {
            // The worker has returned, including when a cancelled prompt returned false.
            if (lifetime.StopEvent is { } stop) session.Trace(stop);
        }

        static string ListTargets(Instance[] targets) => string.Join("\n", targets.Select(p => $"• {p.File}（PID {p.Pid}）"));

        Task<bool> ConfirmRestart(Instance[] targets)
        {
            var expiry = System.Diagnostics.Stopwatch.StartNew();
            return window.InvokeAsync(() => Ask(window, "重新启动并继续观察",
                $"旧退出确认已撤销。是否重新启动{profile.Rule.DisplayName}？\n\n继续观察以下组件：\n{ListTargets(targets)}\n\n现在不会关闭它们。最终退出时将重新询问，取消则停止观察并保留组件。",
                "重新启动并继续观察", "取消", trayMode,
                () => token.IsCancellationRequested || expiry.Elapsed >= TimeSpan.FromMinutes(2),
                () => session.Trace("continuous-reopen prompt-shown")) == DialogResult.Yes);
        }

        Task<ExitResponse> ConfirmExit(bool preserving, int ticket, Instance[] targets, Func<bool> gone,
            string? keepScope, LaunchPreferenceStore? keepStore)
        {
            var expiry = System.Diagnostics.Stopwatch.StartNew();
            string limited = preserving ? "\n启动前已有的组件不会处理。" : "";
            string scope = ticket > 1 ? "连续观察的组件" : "本次启动的组件";
            return window.InvokeAsync(() =>
            {
                saveKeep = null;
                if (keepScope != null && keepStore?.Matches(keepScope) == true)
                    return ExitResponse.KeepByPreference;
                var answer = Ask(window, "确认本次退出",
                    $"你刚刚主动退出了{profile.Rule.DisplayName}吗？\n闪退、重启或已重新打开，请选“不确定”。\n\n{scope}：\n{ListTargets(targets)}{limited}\n\n清理前会重新核验，必要时强制结束以上组件。",
                    "已退出，清理组件", "不确定", trayMode,
                    () => token.IsCancellationRequested || slot.Reopened || expiry.Elapsed >= TimeSpan.FromMinutes(2) || gone(),
                    () => session.Trace("exit-confirm-shown"), allowKeep: true,
                    rememberChoice: keepScope == null ? null : value => saveKeep = value ? keepScope : null);
                if (answer == DialogResult.No) return ExitResponse.Keep;
                return answer == DialogResult.Yes && slot.ConfirmExit(token, ticket)
                    ? ExitResponse.Confirmed : ExitResponse.Unconfirmed;
            });
        }
    }

    internal static void ResetPreference(Form owner, string appId, bool keepOnly = false)
    {
        bool reset = new LaunchPreferenceStore(appId, keepOnly).Reset();
        if (keepOnly)
        {
            MessageBox.Show(owner, reset ? "已取消自动保留。下次遇到可处理的组件时将再次询问。启动偏好不变。" : "无法确认保留偏好已清除，请检查本机账户权限。",
                "恢复退出询问", MessageBoxButtons.OK, reset ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            return;
        }
        MessageBox.Show(owner, reset ? "下次普通启动将再次询问。当前观察和退出确认不变。" : "无法确认启动偏好已清除，请检查本机账户权限。",
            "恢复启动询问", MessageBoxButtons.OK, reset ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private static DialogResult Ask(Form owner, string title, string text, string accept, string decline,
        bool trayMode, Func<bool> cancelled, Action? shown = null, Action<bool>? rememberChoice = null, bool allowKeep = false)
    {
        if (cancelled()) return DialogResult.Cancel;
        using var prompt = new Form
        {
            Text = title, TopMost = trayMode || shown != null, ShowInTaskbar = trayMode,
            StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(18), Font = owner.Font
        };
        var no = new Button { Text = decline, DialogResult = DialogResult.Cancel, AutoSize = true };
        var yes = new Button { Text = accept, DialogResult = DialogResult.Yes, AutoSize = true };
        var layout = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        layout.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(480, 0), Text = text });
        CheckBox? remember = null;
        if (rememberChoice != null)
        {
            remember = new CheckBox { AutoSize = true, MaximumSize = new Size(480, 0),
                Text = allowKeep ? "以后普通启动后，退出时遇到相同组件直接保留，不再询问" : "下次普通启动不再询问（含受管快捷方式和同一启动命令）" };
            if (allowKeep) remember.CheckedChanged += (_, _) => yes.Enabled = !remember.Checked;
            layout.Controls.Add(remember);
            layout.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(480, 0),
                Text = allowKeep ? "勾选后请点“已退出，保留组件”。仅限本次管理和当前版本，可在管家或托盘恢复退出询问。" :
                    "仅限本次管理和当前版本。退出清理仍需确认，可在管家或托盘恢复启动询问。" });
        }
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right };
        actions.Controls.Add(no);
        if (allowKeep) actions.Controls.Add(new Button { Text = "已退出，保留组件", DialogResult = DialogResult.No, AutoSize = true });
        actions.Controls.Add(yes);
        layout.Controls.Add(actions);
        prompt.Controls.Add(layout);
        prompt.AcceptButton = prompt.CancelButton = no;
        using var watch = new System.Windows.Forms.Timer { Interval = 100 };
        watch.Tick += (_, _) => { if (cancelled()) prompt.DialogResult = DialogResult.Cancel; };
        prompt.Shown += (_, _) => { no.Focus(); shown?.Invoke(); watch.Start(); };
        var answer = prompt.ShowDialog(owner);
        if (cancelled()) return DialogResult.Cancel;
        if (allowKeep && remember?.Checked == true && answer == DialogResult.Yes) return DialogResult.Cancel;
        if (remember != null && answer == (allowKeep ? DialogResult.No : DialogResult.Yes)) rememberChoice?.Invoke(remember.Checked);
        return answer;
    }
}
