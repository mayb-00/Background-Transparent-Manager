using BTM.Core;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace BTM.App;

// One user-issued launch. Existing interactive sessions are never adopted.
internal sealed class ManagedSession(LabProfile profile)
{
    private readonly int desktop = Process.GetCurrentProcess().SessionId;
    private readonly MachineJournal journal = new();
    private DateTimeOffset? transaction;
    private DateTime started, ended;
    private string root = "";
    private readonly Guid session = Guid.NewGuid();

    // Fixed diagnostic events only. Never write command lines, user identifiers or window titles.
    internal void Trace(string step)
    {
        if (profile.Host == null) return;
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
            var first = prior.MainWindowHandle;
            if (!prior.CloseMainWindow()) throw new InvalidOperationException("无法正常关闭原挂件，取消启动。");
            if (!prior.WaitForExit(2000))
            {
                // A widget can own a second visible surface. Never retry the same window.
                prior.Refresh();
                if (!prior.HasExited && prior.MainWindowHandle != IntPtr.Zero && prior.MainWindowHandle != first &&
                    MatchesPrior(Check(), approved, transaction.Value) && !prior.HasExited)
                {
                    token.ThrowIfCancellationRequested();
                    prior.CloseMainWindow();
                }
                if (!prior.WaitForExit(2000))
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
        if (!p.WaitForExit(3000)) throw new InvalidOperationException("原有守护组件尚未退出。");
        Trace("prior-helper-ended");
        await Task.Delay(1500, token);
    }

    private AppSnapshot Check()
    {
        var s = new WindowsInventory(profile.Rule).Scan();
        if (!profile.Eligible(s) || s.Install.Root == null || (root.Length > 0 && root != s.Install.Root))
            throw new InvalidOperationException("测试账号、应用路径或版本已变化。");
        root = s.Install.Root;
        var b = journal.Load();
        if (b == null || b.Phase != Phase.Managed || (transaction != null && transaction != b.Started) ||
            !b.Plan.Installation.StartsWith($"{profile.Sid}|{root}|{profile.Version}|", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("管理记录已变化。");
        transaction = b.Started;
        profile.Host?.RequireManaged();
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

    public async Task<string> Run(IProgress<string> progress, CancellationToken token, Instance[] approvedPrior, Func<Task<bool>> confirmExit)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!profile.CanManage || desktop == 0 || new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            throw new InvalidOperationException("请在桌面以普通用户权限打开管家。");
        Trace("session-request");
        var initial = Check();
        if (approvedPrior.Length != 0 && initial.Processes.Length != 0)
        {
            await ReleaseExisting(approvedPrior, token);
            initial = Check();
        }
        if (initial.Processes.Length != 0) throw new InvalidOperationException("存在其他运行组件，不能接管已有会话。");
        token.ThrowIfCancellationRequested();
        using var main = Process.Start(new ProcessStartInfo(Path.Combine(root, profile.Rule.Main))
        { WorkingDirectory = root, UseShellExecute = false }) ?? throw new InvalidOperationException("启动失败");
        started = main.StartTime.ToUniversalTime();
        Trace("main-start");
        progress.Report("已启动，正在核对主程序与托盘…");
        using var tray = await ObserveTray(main, token);
        Trace("tray-observed");
        progress.Report("本次会话中 · 主程序与托盘均结束后复查，关闭管家将停止观察");
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            var mainExit = main.WaitForExitAsync(wait.Token);
            var trayExit = tray.WaitForExitAsync(wait.Token);
            await Task.WhenAny(mainExit, trayExit);
            await Task.WhenAll(mainExit, trayExit).WaitAsync(TimeSpan.FromSeconds(16), token);
        }
        catch (TimeoutException) { Trace("exit-timeout"); return "主程序和托盘未一起结束，跳过清理。"; }
        finally { wait.Cancel(); }
        var delta = main.ExitTime.ToUniversalTime() - tray.ExitTime.ToUniversalTime();
        Trace($"exit main={main.ExitCode} tray={tray.ExitCode} deltaMs={(long)delta.TotalMilliseconds}");
        if (!SessionPolicy.MayAsk(profile.Session.ConfirmAfterTrayCode, main.ExitCode, tray.ExitCode, delta))
            return $"无法确认正常退出（主程序 {main.ExitCode}，托盘 {tray.ExitCode}），跳过清理。";
        ended = (main.ExitTime > tray.ExitTime ? main.ExitTime : tray.ExitTime).ToUniversalTime();
        // Ask during the grace period, never release a process before it expires.
        var grace = Task.Delay(TimeSpan.FromSeconds(6), token);
        progress.Report("主程序与托盘已结束 · 正在复查重开和更新");
        var pending = Check().Processes;
        if (pending.Length != 0)
        {
            if (pending.Any(p => p.Role != Role.Background)) return "存在未知组件，未清理。";
            Trace("exit-confirm-request");
            var elapsed = Stopwatch.StartNew();
            if (!await confirmExit() || elapsed.Elapsed > TimeSpan.FromMinutes(2))
            {
                Trace("exit-unconfirmed");
                return "未确认本次退出或确认已过期，未清理。";
            }
            token.ThrowIfCancellationRequested();
            Trace("exit-confirmed");
        }
        await grace;
        token.ThrowIfCancellationRequested();
        bool Present(Instance target)
        {
            var current = Check().Processes;
            if (!SessionPolicy.StillPending(pending, current))
                throw new InvalidOperationException("出现新组件，停止清理。");
            return current.Contains(target);
        }
        var remaining = Check().Processes;
        if (remaining.Length != 0 && !SessionPolicy.StillPending(pending, remaining))
            return "确认期间运行组件已变化，未清理。";
        var count = 0;
        foreach (var r in profile.Session.Residuals)
        {
            string path = Path.Combine(root, r.File.Replace("{version}", profile.Version));
            var candidates = pending.Where(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (candidates.Length != 1) continue;
            var target = candidates[0];
            if (!Present(target)) continue;
            using var p = Process.GetProcessById(target.Pid);
            _ = p.SafeHandle; // pin the process object, never end a process tree or reopen by name
            var command = CommandLine(p.Id, out var parent);
            if (parent != main.Id && parent != tray.Id) continue;
            if (!string.Equals(p.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase) ||
                !SessionPolicy.Owned(path, r, command, SameUser(p), p.SessionId, desktop,
                    p.StartTime.ToUniversalTime().Ticks, started.Ticks, ended.Ticks)) continue;
            if (!Present(target) || p.HasExited) continue;
            token.ThrowIfCancellationRequested();
            if (!p.CloseMainWindow() || !p.WaitForExit(2000))
            {
                if (!Present(target) || p.HasExited) continue;
                token.ThrowIfCancellationRequested();
                p.Kill(entireProcessTree: false);
                if (!p.WaitForExit(3000)) throw new InvalidOperationException("组件未按时结束。");
            }
            count++;
        }
        await Task.Delay(2000, token);
        var final = Check();
        Trace($"verified cleaned={count} remaining={final.Processes.Length}");
        return final.Processes.Length == 0 ? $"本次会话结束，处理 {count} 个残留。复查未见已知组件。" :
            $"仍有 {final.Processes.Length} 个已知进程，不继续尝试，请检查详情。";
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
