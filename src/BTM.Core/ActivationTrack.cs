namespace BTM.Core;

// Read-only scheduling hints. An observation never admits a launch or grants ownership.
public enum ActivationChange { None, Idle, Existing, Appeared, WithBackground, Reopened, Replaced, MainGone, Interrupted }
public enum WakeReason { None, NameHint, InstanceExit }
public sealed class ActivationTrack(string version)
{
    private StudyPoint? previous;
    private TimeSpan last, until, retry;
    private bool seen, closed;
    public ActivationChange Change { get; private set; }
    public TimeSpan? SampleDelay { get; private set; }
    public int Requests { get; private set; }
    public int? AnchorId { get; private set; }
    public bool Armed(TimeSpan now) => !closed && previous != null && AnchorId == null &&
        !previous.Processes.Any(IsMain) && now >= last && now < until && Requests < 12;
    public bool Waiting(TimeSpan now) => Armed(now) && now >= retry;
    private static bool IsMain(ObservedProcess p) => p.Role == Role.Main;
    private static bool Same(ObservedProcess a, ObservedProcess b) => a.Id == b.Id && a.Created == b.Created;
    public void Stop()
    {
        closed = true; previous = null; AnchorId = null; SampleDelay = null;
        Change = ActivationChange.Interrupted;
    }
    public WakeReason Request(TimeSpan now, bool nameHint, bool exited)
    {
        if (closed || previous == null || now < last || Requests >= 12 || now - last > TimeSpan.FromSeconds(20)) return WakeReason.None;
        var reason = exited && AnchorId.HasValue ? WakeReason.InstanceExit : nameHint && Waiting(now) ? WakeReason.NameHint : WakeReason.None;
        if (reason != WakeReason.None) Requests++;
        if (reason == WakeReason.NameHint) retry = now + TimeSpan.FromSeconds(1);
        return reason;
    }
    public ActivationChange Observe(StudyPoint point, TimeSpan now)
    {
        SampleDelay = null;
        if (closed || now < TimeSpan.Zero || !point.Complete || point.Version != version || string.IsNullOrWhiteSpace(version) || version == "未知" ||
            previous != null && (now < last || now - last > TimeSpan.FromSeconds(20) || point.At <= previous.At ||
                point.At - previous.At > TimeSpan.FromSeconds(20) || Math.Abs(((point.At - previous.At) - (now - last)).TotalSeconds) > 2) ||
            point.Processes.Any(p => p.Id <= 0 || p.Created <= 0 || p.Created > point.At.UtcTicks || !Enum.IsDefined(p.Role)) ||
            point.Processes.DistinctBy(p => p.Id).Count() != point.Processes.Length)
        { Stop(); return Change; }
        var before = previous;
        var mains = point.Processes.Where(IsMain).ToArray();
        var older = before?.Processes.Where(IsMain).ToArray() ?? [];
        last = now; previous = point;
        // Choose only an unambiguous root. Missing parent evidence can disable acceleration, never validation.
        var roots = mains.Where(p => !mains.Any(m => m.Id == p.Parent && m.Created < p.Created)).ToArray();
        AnchorId = roots.Length == 1 ? roots[0].Id : null;
        if (mains.Length == 0)
        {
            if (before == null || older.Length != 0) until = now + TimeSpan.FromSeconds(seen ? 10 : 90);
            return Change = before == null ? ActivationChange.Idle : older.Length != 0 ? ActivationChange.MainGone : ActivationChange.None;
        }
        retry = TimeSpan.Zero; // A real match must not throttle a later, separate re-open.
        if (older.Length != 0 && mains.Any(p => older.Any(q => Same(p, q)))) return Change = ActivationChange.None;
        bool returning = seen;
        seen = true;
        if (before == null) return Change = ActivationChange.Existing;
        if (mains.Any(p => p.Created <= before.At.UtcTicks)) { Stop(); return Change; }
        SampleDelay = point.At - new DateTimeOffset(mains.Min(p => p.Created), TimeSpan.Zero);
        return Change = older.Length != 0 ? ActivationChange.Replaced : returning ? ActivationChange.Reopened :
            before.Processes.Length > 0 ? ActivationChange.WithBackground : ActivationChange.Appeared;
    }
}
