using System.Security.Principal;
using System.Text.Json;
using BTM.Core;
using Microsoft.Win32;

namespace BTM.App;

// The public build and external scan profiles grant no write capabilities.
internal sealed record LabProfile(string Sid, string Version, Rule Rule, SessionRule Session)
{
    private static readonly Lazy<LabProfile?> Embedded = new(Read);
    public static LabProfile? Current => Embedded.Value;
    public bool IsLab
    {
        get
        {
            using var user = WindowsIdentity.GetCurrent();
            using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            return user.User?.Value == Sid && (bios?.GetValue("SystemProductName") as string) == "VirtualBox";
        }
    }
    internal string? LaunchId { get; private init; }
    internal string LaunchScope => Sid + "." + Rule.UninstallKey.ToUpperInvariant();
    internal HostScope? Host { get; private set; }
    internal bool CanManage => Host != null || IsLab;
    public bool Eligible(AppSnapshot scan) => Host?.Authorized(scan) ?? LabEligible(scan);
    private bool LabEligible(AppSnapshot scan) => IsLab && scan.Install.Version == Version && scan.Install.State == Installation.Verified &&
        new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }.Any(folder =>
            string.Equals(Path.Combine(Environment.GetFolderPath(folder), Rule.DefaultFolder), scan.Install.Root, StringComparison.OrdinalIgnoreCase));
    private static LabProfile? Read()
    {
        using var stream = typeof(LabProfile).Assembly.GetManifestResourceStream("BTM.LabProfile.json");
        if (stream == null) return null;
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;
        var rule = Rule.Parse(root.GetProperty("rule").GetRawText());
        var version = System.Version.Parse(root.GetProperty("version").GetString()!).ToString();
        var sid = new SecurityIdentifier(root.GetProperty("sid").GetString()!).Value;
        if (rule.Services.Count(s => s.Hosted) != 1 || rule.Run.Target != rule.Main) throw new InvalidDataException("实验配置未核准");
        var session = root.GetProperty("session").Deserialize<SessionRule>(new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true
        }) ?? throw new InvalidDataException("缺少会话规则");
        session.Validate(rule);
        string? launchId = null;
        if (root.TryGetProperty("launchId", out var id))
        {
            launchId = id.GetString();
            if (!LaunchRequest.IsAppId(launchId)) throw new InvalidDataException("无效的受管启动应用 ID");
        }
        var profile = new LabProfile(sid, version, rule, session) { LaunchId = launchId };
#if HOST_DEMO
        profile.Host = new HostScope(profile);
#endif
        return profile;
    }
}

internal sealed class MachineJournal : IJournal
{
    private const string Key = @"SOFTWARE\BTM\M2";
    private const string Value = "StartupTransaction";
    private static readonly JsonSerializerOptions Options = new() { RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true };
    public Backup? Load() => Load(out _);
    internal Backup? Load(out string? digest)
    {
        digest = null;
        using var key = Registry.LocalMachine.OpenSubKey(Key);
        var raw = key?.GetValue(Value);
        if (raw is null) return null;
        if (raw is not byte[] bytes || bytes.Length > 65536) throw new InvalidDataException("备份格式错误");
        digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        var b = JsonSerializer.Deserialize<Backup>(bytes, Options) ?? throw new InvalidDataException();
        if (!Enum.IsDefined(b.Phase) || b.Released is < 0 or > 7 || b.Plan.Changes.Length is < 1 or > 3 || b.Attempted < 0 || b.Attempted > b.Plan.Changes.Length ||
           b.Plan.Changes.Any(c => c == null || !Enum.IsDefined(c.Slot) || c.Before.Fingerprint != c.After.Fingerprint) ||
           b.Plan.Changes.DistinctBy(c => c.Slot).Count() != b.Plan.Changes.Length) throw new InvalidDataException("备份损坏，停止操作");
        return b;
    }
    public void Save(Backup b)
    {
        using var key = Registry.LocalMachine.CreateSubKey(Key, true);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(b, Options);
        if (bytes.Length > 65536) throw new InvalidDataException("备份过大");
        key.SetValue(Value, bytes, RegistryValueKind.Binary);
        key.Flush();
        if (key.GetValue(Value) is not byte[] check || !bytes.SequenceEqual(check)) throw new IOException("备份回读失败");
    }
}
