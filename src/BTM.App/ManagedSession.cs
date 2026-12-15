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

    internal static bool Candidate(LabProfile profile, AppSnapshot scan) =>
        scan.Processes is [{ Role: Role.Background } p] && scan.Install.Root != null &&
        profile.Host != null && profile.Session.Residuals.Any(r => r.File == profile.Rule.Task.Target) &&
        string.Equals(p.Path, Path.Combine(scan.Install.Root, profile.Rule.Task.Target), StringComparison.OrdinalIgnoreCase);

    internal bool MatchesHelper(AppSnapshot scan, Instance approved, Process p, DateTimeOffset managedSince)
    {
        if (!Candidate(profile, scan) || p.HasExited || p.Id != approved.Pid || p.MainWindowHandle != IntPtr.Zero ||
            !string.Equals(p.MainModule?.FileName, approved.Path, StringComparison.OrdinalIgnoreCase)) return false;
        return SessionPolicy.ExistingHelper(scan.Processes, approved, Path.Combine(scan.Install.Root!, profile.Rule.Task.Target),
            profile.Rule.Task.Arguments, CommandLine(p.Id), SameUser(p), p.SessionId, desktop,
            p.StartTime.ToUniversalTime().Ticks, managedSince.UtcTicks);
    }

    private async Task ReleaseExisting(Instance approved, CancellationToken token)
    {
        using var p = Process.GetProcessById(approved.Pid);
        _ = p.SafeHandle;
        var current = Check();
        if (!MatchesHelper(current, approved, p, transaction!.Value))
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

    public async Task<string> Run(IProgress<string> progress, CancellationToken token, Instance? approvedHelper, Func<Task<bool>> confirmExit)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!profile.CanManage || desktop == 0 || new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            throw new InvalidOperationException("请在桌面以普通用户权限打开管家。");
        Trace("session-request");
        var initial = Check();
        if (approvedHelper != null && initial.Processes.Length != 0)
        {
            await ReleaseExisting(approvedHelper, token);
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
        progress.Report("本次会话中 · 收到托盘退出后会复查，关闭管家将停止观察");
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
        var ask = SessionPolicy.MayAsk(profile.Session.ConfirmAfterTrayCode, main.ExitCode, tray.ExitCode, delta);
        if (!ask && !SessionPolicy.CleanExit(main.ExitCode, tray.ExitCode, delta))
            return $"无法确认正常退出（主程序 {main.ExitCode}，托盘 {tray.ExitCode}），跳过清理。";
        ended = (main.ExitTime > tray.ExitTime ? main.ExitTime : tray.ExitTime).ToUniversalTime();
        progress.Report("主程序与托盘已结束 · 等待 6 秒，复查重开和更新");
        await Task.Delay(TimeSpan.FromSeconds(6), token);
        var pending = Check().Processes;
        if (ask && pending.Length != 0)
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
            if (Check().Processes.Except(pending).Any()) return "确认期间运行组件已变化，未清理。";
        }
        var count = 0;
        foreach (var r in profile.Session.Residuals)
        {
            string path = Path.Combine(root, r.File.Replace("{version}", profile.Version));
            var candidates = pending.Where(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (candidates.Length != 1) continue;
            var target = candidates[0];
            if (!Check().Processes.Contains(target)) continue;
            using var p = Process.GetProcessById(target.Pid);
            _ = p.SafeHandle; // pin the process object, never end a process tree or reopen by name
            var command = CommandLine(p.Id, out var parent);
            if (ask && parent != main.Id && parent != tray.Id) continue;
            if (!string.Equals(p.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase) ||
                !SessionPolicy.Owned(path, r.Argument, command, SameUser(p), p.SessionId, desktop,
                    p.StartTime.ToUniversalTime().Ticks, started.Ticks, ended.Ticks)) continue;
            if (!Check().Processes.Contains(target) || p.HasExited) continue;
            token.ThrowIfCancellationRequested();
            if (!p.CloseMainWindow() || !p.WaitForExit(2000))
            {
                if (!Check().Processes.Contains(target) || p.HasExited) continue;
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
        object? locator = null, services = null, process = null;
        try
        {
            locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!)!;
            services = ((dynamic)locator).ConnectServer(".", @"root\cimv2");
            process = ((dynamic)services).Get($"Win32_Process.Handle='{pid}'");
            parent = Convert.ToInt32(((dynamic)process).ParentProcessId);
            return ((dynamic)process).CommandLine ?? "";
        }
        finally
        {
            foreach (var obj in new[] { process, services, locator })
                if (obj != null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
        }
    }
}
