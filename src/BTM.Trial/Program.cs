using BTM.Core;
using Microsoft.Win32;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace BTM.App;

// Separate executable: no session manager, process termination, arbitrary rule file or permanent apply command.
internal sealed class Trial
{
    private readonly LabProfile profile;
    private readonly StartupSettings settings;
    private readonly MachineJournal journal = new();
    private readonly string root;
    private readonly string machine;
    private readonly string fileHashes;
    private readonly Plan plan;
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

    internal Trial()
    {
        profile = LabProfile.Current ?? throw new InvalidOperationException("此构建没有核准的本机试验配置。");
        using var resource = typeof(Trial).Assembly.GetManifestResourceStream("BTM.LabProfile.json")!;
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
        Require(b.GetProperty("Schema").GetInt32() == 1 && Field("Version") == profile.Version &&
            Field("TaskMode") == "enabled" && Field("SvcMode") == "auto" && !b.GetProperty("RunPresent").GetBoolean() &&
            !b.GetProperty("ApprovalPresent").GetBoolean() && Field("Elevation") == "Manual" && b.GetProperty("Delay").GetInt32() == 0,
            "备份不适用于本次两项试验。");
        machine = Field("Machine"); fileHashes = Field("Files"); xml = Field("TaskXml");
        captured = b.GetProperty("Captured").GetDateTimeOffset();
        var rule = profile.Rule;
        root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), rule.DefaultFolder);
        var stamp = string.Join('|', profile.Sid, root, profile.Version, rule.Run.Value, rule.Task.Path, rule.Services.Single(s => s.Hosted).Name);
        Require(Digest(stamp) == Field("Owner"), "备份的用户或目标对象不符。");
        plan = Policy.Make(stamp, new("absent", "none"), new("enabled", Field("TaskHash")), new("auto", Field("SvcHash")));
        settings = new StartupSettings(profile, Authorized);
    }
    private bool Authorized(AppSnapshot s)
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
        return identity.User?.Value == profile.Sid && key?.GetValue("MachineGuid") is string guid && Digest(guid) == machine &&
            s.Install.State == Installation.Verified && s.Install.Root == root && s.Install.Version == profile.Version;
    }
    private void ValidateScope()
    {
        var rule = profile.Rule;
        var scan = new WindowsInventory(rule).Scan();
        Require(Authorized(scan), "不是核准的电脑、账号或安装版本。");
        if (Policy.Block(scan) is string reason) throw new InvalidOperationException(reason);
        Require(scan.ServicesRunning == 0 && scan.Entries.Length == 4 && scan.Entries[3].Status == Startup.Manual &&
            scan.Entries[3].Running == false && scan.Entries[2].Running == false, "服务不在已批准的停止状态。");
        Require(settings.Read(Slot.Login) == new Setting("absent", "none"), "用户启动项或偏好已变化。");
        var files = new[] { rule.Main, rule.Task.Target, rule.Services.Single(s => s.Hosted).Target.Replace("{version}", profile.Version) };
        Require(string.Join('|', files.Select(f => FileHash(Path.Combine(root, f)))) == fileHashes, "应用文件已变化。");
    }
    private void Original()
    {
        ValidateScope();
        Require(TrialCycle.SamePlan(plan, settings.Prepare()), "当前两项配置与原始备份不一致。");
        Require(settings.TaskXml() == xml, "完整任务定义与原始备份不同，需进一步核对。");
    }
    private void Applied()
    {
        ValidateScope();
        foreach (var c in plan.Changes) Require(settings.Read(c.Slot) == c.After, "试验状态回读不符。");
    }
    internal void Preflight()
    {
        Require(FileHash(Path.Combine(kit,"baseline.json")) == kitHash && FileHash(Path.Combine(kit,"Rescue.ps1")) == rescueHash,
            "独立恢复包校验失败。");
        var b = journal.Load();
        if (b != null)
        {
            Require(TrialCycle.SamePlan(plan, b.Plan) && b.Started >= captured, "发现无关或过期的事务记录，禁止覆盖。");
            Recovery = b.Phase != Phase.Restored;
        }
        if (Recovery) Require(settings.Identity() == plan.Installation, "恢复对象不符。"); else Original();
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

internal static class Program
{
    private const string Title = "后台透明管家 · 本机两项验证";
    [STAThread]
    private static int Main(string[] args)
    {
        bool check = args is ["--check"];
        if (args.Length > 0 && !check && args is not ["--confirm"]) return 5;
        if (!check) ApplicationConfiguration.Initialize();
        try
        {
            var trial = new Trial();
            trial.Preflight();
            if (check) return Report(trial.Recovery ? "recovery-pending" : "ready", trial.App, 0);
            using var identity = WindowsIdentity.GetCurrent();
            bool admin = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            if (!admin)
            {
                if (args.Length > 0) throw new UnauthorizedAccessException("未获得同一账号的管理员权限。");
                using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--confirm")
                    { Verb = "runas", UseShellExecute = true, WorkingDirectory = Environment.SystemDirectory });
                if (child == null) throw new InvalidOperationException("未启动授权窗口。");
                child.WaitForExit(); return child.ExitCode;
            }
            using var gate = new Mutex(false, @"Global\BTM.M2.StartupTransaction");
            try { if (!gate.WaitOne(0)) throw new InvalidOperationException("另一项操作正在执行。"); }
            catch (AbandonedMutexException) { }
            trial.Preflight();
            var action = trial.Recovery ? "存在未完成事务。仅尝试继续恢复原设置。" :
                "① 暂时禁用守护计划任务，预热服务由自动改为手动。\n② 立即回读，然后按相反顺序恢复并复核。";
            var note = "仅限本机，可能影响其他用户。会写入本地恢复记录。不创建登录项、不启动或停止服务、不结束进程、不重启。\n\n若配置冲突会停止覆盖，可能需要手动恢复。确认后请勿中断。";
            if (MessageBox.Show($"{trial.App}\n\n{action}\n\n{note}\n\n确认执行？", Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return 2;
            trial.Execute();
            MessageBox.Show("原始配置已回读确认。计划任务已启用，预热服务为自动、停止，登录项仍不存在。未保留接管状态。", Title);
            return 0;
        }
        catch (System.ComponentModel.Win32Exception e) when (!check && e.NativeErrorCode == 1223) { return 2; }
        catch (Exception ex)
        {
            if (check) return Report("blocked", ex.Message, 1);
            MessageBox.Show(ex.Message + "\n请保留恢复包并核对本机状态。", Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }
    private static int Report(string status, string detail, int code)
    {
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
        output.WriteLine(JsonSerializer.Serialize(new { status, detail })); return code;
    }
}
