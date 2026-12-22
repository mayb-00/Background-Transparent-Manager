namespace BTM.Core;

// Attribution is a user-declared test path plus an observation, not an OS assertion.
// A vanished or reused instance, an incomplete scan or a missing interval invalidates it.
public sealed class ActivationWindow(DateTimeOffset baseline, string source)
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(90);
    public string Source => source;
    public int Remaining(DateTimeOffset now) => done || now < baseline ? 0 :
        Math.Max(0, (int)Math.Ceiling((Limit - (now - baseline)).TotalSeconds));
    private DateTimeOffset? previous;
    private bool done;
    public string? Observe(StudyPoint point)
    {
        if (done) return null;
        done = true;
        var last = previous ?? baseline;
        if (point.At - baseline >= Limit) return "外部启动观察已超时，来源未知";
        if (!point.Complete || point.At <= last || point.At - last > TimeSpan.FromSeconds(20))
            return "外部启动观察中断，来源未知";
        previous = point.At;
        if (point.Processes.Length == 0) { done = false; return null; }
        if (point.Processes.Any(p => p.Source == ParentHint.Manager || p.Created <= baseline.UtcTicks || p.Created > point.At.UtcTicks) ||
            !point.Processes.Any(p => p.Role == Role.Main)) return "实例或入口有冲突，无法关联外部启动";
        return $"已观察到新主程序 · 预选「{source}」后 {(point.At - baseline).TotalSeconds:F1} 秒，仅为时间线索，实际入口未核实";
    }
}
