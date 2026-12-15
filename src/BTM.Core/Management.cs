namespace BTM.Core;

public enum Slot { Login, Scheduled, Preload }
public sealed record Setting(string Value, string Fingerprint);
public sealed record Change(Slot Slot, Setting Before, Setting After);
public sealed record Plan(string Installation, Change[] Changes);
public enum Phase { Applying, Managed, Restoring, Restored }
public sealed record Backup(Plan Plan, DateTimeOffset Started, Phase Phase, int Attempted, DateTimeOffset Updated, int Released = 0);

public static class Policy
{
    public static string? Block(AppSnapshot scan)
    {
        if (scan.Example || scan.Install.State != Installation.Verified || scan.Install.Version is null)
            return "没有可核验的本机安装。";
        if (scan.Warnings.Length != 0 || scan.Uncertain != 0) return "存在读取限制或归属冲突，请先查看核验提示。";
        if (scan.Processes.Any(p => p.Role is Role.Main or Role.Tray)) return "请从托盘正常退出应用，等待收尾后重新检查。";
        return null;
    }

    public static readonly string[] Labels = ["当前用户登录项", "计划任务", "预热服务"];
    public static string Describe(Change change) => change.Slot switch
    {
        Slot.Login => "当前用户：移除已启用的 Run 值，保留 Windows 启动偏好",
        Slot.Scheduled => "本机：禁用计划任务，保留任务定义与触发器",
        Slot.Preload => "本机：预热服务由自动改为手动，仍可按需启动",
        _ => throw new InvalidDataException()
    };
    // The same ownership mask drives the confirmation and the writes. An interrupted
    // apply may not have reached every entry; a partially restored entry is no longer ours.
    public static IEnumerable<Change> PendingRestore(Backup backup) => backup.Plan.Changes
        .Take(backup.Attempted).Reverse().Where(c => (backup.Released & (1 << (int)c.Slot)) == 0);
    public static string DescribeRestore(Change c) => c.Slot switch
    {
        Slot.Login => "当前用户：恢复原 Run 登录项及原始值类型",
        Slot.Scheduled => "本机：重新启用原计划任务，保留原触发器",
        Slot.Preload => "本机：将预热服务从手动恢复为自动启动",
        _ => throw new InvalidDataException()
    };
    public static Plan Make(string installation, Setting login, Setting task, Setting service)
    {
        var changes = new List<Change>();
        if (login.Value != "absent" && login.Value != "disabled")
            changes.Add(new(Slot.Login, login, login with { Value = "absent" }));
        if (task.Value == "enabled") changes.Add(new(Slot.Scheduled, task, task with { Value = "disabled" }));
        else if (task.Value is not ("missing" or "disabled" or "manual")) throw new InvalidDataException("任务状态未知");
        if (service.Value == "auto") changes.Add(new(Slot.Preload, service, service with { Value = "manual" }));
        else if (service.Value is not ("missing" or "disabled" or "manual")) throw new InvalidDataException("服务状态未知");
        return new(installation, [.. changes]);
    }
}

// Each write is limited to one field of one already identified object. The adapter
// revalidates identity and expected value immediately before calling the platform API.
public interface ISettings
{
    string Identity();
    Setting Read(Slot slot);
    void Replace(Slot slot, Setting expected, Setting next);
}
public interface IJournal
{
    Backup? Load();
    void Save(Backup backup);
}

public sealed class Transaction(ISettings settings, IJournal journal)
{
    private void Store(Backup b) => journal.Save(b with { Updated = DateTimeOffset.UtcNow });
    private void Check(Plan plan)
    {
        if (settings.Identity() != plan.Installation) throw new InvalidOperationException("安装位置、版本或用户已变化，已暂停操作。");
    }
    private void Verify(Change c, Setting expected)
    {
        if (settings.Read(c.Slot) != expected) throw new InvalidOperationException(Policy.Labels[(int)c.Slot] + "：配置已变化或回读不符。");
    }
    public void Apply(Plan plan)
    {
        if (journal.Load() is { Phase: not Phase.Restored }) throw new InvalidOperationException("已有管理或未完成的恢复记录。");
        if (plan.Changes.Length == 0) throw new InvalidOperationException("没有需要调整的已启用入口。");
        Check(plan);
        foreach (var c in plan.Changes) Verify(c, c.Before);
        var now = DateTimeOffset.UtcNow;
        var b = new Backup(plan, now, Phase.Applying, 0, now);
        Store(b);
        try
        {
            foreach (var c in plan.Changes)
            {
                Check(plan);
                Verify(c, c.Before);
                b = b with { Attempted = b.Attempted + 1 };
                Store(b); // durable intent precedes OS write; a crash may leave either value
                settings.Replace(c.Slot, c.Before, c.After);
                Verify(c, c.After);
            }
            Check(plan);
            foreach (var c in plan.Changes) Verify(c, c.After);
            Store(b with { Phase = Phase.Managed });
        }
        catch (Exception error)
        {
            try { Restore(); }
            catch (Exception reverse) { throw new InvalidOperationException($"设置失败：{error.Message}\n恢复未完成：{reverse.Message} 备份已保留。", error); }
            throw new InvalidOperationException($"设置失败，已回读确认原配置：{error.Message}", error);
        }
    }
    public void Restore()
    {
        var b = journal.Load() ?? throw new InvalidOperationException("未找到备份。");
        if (b.Phase == Phase.Restored) return;
        Check(b.Plan);
        b = b with { Phase = Phase.Restoring };
        Store(b);
        var errors = new List<string>();
        foreach (var c in Policy.PendingRestore(b))
        {
            int flag = 1 << (int)c.Slot;
            try
            {
                Check(b.Plan);
                var actual = settings.Read(c.Slot);
                if (actual != c.Before)
                {
                    if (actual != c.After) throw new InvalidOperationException("外部修改或对象已更换，不覆盖");
                    settings.Replace(c.Slot, c.After, c.Before);
                    Verify(c, c.Before);
                }
            }
            catch (Exception ex) { errors.Add(Policy.Labels[(int)c.Slot] + "：" + ex.Message); continue; }
            b = b with { Released = b.Released | flag };
            Store(b);
        }
        if (errors.Count > 0) throw new InvalidOperationException(string.Join("\n", errors));
        Check(b.Plan);
        Store(b with { Phase = Phase.Restored });
    }
}
