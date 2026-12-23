using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BTM.Core;

// Local knowledge describes observations, never actions, arguments or executable commands.
public sealed record StudyRule(int Schema, string Name, string Folder, string Publisher, string Version,
    ProgramRule[] Components, string[] Services)
{
    public string Main => Components.Single(c => c.Role == Role.Main).File;
    public string Key => (Folder + "\\" + Main).ToUpperInvariant();
    private static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true, AllowDuplicateProperties = false, IgnoreReadOnlyProperties = true,
        WriteIndented = true, Converters = { new JsonStringEnumConverter<Role>(allowIntegerValues: false) }
    };
    public byte[] Encode() { Validate(); return JsonSerializer.SerializeToUtf8Bytes(this, Options); }
    public static StudyRule Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 2 or > 65536) throw new InvalidDataException();
        if (bytes.StartsWith(System.Text.Encoding.UTF8.Preamble)) bytes = bytes[3..];
        using var doc = JsonDocument.Parse(bytes.ToArray());
        Rule.CheckKeys(doc.RootElement);
        var data = doc.Deserialize<StudyRule>(Options) ?? throw new InvalidDataException();
        data.Validate();
        return data;
    }
    public void Validate()
    {
        static bool Text(string? s) => s is { Length: > 0 and <= 120 } && !string.IsNullOrWhiteSpace(s) &&
            s.All(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format);
        static bool PathPart(string? part) => Text(part) && Regex.IsMatch(part!, @"\A[\w-][\w .()+-]*\z") &&
            !part!.EndsWith('.') && !part.EndsWith(' ') && !Regex.IsMatch(part, @"^(CON|PRN|AUX|NUL|COM\d|LPT\d)(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static bool Relative(string? path) => path is { Length: > 0 and < 240 } && path.Split('\\').All(PathPart);
        if (Schema != 1 || !Text(Name) || !Text(Publisher) || !Text(Version) || !Relative(Folder) ||
            Components.Length is 0 or > 32 || Components.Any(c => c == null || !Relative(c.File) || !c.File.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                !Enum.IsDefined(c.Role) || !Text(c.Label)) || Components.Count(c => c.Role == Role.Main) != 1 ||
            Components.DistinctBy(c => c.File, StringComparer.OrdinalIgnoreCase).Count() != Components.Length ||
            Services.Length > 16 || Services.Any(s => !PathPart(s)) || Services.Distinct(StringComparer.OrdinalIgnoreCase).Count() != Services.Length)
            throw new InvalidDataException("只读知识卡无效。");
    }
    public string[] Diff(StudyRule next)
    {
        var changes = new List<string>();
        if (Key != next.Key || Publisher != next.Publisher) changes.Add("安装身份");
        if (Version != next.Version) changes.Add("版本");
        if (!Components.SequenceEqual(next.Components)) changes.Add("进程角色");
        if (!Services.SequenceEqual(next.Services)) changes.Add("服务依赖");
        if (Name != next.Name) changes.Add("显示名");
        return [.. changes];
    }
    public bool Conflicts(Rule host, SessionRule session, string version)
    {
        if (Key.Equals(host.DefaultFolder + "\\" + host.Main, StringComparison.OrdinalIgnoreCase)) return false;
        var residuals = session.Residuals.Select(r => host.DefaultFolder + "\\" + r.File.Replace("{version}", version));
        return Components.Select(p => Folder + "\\" + p.File).Intersect(residuals, StringComparer.OrdinalIgnoreCase).Any();
    }
    public bool Shares(StudyRule other) => Services.Intersect(other.Services, StringComparer.OrdinalIgnoreCase).Any() ||
        Components.Select(c => Folder + "\\" + c.File).Intersect(other.Components.Select(c => other.Folder + "\\" + c.File), StringComparer.OrdinalIgnoreCase).Any();
}

public enum ParentHint { Unknown, Shell, Manager }
public sealed record ObservedProcess(int Id, long Created, int Parent, Role Role, string Label, long PrivateBytes, long CpuTicks, bool Visible,
    ParentHint Source = ParentHint.Unknown)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IoTotals? Io { get; init; }
}
public enum RuntimeState { Uncertain, Absent, Visible, MainHidden, Tray, Background }
public sealed record StudyPoint(DateTimeOffset At, ObservedProcess[] Processes, bool Complete, int? Enabled, string? Version)
{
    public ComponentSignal[] ComponentSignals { get; init; } = [];
    public RuntimeState State => !Complete ? RuntimeState.Uncertain : Processes.Any(p => p.Role == Role.Main && p.Visible) ? RuntimeState.Visible :
        Processes.Any(p => p.Role == Role.Main) ? RuntimeState.MainHidden : Processes.Any(p => p.Role == Role.Tray) ? RuntimeState.Tray :
        Processes.Length > 0 ? RuntimeState.Background : RuntimeState.Absent;
    public long? Bytes => Complete ? Processes.Sum(p => p.PrivateBytes) : null;
    public long? BackgroundBytes => Complete ? Processes.Where(p => p.Role == Role.Background).Sum(p => p.PrivateBytes) : null;
    public string[] Graph() => Processes.Select(p =>
    {
        var parent = Processes.FirstOrDefault(q => q.Id == p.Parent && q.Created < p.Created);
        string from = parent?.Label ?? (p.Source switch
        {
            ParentHint.Manager => "当前版本管家", ParentHint.Shell => "Windows 外壳", _ => "来源未核实"
        });
        string role = p.Role switch { Role.Main => "主程序", Role.Tray => "托盘", _ => "后台" };
        return $"{from} → {p.Label} · {role} · {p.PrivateBytes / 1048576d:F1} MiB";
    }).ToArray();
}

// Bound the timeline; unknown gaps never increase uptime or imply a restart.
public sealed record UsageSample(DateTimeOffset At, long? Bytes, long? Background);
public sealed class StudySeries
{
    public string? ExpectedVersion { get; init; }
    public BehaviorBook Behavior { get; } = new();
    public ObservationRun Run { get; } = new();
    public WorkReview Work { get; } = new();
    private readonly Queue<string> events = new();
    private readonly Queue<UsageSample> memory = new();
    public IReadOnlyCollection<UsageSample> Samples => memory;
    public IReadOnlyCollection<string> Events => events;
    public StudyPoint? Last { get; private set; }
    public int Starts { get; private set; }
    public int Returns { get; private set; }
    public TimeSpan Background { get; private set; }
    public double? Cpu { get; private set; }
    public double? BackgroundCpu { get; private set; }
    public long? BaselineBackground { get; private set; }
    public long? Baseline { get; private set; }
    public long? Difference => Last?.Bytes - Baseline;
    private bool seen;
    public void Note(DateTimeOffset time, string message)
    {
        if (events.Count >= 200) events.Dequeue();
        events.Enqueue($"{time.LocalDateTime:MM-dd HH:mm:ss}  {message}");
    }
    public void Mark()
    {
        if (Last?.Bytes is not long bytes) throw new InvalidOperationException("没有完整样本。");
        Baseline = bytes;
        BaselineBackground = Last.BackgroundBytes;
        Note(Last.At, "设为对照基线");
    }
    private bool disconnected;
    public void BreakContinuity()
    {
        disconnected = true;
        seen = false;
        Run.Interrupt();
        Work.Break();
        Behavior.BreakContinuity();
        Cpu = BackgroundCpu = null;
    }
    public void Add(StudyPoint next)
    {
        var prior = disconnected ? null : Last;
        if (prior != null && next.At <= prior.At) { BreakContinuity(); return; }
        disconnected = false;
        Last = next;
        bool mismatch = ExpectedVersion != null && (next.Version != ExpectedVersion || next.Version == "未知");
        bool gap = prior != null && (next.At - prior.At).TotalSeconds > 20;
        if (mismatch || gap) Run.Interrupt(); else Run.Add(next);
        if (Run.Phase == RunPhase.Interrupted) Work.Break(); else Work.Add(next);
        if (mismatch) Behavior.BreakContinuity(); else Behavior.Add(next);
        if (memory.Count >= 45) memory.Dequeue();
        memory.Enqueue(new(next.At, next.Bytes, next.BackgroundBytes));
        Cpu = BackgroundCpu = null;
        if (prior?.State != next.State) Note(next.At, next.State switch
        {
            RuntimeState.Absent => "未见登记进程", RuntimeState.Visible => "发现主窗口", RuntimeState.MainHidden => "主程序无可见主窗",
            RuntimeState.Background => "仅后台角色", RuntimeState.Tray => "托盘角色仍在", _ => "采样不完整"
        });
        if (mismatch)
        {
            if (prior?.Version != next.Version) Note(next.At, "与登记版本不符，暂停本轮行为推断");
            seen = false;
            return;
        }
        if (prior?.Enabled is int before && next.Enabled is int after && before != after && !gap && prior.Version == next.Version)
            Note(next.At, after > before ? "自启入口增加，需复核来源" : "自启入口减少");
        if (prior?.Version != null && next.Version != null && prior.Version != next.Version) Note(next.At, "应用版本变化");
        if (next.Complete && prior is { Complete: true } && next.At - prior.At <= TimeSpan.FromSeconds(20) && prior.Version == next.Version)
        {
            var elapsed = next.At - prior.At;
            var old = prior.Processes.ToDictionary(p => (p.Id, p.Created));
            bool same = old.Count == next.Processes.Length && next.Processes.All(p => old.ContainsKey((p.Id, p.Created)));
            if (same)
            {
                if (next.State == RuntimeState.Background && prior.State == next.State) Background += elapsed;
                if (next.Processes.All(p => p.CpuTicks >= old[(p.Id, p.Created)].CpuTicks))
                {
                    double Usage(IEnumerable<ObservedProcess> values) => 100d * values.Sum(p => p.CpuTicks - old[(p.Id, p.Created)].CpuTicks) / elapsed.Ticks / Environment.ProcessorCount;
                    Cpu = Usage(next.Processes);
                    BackgroundCpu = Usage(next.Processes.Where(p => p.Role == Role.Background));
                }
            }
            if (next.Processes.Any(p => p.Role == Role.Main) && !next.Processes.Any(p => p.Role == Role.Main && old.ContainsKey((p.Id, p.Created))))
            {
                Starts++;
                string source = next.Processes.Any(p => p.Role == Role.Main && p.Source == ParentHint.Manager) ? " · 管家父进程" :
                    next.Processes.Any(p => p.Role == Role.Main && p.Source == ParentHint.Shell) ? " · 外壳父进程，入口未确定" : "";
                Note(next.At, (prior.Processes.Any(p => p.Role == Role.Main) ? "主实例更换，可能重启" : "观察到主程序出现") + source);
            }
            if (seen && prior.State == RuntimeState.Absent && next.Processes.Length > 0)
            {
                Returns++;
                Note(next.At, "组件再次出现，不能据此断定自启");
            }
        }
        else if (prior != null) seen = false;
        seen |= next.Complete && next.Processes.Length > 0;
    }
}
