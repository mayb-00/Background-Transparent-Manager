using BTM.Core;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace BTM.App;

internal sealed record LaunchPreparation(Instance[] ReleaseBeforeStart, PreservedInstance[] Keep);

// One uninterrupted observer. Existing interactive sessions are never adopted.
internal sealed class ManagedSession(LabProfile profile)
{
    private readonly int desktop = DesktopSession();
    private readonly MachineJournal journal = new();
    private DateTimeOffset? transaction;
    internal DateTimeOffset? ManagedSince => transaction;
    private DateTime started, ended;
    private string root = "";
    private readonly Guid session = Guid.NewGuid();
    private bool traceEnabled;
    internal Func<bool>? SharedConflict { get; init; }
    internal ExitIntent? Intent { get; set; }
    internal Instance[]? Selected { get; set; }
    internal bool SelectionVerified { get; private set; }
    internal LockProbe? Probe { get; set; }
    internal LockResume? Resume { get; set; }

    // Fixed diagnostic events only. Never write command lines, user identifiers or window titles.
    internal void Trace(string step)
    {
        if (!traceEnabled || profile.Host == null) return;
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BTM", "Sessions");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, $"{session:N}.log"), $"{DateTimeOffset.Now:o} {step}\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static Residual? PriorWindow(LabProfile profile) => profile.Session.Residuals.SingleOrDefault(r => r.PriorWindowArgument != null);
    private static string? WindowPath(LabProfile profile, string directory) => PriorWindow(profile) is { } window
        ? Path.Combine(directory, window.File.Replace("{version}", profile.Version)) : null;

    internal static bool Candidate(LabProfile profile, AppSnapshot scan) =>
        scan.Install.Root is string directory && profile.Host != null &&
        profile.Session.Residuals.Any(r => r.File == profile.Rule.Task.Target) &&
        SessionPolicy.PriorSet(scan.Processes, scan.Processes, Path.Combine(directory, profile.Rule.Task.Target), WindowPath(profile, directory));

    private bool MatchesHelper(AppSnapshot scan, Instance approved, Process p, DateTimeOffset managedSince)
    {
        if (!Candidate(profile, scan) || p.HasExited || p.Id != approved.Pid || p.MainWindowHandle != IntPtr.Zero ||
            !string.Equals(p.MainModule?.FileName, approved.Path, StringComparison.OrdinalIgnoreCase)) return false;
        return SessionPolicy.ExistingHelper(scan.Processes, approved, Path.Combine(scan.Install.Root!, profile.Rule.Task.Target),
            profile.Rule.Task.Arguments, CommandLine(p.Id), SameUser(p), p.SessionId, desktop,
            p.StartTime.ToUniversalTime().Ticks, managedSince.UtcTicks);
    }

    internal bool MatchesPrior(AppSnapshot scan, Instance[] approved, DateTimeOffset since)
    {
        if (!Candidate(profile, scan) || scan.Install.Root is not string directory || !profile.Eligible(scan) ||
            scan.Warnings.Length != 0 || scan.Uncertain != 0) return false;
        var task = Path.Combine(directory, profile.Rule.Task.Target);
        var window = WindowPath(profile, directory);
        if (!SessionPolicy.PriorSet(scan.Processes, approved, task, window)) return false;
        foreach (var target in approved)
        {
            using var p = Process.GetProcessById(target.Pid);
            _ = p.SafeHandle;
            bool visible = string.Equals(target.Path, window, StringComparison.OrdinalIgnoreCase);
            var argument = visible ? PriorWindow(profile)!.PriorWindowArgument! : profile.Rule.Task.Arguments;
            if (p.HasExited || (p.MainWindowHandle != IntPtr.Zero) != visible ||
                !string.Equals(p.MainModule?.FileName, target.Path, StringComparison.OrdinalIgnoreCase) ||
                !SessionPolicy.PriorIdentity(argument, target.Path, CommandLine(p.Id), SameUser(p), p.SessionId,
                    desktop, p.StartTime.ToUniversalTime().Ticks, since.UtcTicks)) return false;
        }
        return true;
    }

    private async Task ReleaseExisting(Instance[] approved, CancellationToken token)
    {
        var currentSet = Check();
        if (!MatchesPrior(currentSet, approved, transaction!.Value))
            throw new InvalidOperationException("接管前组件的身份、来源或时间不符，未处理。");
        var widget = approved.SingleOrDefault(x => string.Equals(x.Path, WindowPath(profile, root), StringComparison.OrdinalIgnoreCase));
        if (widget != null)
        {
            using var prior = Process.GetProcessById(widget.Pid);
            _ = prior.SafeHandle;
            if (!MatchesPrior(Check(), approved, transaction.Value) || prior.HasExited)
                throw new InvalidOperationException("挂件或会话状态已变化，取消启动。");
            token.ThrowIfCancellationRequested();
            var first = WindowGate.Check(prior);
            token.ThrowIfCancellationRequested();
            if (first == IntPtr.Zero || !prior.CloseMainWindow()) throw new InvalidOperationException("无法正常关闭原挂件，取消启动。");
            if (!await ExitTiming.ObserveUntil(prior.WaitForExitAsync, Stopwatch.StartNew(), ExitTiming.NormalClose, token))
            {
                // A widget can own a second visible surface. Never retry the same window.
                prior.Refresh();
                if (!prior.HasExited && prior.MainWindowHandle != IntPtr.Zero && prior.MainWindowHandle != first &&
                    MatchesPrior(Check(), approved, transaction.Value) && !prior.HasExited)
                {
                    token.ThrowIfCancellationRequested();
                    var next = WindowGate.Check(prior);
                    token.ThrowIfCancellationRequested();
                    if (next != IntPtr.Zero && next != first) prior.CloseMainWindow();
                }
                if (!await ExitTiming.ObserveUntil(prior.WaitForExitAsync, Stopwatch.StartNew(), ExitTiming.NormalClose, token))
                    throw new InvalidOperationException("原挂件未响应关闭请求，未强制结束。请检查后重试。");
            }
            Trace("prior-window-closed");
            await Task.Delay(1000, token);
        }
        var helper = approved.SingleOrDefault(x => x != widget);
        if (helper == null) return;
        using var p = Process.GetProcessById(helper.Pid);
        _ = p.SafeHandle;
        var current = Check();
        if (!MatchesHelper(current, helper, p, transaction!.Value))
            throw new InvalidOperationException("既有组件不符合计划任务的身份或时间条件，未处理。");
        token.ThrowIfCancellationRequested();
        p.Kill(entireProcessTree: false);
        if (!await ExitTiming.ObserveUntil(p.WaitForExitAsync, Stopwatch.StartNew(), TimeSpan.FromSeconds(3), token))
            throw new InvalidOperationException("原有守护组件尚未退出。");
        Trace("prior-helper-ended");
        await Task.Delay(1500, token);
    }

    // Best-effort observation after a veto. It cannot change the failed outcome.
    internal void DiagnoseStop()
    {
        if (!traceEnabled || ended == default) return;
        try
        {
            var snapshot = new WindowsInventory(profile.Rule).Scan();
            if (snapshot.UpdateEvidence) Trace("stop-evidence update");
            else if (snapshot.Processes.Any(p => p.Role is Role.Main or Role.Tray)) Trace("stop-evidence active-again");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    private AppSnapshot Check()
    {
        // Run expensive host checks first so the final process snapshot is fresh.
        profile.Host?.RequireManaged();
        var s = new WindowsInventory(profile.Rule).Scan();
        if (!profile.Eligible(s) || s.Install.Root == null || (root.Length > 0 && root != s.Install.Root))
            throw new InvalidOperationException("测试账号、应用路径或版本已变化。");
        root = s.Install.Root;
        var b = journal.Load();
        if (b == null || b.Phase != Phase.Managed || (transaction != null && transaction != b.Started) ||
            !b.Plan.Installation.StartsWith($"{profile.Sid}|{root}|{profile.Version}|", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("管理记录已变化。");
        transaction = b.Started;
        if (s.Warnings.Length > 0) throw new InvalidOperationException(string.Join("\n", s.Warnings));
        if (ended != default && s.Processes.Any(p => p.Role is Role.Main or Role.Tray))
        {
            Trace("cleanup-stopped-reopen");
            throw new InvalidOperationException("检测到主程序或托盘重新出现，已停止旧会话清理。当前应用可继续使用。");
        }
        if (SessionPolicy.Block(s, true) is string reason) throw new InvalidOperationException(reason);
        return s;
    }

    private async Task<Process> ObserveTray(Process main, CancellationToken token)
    {
        var timeout = Stopwatch.StartNew();
        while (timeout.Elapsed < TimeSpan.FromSeconds(75) && !main.HasExited)
        {
            await Task.Delay(1800, token);
            var scan = new WindowsInventory(profile.Rule).Scan();
            if (!profile.Eligible(scan) || scan.Warnings.Length > 0 || scan.Uncertain != 0)
                throw new InvalidOperationException("启动后版本、更新或进程状态不明确，请重新检查。");
            var trays = scan.Processes.Where(p => p.Role == Role.Tray).ToArray();
            if (trays.Length != 1 || !scan.Processes.Any(p => p.Role == Role.Main && p.Pid == main.Id)) continue;
            var tray = Process.GetProcessById(trays[0].Pid);
            try
            {
                _ = tray.SafeHandle;
                if (tray.SessionId == desktop && tray.StartTime.ToUniversalTime() >= started &&
                    string.Equals(tray.MainModule?.FileName, trays[0].Path, StringComparison.OrdinalIgnoreCase) && SameUser(tray))
                    return tray;
            }
            catch { tray.Dispose(); throw; }
            tray.Dispose();
        }
        throw new InvalidOperationException("未确认本次启动的主程序和托盘，未接管退出。 ");
    }

    private static int DesktopSession()
    {
        using var process = Process.GetCurrentProcess();
        return process.SessionId;
    }

    internal static void RequireDesktop(LabProfile profile)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!profile.CanManage || identity.User?.Value != profile.Sid || DesktopSession() == 0 ||
            new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            throw new InvalidOperationException("请在已授权的桌面会话中，以普通用户权限打开管家。");
    }

    internal void VerifyLaunchSetup()
    {
        RequireDesktop(profile);
        _ = Check();
    }

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    // Never adopt an existing process. Only decide whether an already rejected
    // request needs a notice. No window titles, commands or input are inspected.
    internal bool VisibleDuplicate(AppSnapshot scan)
    {
        if (profile.Host == null || !SessionPolicy.DuplicateCandidate(scan, profile.Version)) return false;
        try
        {
            using var tray = Open(scan.Processes.Single(p => p.Role == Role.Tray));
            foreach (var item in scan.Processes.Where(p => p.Role == Role.Main))
            {
                using var process = Open(item);
                var window = WindowGate.Check(process);
                if (window != IntPtr.Zero && !IsIconic(window) && !process.HasExited && !tray.HasExited) return true;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
        return false;

        Process Open(Instance item)
        {
            var p = Process.GetProcessById(item.Pid);
            try
            {
                _ = p.SafeHandle;
                if (p.SessionId == desktop && SameUser(p) && p.StartTime.ToUniversalTime() <= scan.Time.UtcDateTime &&
                    string.Equals(p.MainModule?.FileName, item.Path, StringComparison.OrdinalIgnoreCase) && !p.HasExited)
                    return p;
                throw new InvalidOperationException("无法确认当前应用实例。");
            }
            catch { p.Dispose(); throw; }
        }
    }

    internal LaunchPreparation Prepare(bool queued, bool reopening)
    {
        var scan = Check();
        if (scan.Processes.Length == 0) return new([], []);
        if (!queued && !reopening && MatchesPrior(scan, scan.Processes, transaction!.Value))
            return new(scan.Processes, []);
        if (!PreservedStart.CanInspect(profile.Session, scan.Processes, queued)) throw CannotKeep();
        var keep = InspectBackground(scan);
        if (!PreservedStart.MatchesPreview(keep, keep)) throw CannotKeep();
        return new([], keep);
    }

    private static InvalidOperationException CannotKeep() => new(
        "已有组件的来源或状态无法确认，未启动或清理。可打开管家检查，或使用原快捷方式（本次不观察）。");

    private PreservedInstance[] InspectBackground(AppSnapshot scan)
    {
        if (!profile.Session.AllowPreservedStart || profile.Host == null || profile.LaunchId == null ||
            scan.Processes.Length > profile.Session.Residuals.Length) throw CannotKeep();
        var items = new List<PreservedInstance>();
        foreach (var target in scan.Processes)
        {
            if (target.Role != Role.Background) throw CannotKeep();
            var rule = profile.Session.Residuals.SingleOrDefault(r => string.Equals(
                Path.Combine(root, r.File.Replace("{version}", profile.Version)), target.Path, StringComparison.OrdinalIgnoreCase));
            if (rule == null || (string.Equals(rule.File, profile.Rule.Task.Target, StringComparison.OrdinalIgnoreCase) &&
                rule.Argument == profile.Rule.Task.Arguments)) throw CannotKeep();
            using var p = Process.GetProcessById(target.Pid);
            _ = p.SafeHandle;
            long created = p.StartTime.ToUniversalTime().Ticks;
            var command = CommandLine(p.Id);
            if (p.HasExited || p.MainModule?.FileName is not string path ||
                !PreservedStart.MayKeep(target, rule, path, command, SameUser(p), p.SessionId, desktop,
                    created, transaction!.Value.UtcTicks, scan.Time.UtcTicks) || p.HasExited) throw CannotKeep();
            items.Add(new(target, created));
        }
        return [.. items];
    }

    private sealed record PinnedResidual(Instance Target, Residual Rule, string Path, Process Process,
        int Parent, long Created, long Started, long Ended)
    {
        internal PreservedInstance Identity => new(Target, Created);
    }

    private bool StillOwned(PinnedResidual item)
    {
        if (item.Process.HasExited) return false;
        var command = CommandLine(item.Process.Id, out var parent);
        return parent == item.Parent && MatchesPinned(item, command);
    }

    private bool MatchesPinned(PinnedResidual item, string command)
    {
        var p = item.Process;
        return !p.HasExited && string.Equals(p.MainModule?.FileName, item.Path, StringComparison.OrdinalIgnoreCase) &&
            p.StartTime.ToUniversalTime().Ticks == item.Created &&
            SessionPolicy.Owned(item.Path, item.Rule, command, SameUser(p), p.SessionId, desktop,
                item.Created, item.Started, item.Ended) && !p.HasExited;
    }

    private void VerifyCycle(List<PinnedResidual> owned, AppSnapshot scan)
    {
        var pinned = owned.Select(c => c.Identity).ToArray();
        if (!ContinuousReopen.Matches(pinned, InspectBackground(scan)) || !owned.All(StillOwned))
            throw new InvalidOperationException("连续观察的组件已变化，未接管或清理。请重新检查。");
    }

    public async Task<LaunchOutcome> Run(IProgress<string> progress, CancellationToken token, LaunchPreparation preparation,
        LaunchSlot slot, Func<int, Instance[], Func<bool>, bool, Task<ExitResponse>> confirmExit, Func<Instance[], Task<bool>> confirmRestart, bool queued,
        Func<bool>? stillRemembered = null)
    {
        RequireDesktop(profile);
        if (stillRemembered != null && (queued || preparation.ReleaseBeforeStart.Length != 0 ||
            (preparation.Keep.Length > 0 && (!profile.Session.AllowPreservedStart ||
             preparation.Keep.Length != profile.Session.Residuals.Length || profile.Session.ObserveLockPair || profile.Session.ExtendedLockWait))))
            throw new InvalidOperationException("此启动场景需要单独确认。");
        traceEnabled = true;
        Trace(queued ? "session-request after-verified-cleanup" : "session-request");
        if (LaunchRequest.IsAppId(profile.LaunchId)) Trace("session-app " + profile.LaunchId);
        Trace("launch-origin " + EntryEvidence.Origin());
        var initial = Check();
        var kept = preparation.Keep;
        if (kept.Length > 0)
        {
            if (queued || preparation.ReleaseBeforeStart.Length != 0) throw CannotKeep();
            var current = InspectBackground(initial);
            // An explicit preview may shrink. A remembered preview must be exact.
            if (!PreservedStart.MatchesPreview(kept, current) || (stillRemembered != null && current.Length != kept.Length))
                throw CannotKeep();
            Trace($"preserved-start excluded={kept.Length}");
        }
        else
        {
            if (preparation.ReleaseBeforeStart.Length != 0 && initial.Processes.Length != 0)
            {
                await ReleaseExisting(preparation.ReleaseBeforeStart, token);
                initial = Check();
            }
            if (initial.Processes.Length != 0) throw new InvalidOperationException("存在其他运行组件，不能接管已有会话。");
        }
        if (stillRemembered != null)
        {
            if (!stillRemembered()) throw new InvalidOperationException("启动偏好已变化，请重新启动并确认。");
            Trace(kept.Length == 0 ? "launch-preference ordinary" : "launch-preference preserved");
        }
        var owned = new List<PinnedResidual>();
        try
        {
            for (int cycle = 1; ; cycle++)
            {
                var result = await RunRound(progress, token, kept, slot, confirmExit, owned, cycle);
                if (result != null) return result;
                // No queued startup and no imported state: the original owner still holds all handles.
                token.ThrowIfCancellationRequested();
                Trace("continuous-reopen revoked-previous-prompt");
                progress.Report("已撤销旧确认，正在核对连续观察的组件…");
                VerifyCycle(owned, Check());
                token.ThrowIfCancellationRequested();
                if (!await confirmRestart(owned.Select(c => c.Target).ToArray()))
                {
                    Trace("continuous-reopen cancelled");
                    return new("已取消重新启动，未清理。", CloseQuietly: true, ExitCode: 2);
                }
                token.ThrowIfCancellationRequested();
                RequireDesktop(profile);
                VerifyCycle(owned, Check());
                Trace($"continuous-reopen round={cycle + 1} pinned={owned.Count}");
            }
        }
        finally { foreach (var candidate in owned) candidate.Process.Dispose(); }
    }

    // A point-in-time observation, not a replacement for Check() or residual ownership.
    private AppSnapshot? ActivePair(Process main, Process tray)
    {
        RequireDesktop(profile);
        if (main.HasExited || tray.HasExited || transaction == null ||
            journal.Load() is not { Phase: Phase.Managed } current || current.Started != transaction ||
            !current.Plan.Installation.StartsWith($"{profile.Sid}|{root}|{profile.Version}|", StringComparison.OrdinalIgnoreCase))
            return null;
        var scan = new WindowsInventory(profile.Rule).Scan();
        return profile.Eligible(scan) && scan.Install.Root == root && SessionPolicy.DuplicateCandidate(scan, profile.Version) &&
            Matches(main, Role.Main) && Matches(tray, Role.Tray) && !main.HasExited && !tray.HasExited ? scan : null;

        bool Matches(Process process, Role role) => process.SessionId == desktop && SameUser(process) &&
            scan.Processes.Any(item => item.Role == role && item.Pid == process.Id &&
                string.Equals(item.Path, process.MainModule?.FileName, StringComparison.OrdinalIgnoreCase));
    }

    // Exclusion and veto evidence only. Normal exit handling must independently
    // establish ownership, pin targets and obtain fresh consent even after a resume.
    private sealed class LockBaseline : IDisposable
    {
        internal PreservedInstance[] Items = [];
        internal readonly List<Process> Handles = [];
        internal PreservedInstance[] Preview => [.. Items];
        internal bool Matches(PreservedInstance[] current) => ContinuousReopen.Matches(Items, current) &&
            Handles.Count == Items.Length && Handles.All(p => !p.HasExited);
        public void Dispose() { foreach (var p in Handles) p.Dispose(); Handles.Clear(); }
    }

    private PreservedInstance[] ActiveBackground(Process main, Process tray)
    {
        var scan = ActivePair(main, tray) ?? throw CannotKeep();
        return InspectBackground(scan with { Processes = scan.Processes.Where(p => p.Role == Role.Background).ToArray() });
    }

    private async Task<LockBaseline?> CaptureBaseline(Process main, Process tray, PreservedInstance[] kept,
        LockBaseline pins, Task firstExit, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        var limit = TimeSpan.FromSeconds(8);
        int expected = profile.Session.Residuals.Length;
        try
        {
            // Only retry a clean but incomplete inventory. Pin every arrival immediately.
            foreach (int at in new[] { 500, 1500, 3000, 5000, 7250 })
            {
                var delay = TimeSpan.FromMilliseconds(at) - clock.Elapsed;
                if (delay > TimeSpan.Zero) await Task.WhenAny(firstExit, Task.Delay(delay, token));
                token.ThrowIfCancellationRequested();
                if (firstExit.IsCompleted || clock.Elapsed >= limit) break;
                var items = ActiveBackground(main, tray);
                if (!PreservedStart.ExtendsBaseline(pins.Items, items, expected) || !kept.All(items.Contains)) throw CannotKeep();
                foreach (var item in items.Except(pins.Items))
                {
                    var p = Process.GetProcessById(item.Instance.Pid);
                    pins.Handles.Add(p);
                    _ = p.SafeHandle;
                    if (p.HasExited || p.StartTime.ToUniversalTime().Ticks != item.CreatedUtcTicks) throw CannotKeep();
                    if (kept.Contains(item)) continue;
                    _ = CommandLine(p.Id, out int parent);
                    if (item.CreatedUtcTicks < started.Ticks || (parent != main.Id && parent != tray.Id)) throw CannotKeep();
                }
                pins.Items = items;
                if (items.Length > 0 && !pins.Matches(items)) throw CannotKeep();
                token.ThrowIfCancellationRequested();
                if (firstExit.IsCompleted || main.HasExited || tray.HasExited || clock.Elapsed >= limit) break;
                Trace($"startup-baseline count={items.Length} elapsedMs={clock.ElapsedMilliseconds}");
                if (items.Length == expected) return pins;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException) { Trace("startup-baseline veto"); }
        pins.Dispose();
        Trace("lock-resume not-armed");
        return null;
    }

    // null means the same observer received a pre-consent request, not permission to launch.
    private async Task<LaunchOutcome?> RunRound(IProgress<string> progress, CancellationToken token, PreservedInstance[] kept,
        LaunchSlot slot, Func<int, Instance[], Func<bool>, bool, Task<ExitResponse>> confirmExit, List<PinnedResidual> owned, int cycle)
    {
        token.ThrowIfCancellationRequested();
        ended = default;
        Trace($"round-start {cycle}");
        token.ThrowIfCancellationRequested();
        using var main = Process.Start(new ProcessStartInfo(Path.Combine(root, profile.Rule.Main))
        { WorkingDirectory = root, UseShellExecute = false }) ?? throw new InvalidOperationException("启动失败");
        started = main.StartTime.ToUniversalTime();
        Trace("main-start");
        progress.Report("已启动，正在核对主程序与托盘…");
        using var tray = await ObserveTray(main, token);
        Trace("tray-observed");
        progress.Report(kept.Length > 0 ? "本次会话中 · 既有组件已排除，仅观察本次新启动的组件" :
            "本次会话中 · 主程序与托盘均结束后复查，停止观察不会退出应用");
        var probe = cycle == 1 ? Probe : null;
        var resume = cycle == 1 ? Resume : null;
        using var pins = new LockBaseline();
        LockBaseline? baseline = null;
        bool continued = false;
        using var wait = probe == null ? CancellationTokenSource.CreateLinkedTokenSource(token) : new CancellationTokenSource();
        try
        {
            var mainExit = main.WaitForExitAsync(wait.Token);
            var trayExit = tray.WaitForExitAsync(wait.Token);
            var firstExit = Task.WhenAny(mainExit, trayExit);
            slot.SetObserving(true);
            try
            {
                try
                {
                    if (resume != null) baseline = await CaptureBaseline(main, tray, kept, pins, firstExit, token);
                    if (cycle == 1 && kept.Length == 0 && baseline != null && resume is { LimitSeconds: 60 })
                        Intent?.Offer(baseline.Preview, firstExit);
                    if (resume == null || baseline == null) await firstExit.WaitAsync(token);
                    else continued = await resume.WaitForExit(firstExit, () =>
                    {
                        RequireDesktop(profile);
                        profile.Host!.VerifyActive(transaction!.Value);
                        return baseline.Matches(ActiveBackground(main, tray));
                    }, step =>
                    {
                        Trace(step);
                        if (step == "lock-resume continued") progress.Report("中断后复核通过 · 已继续观察原会话");
                    }, token);
                }
                finally { slot.SetObserving(false); }
            }
            catch (OperationCanceledException) when (probe != null && token.IsCancellationRequested)
            {
                // Only the pinned exit waits survive cancellation; never fall through to BeginExit.
                await probe.Record(firstExit, () => ActivePair(main, tray) != null, Trace);
                throw;
            }
            await Task.WhenAll(mainExit, trayExit).WaitAsync(TimeSpan.FromSeconds(16), token);
        }
        catch (TimeoutException) { Trace("exit-timeout"); return new("主程序和托盘未一起结束，跳过清理。"); }
        finally { wait.Cancel(); }
        token.ThrowIfCancellationRequested();
        var delta = main.ExitTime.ToUniversalTime() - tray.ExitTime.ToUniversalTime();
        Trace($"exit main={main.ExitCode} tray={tray.ExitCode} deltaMs={(long)delta.TotalMilliseconds}");
        ended = (main.ExitTime > tray.ExitTime ? main.ExitTime : tray.ExitTime).ToUniversalTime();
        int ticket = slot.BeginExit();
        var grace = Stopwatch.StartNew();
        progress.Report("主程序与托盘已结束 · 正在复查重开和更新");
        var snapshot = Check();
        var pending = snapshot.Processes;
        EnsureNotReopened();
        if (continued && pending.Length != 0 && !baseline!.Matches(InspectBackground(snapshot)))
            throw new InvalidOperationException("解锁后组件已变化，已停止收尾。");
        var review = SessionPolicy.ReviewExit(pending, kept, profile.Session.ConfirmAfterTrayCode, main.ExitCode, tray.ExitCode, delta);
        Trace($"exit-review {review}");
        switch (review)
        {
            case ExitReview.NoResiduals:
                RequirePinsExited();
                Trace("verified cleaned=0 remaining=0");
                return new("本次会话结束，复查未见已知残留。", CloseQuietly: true);
            case ExitReview.PreservedOnly:
                Trace($"preserved-only remaining={pending.Length}");
                return new($"已保留启动前的 {pending.Length} 个组件。", CloseQuietly: true);
            case ExitReview.IncompleteSignal:
                Trace("exit-reason " + ExitIntent.Classify(main.ExitCode, tray.ExitCode, delta, profile.Session.ConfirmAfterTrayCode, false, false));
                return new($"无法确认正常退出（主程序 {main.ExitCode}，托盘 {tray.ExitCode}），跳过清理。");
            case ExitReview.CheckOwnership:
                break;
            default:
                return new("存在未知组件，未清理。");
        }

        // Pin candidates before asking. Consent never covers a process which
        // appears later, even if it uses the same PID or executable.
        if (cycle > 1) VerifyCycle(owned, snapshot);
        else
        {
            foreach (var rule in profile.Session.Residuals)
            {
                EnsureNotReopened();
                var path = Path.Combine(root, rule.File.Replace("{version}", profile.Version));
                var candidates = pending.Where(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (candidates.Length != 1) continue;
                var target = candidates[0];
                if (PreservedStart.Excludes(kept, target)) continue;
                var p = Process.GetProcessById(target.Pid);
                bool keep = false;
                try
                {
                    _ = p.SafeHandle;
                    var command = CommandLine(p.Id, out var parent);
                    var candidate = new PinnedResidual(target, rule, path, p, parent, p.StartTime.ToUniversalTime().Ticks,
                        started.Ticks, ended.Ticks);
                    if ((parent == main.Id || parent == tray.Id) && MatchesPinned(candidate, command))
                    {
                        owned.Add(candidate);
                        keep = true;
                    }
                }
                finally { if (!keep) p.Dispose(); }
            }
        }
        EnsureNotReopened();
        if (owned.Count == 0) return new("没有可归属到本次会话的已知残留，未清理。");
        if (SharedConflict?.Invoke() == true) throw new InvalidOperationException("存在共享声明或知识库无法完整核验，已跳过清理。请核对知识卡。");
        if (profile.Host != null && profile.LaunchId != null && profile.Session.AllowContinuousReopen &&
            ContinuousReopen.CanOffer(profile.Session, kept.Length, pending, owned.Select(c => c.Identity).ToArray()))
        {
            if (cycle == 1) VerifyCycle(owned, snapshot);
            if (slot.OfferContinuation(ticket)) Trace($"continuous-reopen offered round={ticket} pinned={owned.Count}");
        }
        Trace("exit-confirm-request");
        var elapsed = Stopwatch.StartNew();
        // The UI polls only pinned handles and the worker's veto. Inventory
        // checks stay on this worker, never on the message loop.
        Exception? probeError = null;
        bool veto = false;
        bool DismissPrompt()
        {
            if (Volatile.Read(ref veto)) return true;
            try { return owned.All(c => c.Process.HasExited); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                probeError = ex;
                return true;
            }
        }
        var targets = owned.Select(c => c.Target).ToArray();
        bool keepEligible = LaunchPreference.MayRememberKeep(cycle, main.ExitCode, tray.ExitCode, kept.Length, pending, targets);
        Selected = null;
        var reason = ExitIntent.Classify(main.ExitCode, tray.ExitCode, delta, profile.Session.ConfirmAfterTrayCode, slot.Reopened, false);
        var identities = owned.Select(c => c.Identity).ToArray();
        var chosen = keepEligible && !continued && baseline != null && baseline.Matches(identities) &&
            targets.Length == profile.Session.Residuals.Length && delta > TimeSpan.Zero && delta <= TimeSpan.FromSeconds(1)
            ? Intent?.Consume(identities, tray.ExitTime.ToUniversalTime(), reason) : null;
        Intent?.Revoke();
        Task<ExitResponse> answer;
        if (chosen is { Length: > 0 } && slot.ConfirmExit(token, ticket))
        {
            Selected = chosen;
            Trace("exit-declared one-shot");
            answer = Task.FromResult(ExitResponse.Confirmed);
        }
        else answer = confirmExit(ticket, targets, DismissPrompt, keepEligible);
        var response = await ExitTiming.WatchPrompt(answer, () =>
        {
            // Forwarded managed requests are handled by FinishPrompt/VerifyCycle.
            if (token.IsCancellationRequested || slot.Reopened) return;
            if (!SessionPolicy.StillPending(pending, Check().Processes))
                throw new InvalidOperationException("等待退出确认时出现新组件，已停止处理。");
        }, () =>
        {
            Volatile.Write(ref veto, true);
            Trace("exit-prompt inventory-veto");
        });
        if (probeError != null) throw new InvalidOperationException("观察对象无法核对，停止收尾。", probeError);
        bool confirmed = response == ExitResponse.Confirmed;
        if (!confirmed && slot.FinishPrompt(ticket, token))
        {
            if (elapsed.Elapsed < TimeSpan.FromMinutes(2)) return null;
            Trace("continuous-reopen expired");
            return new("退出确认已超时，未清理或启动。请重新打开应用。");
        }
        EnsureNotReopened();
        return await FinishExit();

        async Task<LaunchOutcome> FinishExit()
        {
            if (!confirmed || elapsed.Elapsed > TimeSpan.FromMinutes(2))
            {
                if (response == ExitResponse.Quiet && keepEligible)
                {
                    Trace("quiet-exit observe");
                    await ExitTiming.ObserveUntil(ct => Task.WhenAll(owned.Select(c => c.Process.WaitForExitAsync(ct))),
                        grace, ExitTiming.Protection, token);
                    EnsureNotReopened();
                    if (!SessionPolicy.StillPending(pending, Check().Processes))
                        throw new InvalidOperationException("等待自然退出时有组件变化，已停止观察。");
                    EnsureNotReopened();
                }
                if (owned.All(c => c.Process.HasExited))
                {
                    Trace("exit-prompt targets-gone");
                    var live = Check();
                    EnsureNotReopened();
                    if (live.Processes.Length == 0)
                    {
                        RequirePinsExited();
                        Trace("verified cleaned=0 remaining=0");
                        return new("候选组件已自行退出，复查未见已知残留。", CloseQuietly: true);
                    }
                    Trace($"exit-prompt remaining={live.Processes.Length}");
                    return new("原候选已退出，仍有其他组件在运行，未处理。");
                }
                if (response is ExitResponse.KeepByPreference or ExitResponse.Quiet && keepEligible)
                {
                    Trace("exit-preference keep");
                    return new("已按偏好保留组件。", CloseQuietly: true);
                }
                if (response == ExitResponse.Keep && elapsed.Elapsed <= TimeSpan.FromMinutes(2))
                {
                    Trace("exit-feedback keep");
                    return new("已按你的选择保留组件。", CloseQuietly: true, ExplicitKeep: keepEligible);
                }
                Trace("exit-unconfirmed");
                return new("未确认本次退出或确认已过期，未清理。", CloseQuietly: true);
            }
            var approved = (Selected ?? targets).ToArray();
            if (approved.Length == 0 || approved.Distinct().Count() != approved.Length || !approved.All(targets.Contains))
                throw new InvalidOperationException("组件选择已变化。");
            var batch = new ResidualBatch(pending, kept, owned.Select(x => x.Identity).ToArray(), approved);
            Trace("exit-confirmed");
            if (approved.Length != targets.Length) Trace($"exit-subset count={approved.Length}");
            progress.Report("已确认退出 · 正在收尾，再次启动将排队等待");
            EnsureNotReopened();
            bool gone = await ExitTiming.ObserveGrace(ct => Task.WhenAll(owned.Select(c => c.Process.WaitForExitAsync(ct))),
                grace, () =>
                {
                    EnsureNotReopened();
                    Trace("cleanup-grace-recheck");
                    if (!SessionPolicy.StillPending(pending, Check().Processes))
                        throw new InvalidOperationException("保护期内出现新组件，停止清理。");
                    EnsureNotReopened();
                }, token);
            TimeSpan? natural = null;
            if (gone || owned.All(c => c.Process.HasExited))
            {
                RequirePinsExited();
                natural = grace.Elapsed;
                Trace("cleanup-natural all-exited");
            }
            await ExitTiming.DelayUntil(grace, ExitTiming.Protection, token);
            EnsureNotReopened();
            Trace("cleanup-grace-complete");
            if (cycle > 1 && natural == null) VerifyCycle(owned, Check());
            var pins = owned.ToDictionary(x => x.Identity);
            Instance[] final = [];
            PreservedInstance[] RefreshScope()
            {
                EnsureNotReopened();
                final = Check().Processes;
                if (!SessionPolicy.StillPending(pending, final))
                    throw new InvalidOperationException("出现新组件，停止清理。");
                var current = new List<PreservedInstance>();
                foreach (var target in final)
                {
                    using var live = Process.GetProcessById(target.Pid);
                    _ = live.SafeHandle;
                    var created = live.StartTime.ToUniversalTime().Ticks;
                    if (live.HasExited || !string.Equals(live.MainModule?.FileName, target.Path, StringComparison.OrdinalIgnoreCase) || live.HasExited)
                        throw new InvalidOperationException("复查时组件已变化，停止处理。");
                    current.Add(new(target, created));
                }
                EnsureNotReopened();
                return [.. current];
            }
            bool Validate(PreservedInstance identity)
            {
                if (SharedConflict?.Invoke() == true) throw new InvalidOperationException("组件依赖已变化，已停止处理。");
                bool matches = StillOwned(pins[identity]);
                EnsureNotReopened();
                return matches;
            }
            async Task<bool> Request(PreservedInstance identity, ResidualStep step)
            {
                var candidate = pins[identity];
                var p = candidate.Process;
                string role = candidate.Rule.File == profile.Rule.Task.Target ? "helper" : "widget";
                if (step == ResidualStep.AdapterFallback)
                {
                    if (!slot.Cleanup(token, () =>
                        {
                            if (p.HasExited) return false;
                            _ = WindowGate.Check(p);
                            token.ThrowIfCancellationRequested();
                            if (p.HasExited) return false;
                            p.Kill(entireProcessTree: false);
                            return true;
                        })) { Trace($"residual {role} already-exited"); return false; }
                    Trace($"residual {role} forced");
                    if (!await ExitTiming.ObserveUntil(p.WaitForExitAsync, Stopwatch.StartNew(), TimeSpan.FromSeconds(3), token))
                        throw new InvalidOperationException("组件未按时结束。");
                    return true;
                }
                IntPtr originalWindow = IntPtr.Zero;
                uint originalThread = 0;
                bool requested = slot.Cleanup(token, () =>
                {
                    if (p.HasExited) return false;
                    originalWindow = WindowGate.Check(p, out originalThread);
                    token.ThrowIfCancellationRequested();
                    return originalWindow != IntPtr.Zero && !p.HasExited && p.CloseMainWindow();
                });
                if (requested) Trace($"residual {role} close-requested");
                else if (!p.HasExited) Trace($"residual {role} " + (originalWindow == IntPtr.Zero ? "no-window" : "close-not-sent"));
                if (requested && await ExitTiming.ObserveUntil(p.WaitForExitAsync, Stopwatch.StartNew(), ExitTiming.NormalClose, token))
                    Trace($"residual {role} exited-after-request");
                else if (requested && !p.HasExited)
                {
                    p.Refresh();
                    var after = p.MainWindowHandle;
                    string state = after == IntPtr.Zero ? "gone" : after == originalWindow ? "same" : "changed";
                    string original = WindowGate.OriginalState(p, originalWindow, originalThread);
                    Trace($"residual {role} window-after-wait={state} original={original}");
                }
                return requested;
            }
            async Task Settle()
            {
                Trace("cleanup-actions-complete");
                if (natural is TimeSpan exited)
                    await ExitTiming.DelayUntil(grace, ExitTiming.NaturalDeadline(exited), token);
                else
                    await ExitTiming.DelayUntil(Stopwatch.StartNew(), ExitTiming.Settle, token);
            }
            // This is the existing authorized adapter only. Generic adapters do not inherit this fallback.
            var result = await batch.RunAsync(RefreshScope, id => pins[id].Process.HasExited, Validate,
                Request, Settle, token, allowAdapterFallback: true);
            var count = result.Finished;
            EnsureNotReopened();
            if (result.Empty)
            {
                RequirePinsExited();
                slot.CompleteCleanup(token);
            }
            Trace($"verified cleaned={count} remaining={final.Length}");
            SelectionVerified = count > 0 && result.SelectedRemaining == 0 && final.All(item => targets.Contains(item) && !approved.Contains(item));
            if (result.Empty)
                return new($"本次会话结束，处理 {count} 个残留。复查未见已知组件。", CloseQuietly: true);
            if (approved.Length < targets.Length && final.All(p => owned.Any(c => c.Target == p && !approved.Contains(p) && !c.Process.HasExited)))
                return new($"已处理 {count} 项，按选择保留 {final.Length} 项。", CloseQuietly: true);
            if (final.All(p => PreservedStart.Excludes(kept, p)))
                return new($"处理 {count} 个本次残留，另有 {final.Length} 个组件不在清理范围内，已保留。");
            return new($"仍有 {final.Length} 个已知进程，不继续尝试，请检查详情。");
        }

        void RequirePinsExited()
        {
            if (owned.Any(c => !c.Process.HasExited) || (continued && baseline!.Handles.Any(p => !p.HasExited)))
                throw new InvalidOperationException("仍有受观察的实例在运行，无法确认清零。");
        }

        void EnsureNotReopened()
        {
            token.ThrowIfCancellationRequested();
            if (slot.Reopened) throw new OperationCanceledException();
        }
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);
    private bool SameUser(Process p)
    {
        if (!OpenProcessToken(p.SafeHandle, 8, out var token)) return false;
        using (token)
        using (var owner = new WindowsIdentity(token.DangerousGetHandle())) return owner.User?.Value == profile.Sid;
    }
    private static string CommandLine(int pid) => CommandLine(pid, out _);
    private static string CommandLine(int pid, out int parent)
    {
        object? locator = null, services = null, process = null, properties = null, parentField = null, commandField = null;
        try
        {
            locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!)!;
            services = ((dynamic)locator).ConnectServer(".", @"root\cimv2");
            process = ((dynamic)services).Get($"Win32_Process.Handle='{pid}'");
            // Use explicit SWbem properties: dynamic field dispatch can fail on the second instance.
            properties = ((dynamic)process).Properties_;
            parentField = ((dynamic)properties).Item("ParentProcessId");
            commandField = ((dynamic)properties).Item("CommandLine");
            parent = Convert.ToInt32(((dynamic)parentField).Value);
            return ((dynamic)commandField).Value as string ?? "";
        }
        finally
        {
            foreach (var obj in new[] { commandField, parentField, properties, process, services, locator })
                if (obj != null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
        }
    }
}
