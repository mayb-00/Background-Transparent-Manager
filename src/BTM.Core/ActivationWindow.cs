namespace BTM.Core;

// Attribution is a user-declared test path plus an observation, not an OS assertion.
// A vanished or reused instance, an incomplete scan or a missing interval invalidates it.
public sealed class ActivationWindow(DateTimeOffset baseline, string source)
{
    private DateTimeOffset? previous;
    private bool done;
    public string? Observe(StudyPoint point)
    {
        if (done) return null;
        done = true;
        var last = previous ?? baseline;
        if (!point.Complete || point.At <= last || point.At - last > TimeSpan.FromSeconds(20) ||
            point.At - baseline > TimeSpan.FromSeconds(90)) return "外部启动观察中断或超时，来源未知";
        previous = point.At;
        if (point.Processes.Length == 0) { done = false; return null; }
        if (point.Processes.Any(p => p.Source == ParentHint.Manager || p.Created <= baseline.UtcTicks || p.Created > point.At.UtcTicks) ||
            !point.Processes.Any(p => p.Role == Role.Main)) return "实例或入口有冲突，无法关联外部启动";
        return $"用户指定「{source}」后 {(point.At - baseline).TotalSeconds:F1} 秒内观察到新主程序，仅为时间线索";
    }
}
