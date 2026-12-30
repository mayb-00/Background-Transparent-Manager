using BTM.Core;
using System.Text.Json;

namespace BTM.App;

internal sealed class CatalogDesk : Form
{
    private readonly ListView list = new() { View = View.Details, FullRowSelect = true, HideSelection = false,
        MultiSelect = false, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None };
    private readonly Label notes = new() { Dock = DockStyle.Bottom, Height = 95, Padding = new Padding(6), AutoEllipsis = true };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 56, Padding = new Padding(6) };
    private readonly FlowLayoutPanel commands = new() { Dock = DockStyle.Bottom, Height = 58, AutoSize = true };
    private readonly Button close = new() { Text = "请求关窗", AutoSize = true }, menu = new() { Text = "原生菜单退出", AutoSize = true },
        finish = new() { Text = "结束残留…", AutoSize = true }, check = new() { Text = "间隔复查", AutoSize = true };
    private readonly Button follow = new() { Text = "引导退出", AutoSize = true };
    private readonly Button launch = new() { Text = "跟踪启动", AutoSize = true };
    private CatalogRuntime.Launcher? launcher;
    private CatalogRuntime.HomeWitness? witness;
    private readonly Button observe = new() { Text = "用后跟随", AutoSize = true };
    private string? lastReceipt;
    private readonly ObservationHistory history = new();
    private readonly Button historyButton = new() { AutoSize = true, Visible = false, UseMnemonic = false };
    private readonly Button receiptButton = new() { Text = "上次单项回执…", AutoSize = true, Visible = false };
    private readonly Button shellEntry = new() { Text = "系统附加入口…", Visible = false, AutoSize = true };
    private readonly Button reminder = new() { Text = "营销提醒（只读）…", Visible = false, AutoSize = true };
    private readonly Button preferences = new() { Text = "原生设置…", AutoSize = true };
    private readonly Button checklist = new() { Text = "任务清单", AutoSize = true };
    private readonly Button settlement = new() { Text = "退出策略（实验）…", AutoSize = true, Visible = false };
    private readonly Button rehearsal = new() { Text = "退出预演…", AutoSize = true, Visible = false };
    private readonly Button protect = new() { Text = "始终保留…", AutoSize = true };
    private readonly Button activity = new() { Text = "核对先存任务", AutoSize = true };
    private readonly Button continuous = new() { Text = "连续复查", AutoSize = true };
    private bool policyRunning, closeAfterObservation;
    private readonly Button quiet = new() { Text = "静候变化", AutoSize = true };
    private CancellationTokenSource? observing;
    private bool busy;
    private DeskRow? Selected => list.SelectedItems.Count == 1 ? list.SelectedItems[0].Tag as DeskRow : null;
    private readonly Button verify = new() { Text = "核验选中", AutoSize = true };
    private readonly bool quick;
    internal CatalogDesk(bool quick = false)
    {
        this.quick = quick;
        Text = "见微 · 离线适配与现存后台";
        Font = new Font("Microsoft YaHei UI", 10); BackColor = Color.FromArgb(249, 248, 242);
        StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(865, 510); Padding = new Padding(18);
        list.Columns.Add("应用", 200); list.Columns.Add("文件版本", 158); list.Columns.Add("实例", 58); list.Columns.Add("本次观察", 370);
        list.BackColor = BackColor;
        var reload = new Button { Text = "刷新全部", AutoSize = true };
        if (quick)
        {
            reload.Text = "快速预览";
            commands.Controls.AddRange([verify, quiet, continuous, activity]);
            activity.Click += async (_, _) =>
            {
                if (busy || Selected is not { Current: true } row || row.Pins.Length == 0) return;
                busy = true; commands.Enabled = list.Enabled = false;
                try
                {
                    var intake = await CatalogIntake.Inspect(row);
                    status.Text = intake.Review.Description + " " + intake.Evidence.Summary;
                }
                finally { busy = false; commands.Enabled = list.Enabled = true; ShowDetails(); }
            };
            continuous.Click += async (_, _) => await Continuous();
            quiet.Click += async (_, _) => await WaitForChange();
            verify.Click += async (_, _) => await Run(null, single: true);
        }
        var login = new Button { Text = "开机启动…", AutoSize = true };
        commands.Controls.AddRange([historyButton, login, shellEntry, receiptButton]);
        historyButton.Click += (_, _) =>
        {
            if (!busy && history.Details is { } details)
                MessageBox.Show(this, details, "上次观察 · 非当前状态", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        login.Click += async (_, _) =>
        {
            if (busy || Selected is not { } row) return;
            busy = true; commands.Enabled = list.Enabled = false;
            try
            {
                string message;
                try { message = await Task.Run(() => CatalogLogin.Describe(row.Profile)); }
                catch (Exception e) when (e is not OutOfMemoryException) { message = "读取未完成，登录登记和应用设置均未确认。"; }
                if (!IsDisposed && !Disposing)
                    MessageBox.Show(this, message, row.Profile.Name + " · 开机启动", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            finally { busy = false; commands.Enabled = list.Enabled = true; ShowDetails(); }
        };
        list.SelectedIndexChanged += (_, _) => login.Enabled = Selected != null;
        login.Enabled = false;
        receiptButton.Click += (_, _) =>
        {
            if (!busy && lastReceipt != null)
                MessageBox.Show(this, lastReceipt, "本窗口上次单项收尾 · 非当前状态", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        shellEntry.Click += (_, _) =>
        {
            if (!busy && Selected is { } row) ShellEntryReader.Show(this, row.Profile.Id);
        };
        commands.Controls.AddRange([rehearsal, settlement]);
        settlement.Click += (_, _) =>
        {
            if (busy || policyRunning || Selected is not { Profile.Id: "douyin" }) return;
            using var panelLease = new Mutex(false, @"Global\BTM.ExitPolicyPanel", out bool first);
            if (!first) { status.Text = "已有退出策略面板。"; return; }
            try
            {
                using var panel = new ExitPolicyDialog();
                panel.ShowDialog(this);
                status.Text = "策略面板已关闭，请刷新实例。";
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            { status.Text = "需普通权限、受审档案和可读取的策略。"; }
        };
        rehearsal.Click += (_, _) =>
        {
            if (!busy && !policyRunning && Selected is { Profile.Id: "douyin" } row)
            {
                CatalogRuntime.Rehearse(this, row.Profile);
                status.Text = "预演已关闭。列表是此前快照，请重新核验。";
            }
        };
        var preferences = new Button { AutoSize = true, Text = "关闭行为管理…" };
        preferences.Click += (_, _) => { if (!busy && !policyRunning) PreferenceManager.Open(this); };
        commands.Controls.Add(preferences);
        NativePreference.AddTo(commands);
        reminder.Click += (_, _) =>
        {
            if (busy || policyRunning || Selected is not { } row || !NativePreference.HasReminder(row.Profile)) return;
            MessageBox.Show(this, NativePreference.ReminderText(row.Profile), row.Profile.Name + " · 营销提醒",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        commands.Controls.AddRange([preferences, reminder, reload, check, checklist, protect, close, menu, follow, finish, launch]);
        preferences.Click += (_, _) => ShowPreference();
        list.ItemActivate += (_, _) => ShowPreference();
        checklist.Click += async (_, _) =>
        {
            if (busy || Selected is not { } row) return;
            busy = true; commands.Enabled = list.Enabled = false;
            try
            {
                var note = await Task.Run(() => CatalogNotes.Describe(row.Profile));
                if (IsDisposed || Disposing) return;
                MessageBox.Show(this, TaskChecklist.Describe(row.Profile.TaskChecks) +
                    "\n\n这是知识库提示，不是当前任务检测结果。清单之外的任务也需要保留。\n\n" + row.Profile.Guide + note,
                    row.Profile.Name + " · 适配版本 " + row.Profile.ReviewedVersion, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            finally
            {
                busy = false;
                if (!IsDisposed && !Disposing) { commands.Enabled = list.Enabled = true; ShowDetails(); }
            }
        };
        protect.Click += (_, _) =>
        {
            if (busy || Selected is not { Current: true } row) return;
            var before = CatalogKeep.Read(row.Profile);
            if (!before.Readable) { ShowDetails(); return; }
            var question = before.Blocked ? "解除离线适配保护？不会执行任何操作，后续处置仍须单独确认。" :
                "始终保留此应用？本用户的见微离线适配窗口将不再请求关窗、菜单退出或结束残留。重开见微仍生效。不改变应用自身行为。";
            if (MessageBox.Show(this, row.Profile.Name + " · " + row.Profile.Version + "\n" + question,
                    "应用保护", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try
            {
                CatalogKeep.Toggle(row, before);
                status.Text = before.Blocked ? "已解除，未执行处置。" : "已保存保护。可在此解除。";
            }
            catch (Exception e) when (e is not OutOfMemoryException) { status.Text = "保护状态未确认，请重新核验。"; }
            ShowDetails();
        };
        observe.Dock = DockStyle.Bottom;
        Controls.AddRange([list, notes, commands, observe, status]);
        observe.Click += async (_, _) =>
        {
            if (observing != null)
            {
                observing.Cancel();
                status.Text = "已请求停止观察，等待当前核验结束。不影响原应用中的操作。";
                return;
            }
            await ObserveReadOnly(ObservationMode.Following);
        };
        list.SelectedIndexChanged += (_, _) => ShowDetails();
        reload.Click += async (_, _) => await Run(null);
        check.Click += async (_, _) => await ObserveReadOnly(ObservationMode.Interval);
        close.Click += async (_, _) => await Run(DeskAction.CloseWindow);
        menu.Click += async (_, _) => await Run(DeskAction.RequestExit);
        follow.Click += async (_, _) => await ObserveReadOnly(ObservationMode.Guided);
        finish.Click += async (_, _) => await Run(Selected is { } row && launcher?.Ready(row) == true
            ? DeskAction.FinishLauncher : ParentCandidate(Selected) != null ? DeskAction.FinishParent : Selected?.TreeRoot != null ? DeskAction.FinishTreeRoot : DeskAction.FinishResidual);
        launch.Click += async (_, _) => await Run(null, start: true);
        FormClosed += (_, _) => { launcher?.Dispose(); witness?.Dispose(); };
        Shown += async (_, _) => await Run(null);
        FormClosing += (_, e) =>
        {
            if (observing != null)
            {
                closeAfterObservation = true;
                observing.Cancel();
            }
            if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
        };
    }
    private static async Task<TaskEvidence> ReadActivity(DeskRow row)
    {
        try { return await Task.Run(() => AudioActivity.Check(row)).WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (TimeoutException) { return new(AudioFact.Unknown); }
    }
    private void RememberObservation(string target, ObservationMode mode, string summary)
    {
        history.Record(target, mode, DateTimeOffset.Now, summary);
        historyButton.Text = $"上次观察 · {history.Target}…";
        historyButton.Visible = true;
    }

    private async Task Continuous()
    {
        if (busy || Selected is not { Current: true } row || row.Pins.Length != 0) return;
        using var source = new CancellationTokenSource();
        observing = source;
        busy = policyRunning = true;
        commands.Enabled = false;
        observe.Enabled = true;
        string target = row.Profile.Name;
        observe.Text = $"撤销连续复查 · {target}";
        status.Text = $"复查：{target} · 最多 30 分钟或 32 轮。可浏览其他档案，不会切换复查对象。";
        ShowDetails();
        string message;
        try
        {
            IProgress<CatalogPolicy.Update> progress = new Progress<CatalogPolicy.Update>(u =>
            {
                if (observing == source && !source.IsCancellationRequested && !IsDisposed && !Disposing)
                    status.Text = $"复查：{target} · {u.Describe()} · 最长 30 分钟";
            });
            var result = await Task.Run(() => CatalogPolicy.Run(row, 1800, source.Token, progress.Report));
            // A late stop click cannot change a terminal observation already recorded by the worker.
            message = result.FinalSummary();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { message = "连续复查已停止，未取得最终轮数，请重新核验。"; }
        finally
        {
            policyRunning = busy = false;
            observing = null;
            if (!IsDisposed && !Disposing) observe.Text = "用后跟随";
        }
        if (IsDisposed || Disposing) return;
        if (closeAfterObservation) { Close(); return; }
        RememberObservation(target, ObservationMode.Continuous, message);
        bool same = Selected?.Profile.Id == row.Profile.Id;
        await Run(null, single: same);
        if (!IsDisposed && !Disposing && list.Items.Count != 0)
            status.Text = $"复查：{target} · {message}" + (same ? "" : " 当前列表为预览，需重新核验。");
    }
    private async Task ObserveReadOnly(ObservationMode mode)
    {
        if (busy || Selected is not { Current: true } row ||
            (mode != ObservationMode.Interval && row.Pins.Length == 0) ||
            (mode == ObservationMode.Guided && !follow.Enabled)) return;
        var (stop, prompt, cancelled) = mode switch
        {
            ObservationMode.Guided => ("停止引导", "请在 35 秒内自行从原应用退出。见微只观察，随后可能进行两次复查。",
                "已停止引导，不会撤销你在原应用中的操作。"),
            ObservationMode.Following => ("停止跟随", "只读跟随，最长 90 秒。见微不会代为退出。", "已停止跟随，未操作应用。"),
            ObservationMode.Interval => ("停止复查", "正在进行第一次采样…", "已停止间隔复查，本次不作退出判断。"),
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        using var source = new CancellationTokenSource();
        observing = source;
        busy = true;
        commands.Enabled = list.Enabled = false;
        observe.Enabled = true;
        observe.Text = stop;
        status.Text = prompt;
        void Report(string text)
        {
            if (observing == source && !source.IsCancellationRequested && !IsDisposed && !Disposing) status.Text = text;
        }
        string message;
        try
        {
            if (mode != ObservationMode.Following)
            {
                var progress = new Progress<string>(Report);
                message = await Task.Run(() => mode == ObservationMode.Interval
                    ? CatalogRuntime.Recheck(row, launcher, token: source.Token, progress: progress)
                    : CatalogRuntime.FollowManualExit(row, launcher, source.Token, progress));
            }
            else
            {
                var progress = new Progress<UseStep>(s => Report(Describe(s)));
                message = Describe(await Task.Run(() => CatalogRuntime.Watch(row, progress, source.Token, launcher)));
            }
            source.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            message = cancelled;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { message = "未能确认，观察已停止。"; }
        finally
        {
            observing = null;
            busy = false;
            if (!IsDisposed && !Disposing) observe.Text = "用后跟随";
        }
        if (IsDisposed || Disposing) return;
        if (closeAfterObservation) { Close(); return; }
        RememberObservation(row.Profile.Name, mode, message);
        await Run(null, single: quick);
        if (!IsDisposed && !Disposing && Selected?.Profile.Id == row.Profile.Id) status.Text = message;
    }
    private async Task WaitForChange()
    {
        if (busy || Selected is not { Current: true } row || row.Pins.Length == 0) return;
        using var source = new CancellationTokenSource();
        observing = source;
        busy = true; commands.Enabled = list.Enabled = false;
        observe.Enabled = true; observe.Text = "停止静候";
        status.Text = "正在复核本次实例…";
        string message;
        try
        {
            IProgress<string> progress = new Progress<string>(s => { if (observing == source && !source.IsCancellationRequested && !IsDisposed && !Disposing) status.Text = s; });
            var result = await Task.Run(() => QuietObservation.Wait(row.Profile, 90, source.Token, row,
                (count, _) => progress.Report(row.Window != null ? $"只读等待原窗口变化、{count} 个原实例退出或登录项通知，最长 90 秒。" :
                    $"只读等待 {count} 个原实例退出或登录项通知，最长 90 秒。"), follow: true, window: row.Window != null));
            source.Token.ThrowIfCancellationRequested();
            string reason = result.Wake switch { "window-change" => "原窗口变化", "member-exit" => "原实例退出", "run-key" => "系统登录项通知", _ => "静候到期" };
            message = reason + " · " + ObservationHistory.Result(result.State, result.Count);
        }
        catch (OperationCanceledException) { message = "已停止静候，未操作应用。"; }
        catch (Exception e) when (e is not OutOfMemoryException) { message = "无法确认，保留。"; }
        finally { observing = null; busy = false; if (!IsDisposed && !Disposing) observe.Text = "用后跟随"; }
        if (IsDisposed || Disposing) return;
        if (closeAfterObservation) { Close(); return; }
        RememberObservation(row.Profile.Name, ObservationMode.Quiet, message);
        await Run(null, single: true);
        if (!IsDisposed && !Disposing && Selected?.Current == true) status.Text = message;
    }
    private static DeskPin? ParentCandidate(DeskRow? row) => row?.Current == true ? row.Profile.Pair?.Select(row.Profile, row.Pins) : null;
    private static string Describe(UseStep step) => step switch
    {
        UseStep.Watching => "只读跟随中。请在原应用中自行操作，见微不会代为退出。",
        UseStep.CheckTray => "仍有后台，请核对托盘、挂件和活动任务。",
        UseStep.ReviewResidual => "还有专属组件候选。请先核对任务，另行确认，不自动处理。",
        UseStep.Settling => "首次未见组件，等待独立复查。",
        UseStep.Empty => "间隔两次均未见已知组件。",
        UseStep.Expired => "跟随已到期，未确认退出。",
        _ => "采样不全、实例或状态变化，停止跟随。"
    };
    internal static LoginEvidence LoginHint(DeskRow row)
    {
        return row.Current && row.Root != null ? ReadLogin(row.Profile, row.Root) : new(LoginSignal.Unknown, 0);
    }
    internal static LoginEvidence ReadLogin(OfflineProfile profile, string root)
    {
        try
        {
            const string prefix = @"Software\Microsoft\Windows\CurrentVersion\";
            using var run = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(prefix + "Run");
            using var approved = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(prefix + @"Explorer\StartupApproved\Run");
            var overlays = (approved?.GetValueNames() ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var values = (run?.GetValueNames() ?? []).Select(name =>
                (run!.GetValue(name, null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "", overlays.Contains(name)));
            return LoginEvidence.Inspect(profile.Images.Select(i => Path.Combine(root, i.File)), values);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return new(LoginSignal.Unknown, 0); }
    }
    private void ShowPreference()
    {
        if (busy || Selected is not { } row) return;
        using var settings = new NativeSettingsDialog(row.Profile);
        settings.ShowDialog(this);
    }

    private void ShowDetails()
    {
        var row = Selected;
        if (policyRunning)
        {
            // Browsing must not trigger probes or retarget the in-flight policy.
            notes.Text = row == null ? "选择一项浏览档案，不会切换复查对象。" :
                $"浏览：{row.Profile.Name} · 仅显示档案说明，列表不是实时状态。\n{row.Profile.Guide}";
            return;
        }
        settlement.Visible = rehearsal.Visible = row is { Profile.Id: "douyin" };
        reminder.Visible = row != null && NativePreference.HasReminder(row.Profile);
        shellEntry.Visible = row != null && ShellEntryReader.Product == row.Profile.Id;
        preferences.Enabled = checklist.Enabled = verify.Enabled = row != null;
        activity.Enabled = row?.Current == true && row.Pins.Length > 0;
        continuous.Enabled = row?.Current == true && row.Pins.Length == 0;
        quiet.Enabled = row?.Current == true && row.Pins.Length is > 0 and <= 60;
        check.Enabled = row?.Current == true;
        var mark = row == null ? null : CatalogKeep.Read(row.Profile);
        protect.Enabled = row?.Current == true && mark?.Readable == true;
        protect.Text = mark switch
        {
            { Readable: false } => "保护待核验",
            { ChangedVersion: true } => "档案已变 · 解除保护…",
            { Blocked: true } => "解除保护…",
            _ => "始终保留…"
        };
        close.Enabled = row?.Window != null;
        menu.Enabled = row?.Current == true && row.Pins.Length > 0 && row.Profile.MenuExit.Length > 0;
        follow.Enabled = row?.Current == true && row.Pins.Length > 0;
        bool tracked = row != null && launcher?.Ready(row) == true;
        observe.Enabled = observing != null || !busy && row?.Current == true && row.Pins.Length > 0;
        finish.Enabled = ParentCandidate(row) != null || row?.CanFinish == true || tracked || row?.TreeRoot != null;
        finish.Text = ParentCandidate(row) != null ? "分步收尾…" : tracked ? "结束启动器…" : row?.TreeRoot != null ? "收尾后台组…" : "结束残留…";
        if (mark?.Blocked == true) close.Enabled = menu.Enabled = finish.Enabled = follow.Enabled = false;
        launch.Visible = row?.Profile.TrackLauncher == true;
        launch.Enabled = row?.Current == true && row.Pins.Length == 0;
        notes.Text = row == null ? "只检查已适配路径；未知、共享或版本变化时保留。选择一行查看详情。" :
            (tracked ? "已核对本次启动器及已关闭的子窗口。仅在无任务时单独确认收尾。" : row.Profile.Guide) + "\n" + (row.Current ? LoginHint(row).Summary + "  ·  " : "") + (row.ExternalNames > 0 ? $"另卷同名项已排除 {row.ExternalNames}  ·  " : "") + string.Join("  ·  ", row.Pins.GroupBy(p => Path.GetFileName(p.File)).Select(g => $"{g.Key} × {g.Count()}"));
    }
    private async Task Run(DeskAction? action, bool start = false, bool single = false)
    {
        if (busy) return;
        var row = Selected;
        var receipt = action switch
        {
            DeskAction.FinishResidual => new ResidualProgress(),
            DeskAction.RequestExit => ResidualProgress.ForMenu(),
            DeskAction.CloseWindow => ResidualProgress.ForClose(),
            _ => null
        };
        bool selectedOnly = quick && (single || action != null || start);
        if ((selectedOnly || action != null || start) && row == null) return;
        busy = true; commands.Enabled = list.Enabled = observe.Enabled = false;
        try
        {
            string result = "仅按本次可核验范围显示。未见组件不保证以后不会重新出现。";
            if (start)
            {
                if (MessageBox.Show(this, $"启动 {row!.Profile.Name} 并在本窗口跟踪本次启动器？关闭见微即放弃跟踪，不自动结束程序。",
                    "跟踪启动", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                launcher?.Dispose(); launcher = null;
                launcher = await Task.Run(() => new CatalogRuntime.Launcher(row));
                status.Text = "正在等待应用启动…";
                await Task.Delay(10000);
                result = "仅本次启动受跟踪。使用后请刷新，再请求关窗。";
            }
            if (action != null)
            {
                var target = row! with { Protection = CatalogKeep.Read(row!.Profile) };
                CatalogKeep.RequireUnchanged(target);
                var approval = new DeskApproval(target.Profile, target.Root!, action.Value, target.Pins);
                var detail = action switch
                {
                    DeskAction.FinishParent => $"确认已经从原生菜单退出且没有活动任务。仅强制结束 {target.Profile.Pair!.Parent}（实例 {ParentCandidate(target)!.Id}），可能中断任务，不能撤销。报告进程仅观察，其余组件需另行确认。",
                    DeskAction.FinishTreeRoot => $"已识别 {target.Pins.Length} 个后台实例。请先从托盘正常退出，确认无待保存、上传或同步任务。仅强制结束根组件 {Path.GetFileName(target.TreeRoot!.File)}（实例 {target.TreeRoot.Id}），可能中断云服务并丢失数据。其余组件只观察。",
                    DeskAction.FinishLauncher => $"将强制结束本次启动器（实例 {target.Pins.Single().Id}）。无法撤销，可能中断任务。",
                    DeskAction.FinishResidual => $"将强制结束 {target.Profile.Residual}（实例 {target.Pins.Single().Id}）。无法撤销，可能中断同步或丢失数据。",
                    DeskAction.RequestExit => $"确认后 18 秒内请手动展开此应用的托盘菜单或主菜单。见微将尝试调用「{target.Profile.MenuExit}」，不代答退出提示。",
                    _ => "仅请求关闭主窗口，可能转入托盘。请自行处理原生提示。"
                };
                if (receipt != null) receipt.Phase = "等待本次确认";
                if (MessageBox.Show(this, $"{target.Profile.Name} · {target.Profile.Version}\n{detail}\n\n{TaskChecklist.Describe(target.Profile.TaskChecks)}\n\n程序不能自动确认所有任务。确认没有编辑、会议、传输或同步，仅授权本次操作？",
                    "核对现有实例", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                {
                    if (receipt != null) { receipt.Phase = "已取消"; status.Text = receipt.Summary; }
                    return;
                }
                if (receipt != null) receipt.Phase = "操作前活动核对";
                var evidence = await ReadActivity(target);
                if (evidence.Protect)
                {
                    if (receipt != null) receipt.Phase = "活动保护：" + evidence.Summary;
                    status.Text = receipt?.Summary ?? evidence.Summary;
                    return;
                }
                status.Text = action == DeskAction.RequestExit ? "请展开目标应用原生菜单，不要重复点击。" : "正在复核实例…";
                if (receipt != null) receipt.Phase = "授权与互斥核对";
                try
                {
                    var execution = Task.Run(() => CatalogRuntime.Execute(target, action.Value, approval, launcher, receipt));
                    if (receipt?.MenuAttempt is { } attempt)
                    {
                        await Task.WhenAny(execution, attempt);
                        if (!execution.IsCompleted && !IsDisposed && !Disposing)
                            status.Text = $"{target.Profile.Name} · 已尝试调用退出菜单，等待结果和复查。请查看原应用提示，不要重复操作。";
                    }
                    result = await execution;
                    if (receipt != null)
                    {
                        receipt.Followup = result;
                        result = receipt.Summary + " " + result;
                    }
                }
                catch (Exception e) when (receipt != null && e is not OutOfMemoryException)
                {
                    receipt.Followup = "操作或复查中断，未取得完整结果。请先复查，不要重复派发。";
                    result = receipt.Summary + " 范围复查未完成。";
                }
            }
            if (quick && !selectedOnly) result = "仅供定位，不代表已退出或身份通过。请选择一项再点击「核验选中」。";
            status.Text = quick && !selectedOnly ? "正在读取路径提示…" : "正在核验知识包、安装身份和现存实例…";
            var entries = await Task.Run(() =>
            {
                if (!quick) return CatalogRuntime.Scan();
                var preview = CatalogRuntime.Preview();
                if (selectedOnly)
                {
                    int index = Array.FindIndex(preview, item => item.Profile.Id == row!.Profile.Id);
                    preview[index] = CatalogRuntime.Inspect(preview[index].Profile);
                }
                return preview;
            });
            list.Items.Clear();
            foreach (var entry in entries)
            {
                var e = entry;
                if (witness?.Id == entry.Profile.Id)
                {
                    if (witness.Select(entry) != null)
                        e = entry with { Witness = witness, State = witness.Document ? "已核对文档退出，检查后台组" : "已核对首页退出，检查后台组" };
                    else { witness.Dispose(); witness = null; }
                }
                if (entry.Verified && witness == null && entry.Profile.Tree != null)
                {
                    witness = await Task.Run(() => CatalogRuntime.HomeWitness.Capture(entry));
                    if (witness != null) e = entry with { State = witness.Document ? "已识别文档，请保存退出后刷新" : "已识别首页，请正常退出后刷新" };
                }
                launcher?.Observe(e);
                var item = new ListViewItem(new[] { e.Profile.Name, e.Profile.Version, e.Verified ? e.Pins.Length.ToString() : "—", e.State }) { Tag = e };
                list.Items.Add(item);
                if (e.Profile.Id == row?.Profile.Id)
                {
                    item.Selected = true;
                    item.Focused = true;
                    item.EnsureVisible();
                }
            }
            status.Text = result;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            launcher?.Dispose(); launcher = null;
            witness?.Dispose(); witness = null;
            list.Items.Clear();
            status.Text = receipt == null ? "未确认：请核对离线包或实际窗口与进程，刷新后再判断。不要重复派发。"
                : receipt.Summary + " 列表未刷新，请查看上次单项回执。";
        }
        finally
        {
            if (receipt != null && row != null)
            {
                string subject = receipt.IsMenu ? $"原生菜单「{row.Profile.MenuExit}」" :
                    receipt.IsClose ? "请求关窗" : row.Profile.Residual;
                lastReceipt = $"{row.Profile.Name} · {subject}\n\n{receipt.Detail}";
                receiptButton.Visible = true;
            }
            busy = false; commands.Enabled = list.Enabled = true; ShowDetails();
            // Disabling all controls during a refresh can leave the active form with no keyboard target.
            if (ActiveForm == this && !ContainsFocus && list.CanFocus && list.Items.Count > 0) list.Focus();
        }
    }
    internal static int Report(bool preview = false)
    {
        using var output = new StreamWriter(Console.OpenStandardOutput());
        try
        {
            var rows = preview ? CatalogRuntime.Preview() : CatalogRuntime.Scan();
            output.WriteLine(JsonSerializer.Serialize(rows.Select(r => new { r.Profile.Id, r.Verified, r.Current,
                r.State, r.Profile.TaskChecks, LoginHint = LoginHint(r).Signal.ToString(), r.ExternalNames, Count = r.Verified ? r.Pins.Length : (int?)null, r.CanFinish, TreeCandidate = r.TreeRoot != null, ActionAuthorized = false })));
            return preview || rows.All(r => r.Current) ? 0 : 1;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { output.WriteLine("{\"state\":\"unavailable\"}"); return 2; }
    }
}
