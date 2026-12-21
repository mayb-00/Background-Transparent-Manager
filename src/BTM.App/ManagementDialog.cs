using System.Diagnostics;
using System.Security.Principal;
using BTM.Core;

namespace BTM.App;

internal static class ManagementDialog
{
    internal const string Scope = "仅设置下次启动，不会关闭正在运行的组件。机器级设置可能影响其他用户。\n此版不常驻，应用更新或自行写回后可能再次启动。";
    internal static string Preview(AppSnapshot scan)
    {
        var reasons = Policy.Block(scan);
        var text = $"{scan.Name} {scan.Install.Version}  ·  启动管理预览\n\n";
        foreach (var entry in scan.Entries)
        {
            var action = entry.Status switch
            {
                Startup.Unknown or Startup.Mismatch => "无法核验，暂停操作",
                Startup.Enabled when entry.Kind == "登录启动" => "移除该 Run 值（保留原值和类型备份）",
                Startup.Enabled when entry.Kind == "计划任务" => "禁用，不删除任务",
                Startup.Enabled when entry.Kind == "系统服务" && LabProfile.Current?.Rule.Services.Any(s => s.Hosted && s.Name == entry.Name) == true => "自动 → 手动，不停止服务",
                Startup.Enabled => "没有核准的修改策略",
                Startup.Missing => "未发现，跳过",
                Startup.Manual => "手动，保持不变",
                _ => "已禁用，保持不变"
            };
            text += $"{entry.Label}：{action}\n";
        }
        return text + "\n" + (reasons == null ? "" : reasons + "\n") + Scope + "\n\n只有核准的设备、用户和版本可执行。当前预览没有修改任何配置。";
    }
    internal static async Task<bool> OpenAsync(bool restore, bool repair = false)
    {
        using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, repair ? "--repair" : restore ? "--restore" : "--manage") { UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory })
            ?? throw new InvalidOperationException("无法启动授权窗口");
        await process.WaitForExitAsync();
        if (process.ExitCode == 5) throw new UnauthorizedAccessException("授权账号或测试环境不匹配，没有执行修改。");
        if (process.ExitCode is not (0 or 1 or 2)) throw new InvalidOperationException("管理窗口意外结束，请重新检查配置与恢复状态。");
        return process.ExitCode == 0;
    }

    // Elevated instance accepts no caller-specified values or paths. Build
    // its own fresh plan from the embedded lab profile and require local confirmation.
    internal static int Confirm(bool requestedRestore, bool repair = false)
    {
        if (LabProfile.Current is not { CanManage: true } profile) return 5;
        using var identity = WindowsIdentity.GetCurrent();
        if (identity.User?.Value != profile.Sid || !new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 5;
        using var gate = new Mutex(false, @"Global\BTM.M2.StartupTransaction");
        try
        {
            try { if (!gate.WaitOne(0)) throw new InvalidOperationException("已有操作正在执行，请稍后刷新。"); }
            catch (AbandonedMutexException) { /* Read durable transaction state before proceeding. */ }
            using var launch = new LaunchSlot(profile.LaunchScope);
            if (launch.Enter(requestReopen: false) != LaunchAdmission.Acquired)
                throw new InvalidOperationException("正在启动或观察应用，请先停止观察，再修改启动设置。");
            var journal = new MachineJournal();
            var settings = new StartupSettings(profile);
            var transaction = new Transaction(settings, journal);
            var b = journal.Load();
            if (repair)
            {
                if (profile.Host is not { } bound || b is not { Phase: Phase.Managed }) return 5;
                var reverted = bound.Reverted(b.Started);
                if (reverted.Length == 0) { MessageBox.Show("未发现与原备份完全相同的回写项，无需修复。"); return 2; }
                string changes = string.Join("\n", reverted.Select(c => "• " + Policy.Describe(c)));
                if (MessageBox.Show($"{bound.App}\n以下项目与管理前备份相同，不能确定是谁改回的。\n{changes}\n\n是否重新应用以上限制？原备份不变。机器级设置可能影响其他用户。若中断，部分限制可能已生效，请重新核对。",
                    "修复启动限制", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return 2;
                bound.Reapply(b.Started, reverted);
                return 0;
            }
            bool restore = b is { Phase: not Phase.Restored };
            if (restore != requestedRestore) throw new InvalidOperationException("管理状态已变化，请先重新检查。");
            profile.Host?.Preflight(true);
            var plan = restore ? b!.Plan : settings.Prepare();
            if (plan.Changes.Length == 0) throw new InvalidOperationException("没有需要调整的启动入口。");
            var caption = restore ? "解除管理并恢复" : "开启启动管理";
            var actions = restore ? Policy.PendingRestore(b!).Select(Policy.DescribeRestore) : plan.Changes.Select(Policy.Describe);
            var details = string.Join("\n", actions.Select(action => "• " + action));
            if (details.Length == 0) details = "没有待撤回的项目，仅完成恢复记录。";
            var note = restore ? $"备份时间：{b!.Started.LocalDateTime:yyyy-MM-dd HH:mm:ss}。逐项核对，外部冲突不会被覆盖。" : "将先备份，再逐项写入和核验。失败时尝试恢复。";
            var impact = restore ? "恢复后，应用可能再次随系统或定时启动。机器级设置可能影响其他用户。" : Scope;
            var target = profile.Host == null ? "测试机" : "本机 · 设置将持续生效，解除管理才会恢复";
            if (MessageBox.Show($"{profile.Rule.DisplayName} {profile.Version}  ·  {target}\n\n{note}\n{details}\n\n{impact}\n\n确认{caption}？", caption, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return 2;
            if (profile.Host is { } host) host.Change(restore);
            else if (restore) transaction.Restore();
            else
            {
                var fresh = settings.Prepare();
                if (plan.Installation != fresh.Installation || !plan.Changes.SequenceEqual(fresh.Changes)) throw new InvalidOperationException("预览后配置已变化，请刷新。");
                transaction.Apply(plan);
            }
            // Report successful readback in the ordinary desktop window. Do not keep
            // the elevated process and its transaction mutex alive for a second click.
            return 0;
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "操作未完成", MessageBoxButtons.OK, MessageBoxIcon.Warning); return 1; }
    }
}
