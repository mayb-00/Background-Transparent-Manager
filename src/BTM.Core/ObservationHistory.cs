namespace BTM.Core;

public enum ObservationMode { Quiet, Continuous, Guided, Following, Interval }

// One desk window owns this slot. Never retain a process identity, action ticket or live selection.
public sealed class ObservationHistory
{
    public string? Target { get; private set; }
    public string? Details { get; private set; }

    public void Record(string target, bool continuous, DateTimeOffset ended, string summary) =>
        Record(target, continuous ? ObservationMode.Continuous : ObservationMode.Quiet, ended, summary);

    public void Record(string target, ObservationMode kind, DateTimeOffset ended, string summary)
    {
        string mode = kind switch
        {
            ObservationMode.Quiet => "单次静候",
            ObservationMode.Continuous => "连续复查",
            ObservationMode.Guided => "引导退出",
            ObservationMode.Following => "用后跟随",
            ObservationMode.Interval => "间隔复查",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        if (kind == ObservationMode.Continuous)
            summary += "\n\n计数规则：原实例退出触发复查，间隔两次未见受审组件才计一轮。轮数不是清理次数。";
        Target = target;
        Details = $"{target} · {mode}\n结束时间：{ended:yyyy-MM-dd HH:mm:ss zzz}\n\n{summary}\n\n" +
            "这是本窗口的只读历史，不是当前状态。未执行清理，不能据此结束进程。";
    }

    public static string Result(string state, int? count) => state switch
    {
        "twice-empty" when count == 0 => "间隔两次未见受审组件。",
        "reappeared" when count is > 0 => "一次未见组件后又观察到实例，未继续跟随。",
        "window-gone-group-present" when count is > 0 => "两次未见主窗，原组仍在。请核对任务和托盘。",
        "remaining" when count is > 0 => $"间隔复查时仍有 {count} 个原实例，任务未核实。",
        "empty-sample" when count == 0 => "一次未见组件，可再间隔复查。",
        "same-sample" when count is > 0 => "本次样本与原组一致。",
        "subset-sample" when count is > 0 => $"本次样本仍有 {count} 个原实例。",
        _ => "实例、窗口或采样未能确认，已停止观察。"
    };
}
