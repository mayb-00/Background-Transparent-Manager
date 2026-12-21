using BTM.Core;
using Microsoft.Win32;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace BTM.App;

// Still a rejection. Only an ordinary CLI preflight can use the snapshot
// to decide whether a separate ten-second status notice would be redundant.
internal sealed class ActiveApplicationException(string reason, AppSnapshot snapshot) : InvalidOperationException(reason)
{
    internal AppSnapshot Snapshot { get; } = snapshot;
}

// Host capabilities are tied to one compiled-in recovery kit, account, installation and plan.
internal sealed class HostScope
{
    private readonly LabProfile profile;
    private readonly StartupSettings settings;
    private readonly MachineJournal journal = new();
    private readonly string root;
    private readonly string machine;
    private readonly string fileHashes;
    private readonly Plan plan;
    private readonly string? prior;
    private readonly Setting login;
    internal bool IncludesLogin => login.Value != "absent";
    private readonly DateTimeOffset captured;
    private readonly string xml;
    private readonly string kit;
    private readonly string kitHash;
    private readonly string rescueHash;
    internal string App => profile.Rule.DisplayName + " " + profile.Version;
    internal bool Recovery { get; private set; }

    private static string Digest(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static string FileHash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal HostScope(LabProfile approved)
    {
        profile = approved;
        using var resource = typeof(HostScope).Assembly.GetManifestResourceStream("BTM.LabProfile.json")!;
        using var doc = JsonDocument.Parse(resource);
        var pins = doc.RootElement.GetProperty("trial");
        string Pin(string name) => pins.GetProperty(name).GetString() ?? throw new InvalidDataException();
        kit = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BTM", "Recovery", Pin("kit"));
        kitHash = Pin("baseline"); rescueHash = Pin("rescue");
        var data = File.ReadAllBytes(Path.Combine(kit, "baseline.json"));
        Require(Convert.ToHexString(SHA256.HashData(data)) == kitHash, "独立备份已变化。");
        using var backup = JsonDocument.Parse(data);
        var b = backup.RootElement;
        string Field(string name) => b.GetProperty(name).GetString() ?? throw new InvalidDataException();
        var withLogin = b.GetProperty("RunPresent").GetBoolean();
        Require(b.GetProperty("Schema").GetInt32() == (withLogin ? 2 : 1) && Field("Version") == profile.Version &&
            Field("TaskMode") == "enabled" && Field("SvcMode") == "auto" &&
            !b.GetProperty("ApprovalPresent").GetBoolean() && Field("Elevation") == "Manual" && b.GetProperty("Delay").GetInt32() == 0,
            "备份不适用于本次启动配置试验。");
        machine = Field("Machine"); fileHashes = Field("Files"); xml = Field("TaskXml");
        captured = b.GetProperty("Captured").GetDateTimeOffset();
        var rule = profile.Rule;
        root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), rule.DefaultFolder);
        var stamp = string.Join('|', profile.Sid, root, profile.Version, rule.Run.Value, rule.Task.Path, rule.Services.Single(s => s.Hosted).Name);
        Require(Digest(stamp) == Field("Owner"), "备份的用户或目标对象不符。");
        login = new("absent", "none");
        if (withLogin)
        {
            var line = Field("RunLine");
            Require(b.GetProperty("RunKind").GetInt32() == (int)RegistryValueKind.String &&
                line == Path.Combine(root, rule.Main) + " " + rule.Run.Arguments &&
                Attribution.RunCommand(line, Path.Combine(root, rule.Main), rule.Run.Arguments), "未核准的登录命令或值类型。");
            login = new("1:" + line, "none");
            prior = Field("Prior");
        }
        plan = Policy.Make(stamp, login, new("enabled", Field("TaskHash")), new("auto", Field("SvcHash")));
        settings = new StartupSettings(profile, Authorized);
    }
    internal bool Authorized(AppSnapshot s)
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
        return identity.User?.Value == profile.Sid && key?.GetValue("MachineGuid") is string guid && Digest(guid) == machine &&
            s.Install.State == Installation.Verified && s.Install.Root == root && s.Install.Version == profile.Version;
    }
    private void ValidateScope(bool applied, AppSnapshot? sessionScan = null)
    {
        var rule = profile.Rule;
        var scan = sessionScan ?? new WindowsInventory(rule).Scan();
        Require(Authorized(scan), "不是核准的电脑、账号或安装版本。");
        if (Policy.Block(scan) is string reason)
        {
            if (sessionScan != null && SessionPolicy.DuplicateCandidate(scan, profile.Version))
                throw new ActiveApplicationException(reason, scan);
            throw new InvalidOperationException(reason);
        }
        Require(scan.ServicesRunning == 0 && scan.Entries.Length == 4 && scan.Entries[3].Status == Startup.Manual &&
            scan.Entries[3].Running == false && scan.Entries[2].Running == false, "服务不在已批准的停止状态。");
        var actualLogin = sessionScan == null ? settings.Read(Slot.Login) : settings.ReadVerified(scan, Slot.Login);
        Require(actualLogin == (applied ? new Setting("absent", "none") : login), "用户启动项或偏好已变化。");
        VerifyFiles(rule);
    }
    private void VerifyFiles(Rule rule)
    {
        var files = new[] { rule.Main, rule.Task.Target, rule.Services.Single(s => s.Hosted).Target.Replace("{version}", profile.Version) };
        Require(string.Join('|', files.Select(f => FileHash(Path.Combine(root, f)))) == fileHashes, "应用文件已变化。");
    }
    private void Original()
    {
        ValidateScope(false);
        Require(TrialCycle.SamePlan(plan, settings.Prepare()), "当前配置与原始备份不一致。");
        Require(settings.TaskXml() == xml, "完整任务定义与原始备份不同，需进一步核对。");
    }
    private void Applied()
    {
        ValidateScope(true);
        foreach (var c in plan.Changes) Require(settings.Read(c.Slot) == c.After, "试验状态回读不符。");
    }
    internal void Preflight(bool requireTrial = false)
    {
        Recovery = false;
        Require(FileHash(Path.Combine(kit,"baseline.json")) == kitHash && FileHash(Path.Combine(kit,"Rescue.ps1")) == rescueHash,
            "独立恢复包校验失败。");
        var b = journal.Load(out var digest);
        if (IncludesLogin) Require(b != null, "缺少核准的历史事务，停止试验。");
        var predecessor = b != null && !requireTrial && TrialCycle.PriorTrial(plan, b, captured, prior, digest);
        if (b != null && !predecessor)
        {
            Require(TrialCycle.SamePlan(plan, b.Plan) && b.Started >= captured, "发现无关或过期的事务记录，禁止覆盖。");
            Recovery = b.Phase != Phase.Restored;
        }
        if (requireTrial) Require(b != null && (Recovery || TrialCycle.Complete(plan, b, Phase.Restored)), "请先完成本机接管与恢复试验。");
        if (Recovery) Require(settings.Identity() == plan.Installation, "恢复对象不符。"); else Original();
    }
    internal void RequireManaged()
    {
        Preflight(true);
        Require(Recovery && journal.Load() is { } saved && TrialCycle.Complete(plan, saved, Phase.Managed), "没有完整的管理记录。");
        var scan = new WindowsInventory(profile.Rule).Scan();
        ValidateScope(true, scan);
        foreach (var c in plan.Changes) Require(settings.ReadVerified(scan, c.Slot) == c.After, "管理状态回读不符。");
    }
    // Read-only, while the original pair is still active. Never substitute this
    // for RequireManaged at launch, exit, or before a configuration change.
    internal void VerifyActive(DateTimeOffset started)
    {
        Preflight(true);
        Require(Recovery && journal.Load() is { } saved && saved.Started == started &&
            TrialCycle.Complete(plan, saved, Phase.Managed), "管理事务已变化。");
        var scan = new WindowsInventory(profile.Rule).Scan();
        Require(Authorized(scan) && SessionPolicy.DuplicateCandidate(scan, profile.Version) &&
            scan.Entries.Length == 4 && scan.Entries[3].Status == Startup.Manual &&
            scan.Entries[3].Running == false && scan.Entries[2].Running == false, "活动会话状态已变化。");
        Require(settings.Read(Slot.Login) == new Setting("absent", "none"), "用户启动项或偏好已变化。");
        foreach (var change in plan.Changes) Require(settings.Read(change.Slot) == change.After, "管理状态回读不符。");
        VerifyFiles(profile.Rule);
    }
    // No Preflight: it mutates the current request's Recovery flag. Never use a
    // preview to authorize a launch, write, or rescue script execution.
    internal (DateTimeOffset Started, RecoveryItem[] Items) ReviewRecovery()
    {
        void CheckKit() => Require(FileHash(Path.Combine(kit, "baseline.json")) == kitHash &&
            FileHash(Path.Combine(kit, "Rescue.ps1")) == rescueHash, "独立恢复包校验失败。");
        CheckKit();
        var b = journal.Load(out var before) ?? throw new InvalidDataException();
        Require(before != null && b.Started >= captured && settings.Identity() == plan.Installation, "恢复对象不符。");
        VerifyFiles(profile.Rule);
        var items = RecoveryReview.Inspect(plan, b, slot =>
        {
            try { return settings.Read(slot); }
            catch (Exception e) when (e is not OutOfMemoryException) { return null; }
        });
        CheckKit();
        _ = journal.Load(out var after);
        Require(before == after, "核对期间管理记录已变化。");
        return (b.Started, items);
    }

    internal Change[] Reverted(DateTimeOffset started)
    {
        Preflight(true);
        var scan = new WindowsInventory(profile.Rule).Scan();
        Require(Authorized(scan) && Policy.Block(scan) == null && scan.Processes.Length == 0 && scan.ServicesRunning == 0 &&
            scan.Entries.Length == 4 && scan.Entries[3].Status == Startup.Manual && scan.Entries[3].Running == false &&
            scan.Entries[2].Running == false, "请先退出应用并核对服务状态。");
        VerifyFiles(profile.Rule);
        var receipt = journal.Load() ?? throw new InvalidDataException();
        Require(Recovery && receipt.Started == started && IncludesLogin, "管理事务已变化。");
        return RestrictionReview.Reverted(plan, receipt, slot => settings.ReadVerified(scan, slot));
    }

    internal void Reapply(DateTimeOffset started, Change[] preview, Action? guard = null)
    {
        if (guard != null) Require(preview is [{ Slot: Slot.Login }], "限时维护只允许当前用户登录项。");
        var writer = guard == null ? settings : new StartupSettings(profile, Authorized) { BeforeLoginWrite = guard };
        // Each individual change is already covered by the original durable transaction.
        // Interrupted repairs leave the original journal intact and can be reviewed again.
        for (int i = 0; i < preview.Length; ++i)
        {
            var current = Reverted(started);
            Require(current.SequenceEqual(preview.Skip(i)), "核对期间配置已变化，已停止。请重新核对各项。");
            var c = current[0];
            writer.Replace(c.Slot, c.Before, c.After);
            Require(settings.Read(c.Slot) == c.After, "修复后回读失败。请保留原记录并重新检查。");
        }
        RequireManaged();
    }

    internal void Change(bool restore)
    {
        Preflight(true);
        Require(restore == Recovery, "操作期间管理状态已变化，请刷新。");
        var tx = new Transaction(settings, journal);
        if (restore)
        {
            tx.Restore();
            Original();
            return;
        }
        tx.Apply(plan);
        try { Applied(); }
        catch { tx.Restore(); throw; }
    }
    internal void Execute()
    {
        var previous = Recovery;
        Preflight();
        Require(Recovery == previous, "确认后状态变化，已取消。");
        if (Recovery) { new Transaction(settings, journal).Restore(); Original(); }
        else new TrialCycle(settings, journal).Run(plan, settings.Prepare, Applied, Original);
        Require(journal.Load()?.Phase == Phase.Restored, "事务记录未能确认恢复。");
    }
}
