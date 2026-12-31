namespace BTM.Core;

/// <summary>每条观察流使用一个实例。仅解释采样，不推断归属或发出动作。</summary>
public sealed class LifeTrack
{
    private const long GraceMs = 5_000, ShortMs = 3_000, GapMs = 20_000, RepeatMs = 30_000;
    private readonly record struct Arrival(long At, long Frame, bool Joined);
    private readonly Dictionary<string, Arrival> live = new(StringComparer.Ordinal);
    private readonly Queue<long> starts = new();
    private long last, frame;
    private long? emptySince;

    private void Reset()
    {
        live.Clear();
        starts.Clear();
        frame = 0;
        emptySince = null;
    }

    public string Observe(long nowMs, string[]? identities, int visible, bool paused)
    {
        if (paused || identities is null || nowMs < 0 || visible < 0 ||
            identities.Any(id => id is null) || identities.Length == 0 && visible != 0)
        {
            Reset();
            return paused ? "已暂停，清除观察历史。" : "采样未知，清除观察历史。";
        }

        bool interrupted = frame != 0 && (nowMs < last || nowMs - last > GapMs);
        if (interrupted) Reset();
        last = nowMs;
        frame++;
        var current = new HashSet<string>(identities, StringComparer.Ordinal);
        if (current.Count == 0)
        {
            if (live.Count != 0) emptySince = nowMs;
            live.Clear();
            if (emptySince is not long since)
                return interrupted ? "采样中断后重新观察，未见实例。" : "未见实例。";
            return nowMs - since < GraceMs ? "暂未见实例，退出宽限中。" : "连续采样未见匹配实例，任务是否结束仍未知。";
        }

        // Only a continuously surviving, strictly earlier cohort can witness a possible handoff.
        var removed = live.Keys.Where(id => !current.Contains(id)).ToArray();
        long oldest = live.Where(p => current.Contains(p.Key)).Select(p => p.Value.Frame).DefaultIfEmpty(frame).Min();
        bool handoff = removed.Any(id => live[id] is { Joined: true } a &&
            oldest < a.Frame && nowMs - a.At <= ShortMs);
        foreach (var id in removed) live.Remove(id);

        bool joined = live.Count != 0;
        bool restart = emptySince.HasValue || !joined && removed.Length != 0;
        emptySince = null;
        int survivors = live.Count;
        foreach (var id in current) live.TryAdd(id, new(nowMs, frame, joined));
        bool added = live.Count > survivors;

        string reason = frame == 1 ? (interrupted ? "采样中断后重新观察，" : "") + "先存实例" :
            restart ? "可能再次启动，保护新一轮实例" :
            added && !joined ? "首次出现" : added ? "新增实例，旧实例仍在" :
            removed.Length != 0 ? "部分实例消失，仍有实例运行" : "实例仍在运行";
        if (handoff) reason += "；短命实例可能转交给旧实例";
        if (visible == 0) reason += "；窗口可能隐藏，不能判定退出";
        else reason += $"；可见窗口 {visible} 个";

        // Count arrival frames, not instances or repeated samples. Keep only the last three.
        if (added && frame != 1)
        {
            starts.Enqueue(nowMs);
            if (starts.Count > 3) starts.Dequeue();
            if (starts.Count == 3 && nowMs - starts.Peek() <= RepeatMs)
                reason += "；短时多次新增实例（可能是辅助组件），仅提示限流，不执行操作";
        }
        return reason + "。";
    }
}
