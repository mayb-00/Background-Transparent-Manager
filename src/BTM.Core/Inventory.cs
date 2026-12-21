namespace BTM.Core;

public enum Installation { Verified, NotFound, Uncertain }
public enum Startup { Enabled, Disabled, Manual, Missing, Unknown, Mismatch }
public enum Activity { NotInstalled, NotObserved, Main, Tray, Background, Uncertain }
public sealed record Identity(Installation State, string? Root, string? Version, string Note);
public sealed record Entry(string Kind, string Name, string Label, Startup Status, string Details,
    bool? Running = null);
public sealed record Instance(int Pid, string File, Role Role, string Label, string Path);

public sealed record AppSnapshot(DateTimeOffset Time, string Name, Identity Install, bool Tested,
    Entry[] Entries, Instance[] Processes, string[] Warnings, bool Example = false)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool UpdateEvidence { get; init; }
    public int Enabled => Entries.Count(e => e.Status == Startup.Enabled);
    public int Uncertain => Entries.Count(e => e.Status is Startup.Unknown or Startup.Mismatch);
    public int ServicesRunning => Entries.Count(e => e.Running == true);
    public Activity Activity => Processes.Any(p => p.Role == Role.Main) ? Activity.Main
        : Processes.Any(p => p.Role == Role.Tray) ? Activity.Tray
        : Processes.Length + ServicesRunning > 0 ? Activity.Background
        : Install.State == Installation.Uncertain || Warnings.Length > 0 || Uncertain > 0 ? Activity.Uncertain
        : Install.State == Installation.NotFound ? Activity.NotInstalled : Activity.NotObserved;

    public string Heading => Activity switch
    {
        Activity.Main => "主程序正在运行",
        Activity.Tray => "托盘组件正在运行",
        Activity.Background => "仅发现后台组件",
        Activity.NotInstalled => "未发现安装",
        Activity.Uncertain => "当前状态未完全确认",
        _ => "未发现运行组件"
    };
    public string Summary => Activity switch
    {
        Activity.NotInstalled => "在已知安装位置和卸载记录中未找到应用。",
        Activity.Main => "主程序也可能用于预热，不能据此判断是否正在使用。",
        Activity.Tray => "托盘仍在运行，关闭窗口不一定等于退出应用。",
        Activity.Uncertain => "部分信息无法核验，请查看下方记录。",
        Activity.Background when Warnings.Length > 0 || Uncertain > 0 => "确认有后台组件运行。部分信息不完整，请查看核验提示。",
        Activity.Background => "未发现主程序或托盘，仍有进程或服务在运行。",
        _ when Enabled > 0 => "此刻没有发现运行组件，但仍有自动启动入口。",
        _ => "仅检查规则收录的入口和组件。"
    };
}

public static class Attribution
{
    // Never use a command-line substring, a bare filename or a common path prefix as ownership.
    public static bool Matches(string actual, string expected, Func<string, bool> verify) =>
        !string.IsNullOrWhiteSpace(expected) && string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase) && verify(expected);

    public static bool RunCommand(string command, string path, string args)
    {
        var text = command.Trim();
        if (string.IsNullOrWhiteSpace(path)) return false;
        var head = text.StartsWith('"') ? $"\"{path}\"" : path;
        return text.StartsWith(head, StringComparison.OrdinalIgnoreCase)
            && (text.Length == head.Length || char.IsWhiteSpace(text[head.Length]))
            && text[head.Length..].Trim() == args;
    }

    public static Startup RunApproval(byte[]? data) => data is null ? Startup.Enabled :
        data.Length != 12 ? Startup.Unknown : BitConverter.ToUInt32(data) switch
        {
            2 => Startup.Enabled,
            3 => Startup.Disabled,
            _ => Startup.Unknown
        };

    public static Startup ServiceMode(int start) => start switch
    {
        2 => Startup.Enabled,
        3 => Startup.Manual,
        4 => Startup.Disabled,
        _ => Startup.Unknown
    };
}
