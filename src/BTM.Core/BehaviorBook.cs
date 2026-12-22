namespace BTM.Core;

// Aggregates only. Neither a rule nor evidence of intent, and never consulted by the launcher.
public sealed record BehaviorFacts(int Empty = 0, int Background = 0, int Returns = 0, int LoginChanges = 0, int Gaps = 0)
{
    private const int Limit = 1000000;
    public bool Valid => new[] { Empty, Background, Returns, LoginChanges, Gaps }.All(n => n is >= 0 and <= Limit);
    public BehaviorFacts Plus(BehaviorFacts other)
    {
        if (!Valid || !other.Valid) throw new InvalidDataException();
        return new(Math.Min(Limit, Empty + other.Empty), Math.Min(Limit, Background + other.Background),
            Math.Min(Limit, Returns + other.Returns), Math.Min(Limit, LoginChanges + other.LoginChanges), Math.Min(Limit, Gaps + other.Gaps));
    }
    public string Summary => $"归零 {Empty} 次   ·   留后台 {Background} 次   ·   后台再现 {Returns} 次   ·   启动项变化 {LoginChanges} 次   ·   缺测 {Gaps} 次";
    public string Advice(bool changed, bool shared) => (changed, shared) switch
    {
        (true, _) => "版本未知或已变化，需复核知识卡。",
        (_, true) => "可能共享组件或服务，先核对依赖。",
        _ when LoginChanges > 0 => "启动项数量有变化，请核对配置来源。",
        _ when Returns > 0 => "空闲后又见后台组件，建议核对启动来源。",
        _ when Background > 0 && Empty > 0 => "退出后表现不一致，建议按组件分别确认。",
        _ when Background > 0 => "观察到仅剩后台的情况，请核对组件用途。",
        _ when Empty >= 2 => "多次未见残留，优先观察，无需主动干预。",
        _ => "样本不足，建议继续只读观察。"
    };
}

// An outcome needs a live main, then two consistent non-main samples at least five
// seconds apart. The episode is abandoned across gaps, version changes or tray use.
public sealed class BehaviorBook
{
    private StudyPoint? last, candidate;
    private bool active, seen;
    private string? version;
    public BehaviorFacts Facts { get; private set; } = new();
    public void BreakContinuity() { last = candidate = null; active = seen = false; }
    public void Reset() { version = null; BreakContinuity(); Facts = new(); }
    public void Add(StudyPoint point)
    {
        if (last != null && point.At <= last.At) return;
        var prior = last;
        last = point;
        if (!point.Complete || string.IsNullOrWhiteSpace(point.Version) || point.Version == "未知")
        {
            active = seen = false; candidate = last = null;
            Facts = Facts.Plus(new(Gaps: 1));
            return;
        }
        if (version != null && version != point.Version)
        {
            Reset(); last = point; prior = null;
        }
        version = point.Version;
        if (prior != null && point.At - prior.At > TimeSpan.FromSeconds(20))
        {
            active = seen = false; candidate = null; prior = null;
            Facts = Facts.Plus(new(Gaps: 1));
        }
        if (prior?.Enabled is int before && point.Enabled is int after && before != after)
            Facts = Facts.Plus(new(LoginChanges: 1));
        if (seen && prior?.State == RuntimeState.Absent && point.State == RuntimeState.Background)
            Facts = Facts.Plus(new(Returns: 1));
        seen |= point.Processes.Length != 0;
        if (point.State is RuntimeState.Visible or RuntimeState.MainHidden or RuntimeState.Tray)
        {
            active = point.State != RuntimeState.Tray;
            candidate = null;
        }
        else if (active)
        {
            if (candidate == null || candidate.State != point.State || candidate.Processes.Length != point.Processes.Length ||
                !candidate.Processes.All(a => point.Processes.Any(b => a.Id == b.Id && a.Created == b.Created))) candidate = point;
            else if (point.At - candidate.At >= TimeSpan.FromSeconds(5))
            {
                Facts = Facts.Plus(point.State == RuntimeState.Absent ? new(Empty: 1) : new(Background: 1));
                active = false; candidate = null;
            }
        }
    }
}
