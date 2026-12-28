namespace BTM.Core;

public sealed record MediaPair(MediaPoint Before, MediaPoint After);

// One pair per current item, never a cache. The host takes a fresh roster at decision time.
public static class PlaybackGroup
{
    public static ActivityReview Review(Guid session, long now, Guid[] roster, MediaPair[] pairs)
    {
        if (session == Guid.Empty || now < 0 || roster is not { Length: > 0 and <= 32 } ||
            roster.Contains(Guid.Empty) || pairs is not { Length: <= 32 })
            return new(ActivityState.Unknown, "scope");
        if (roster.Distinct().Count() != roster.Length) return new(ActivityState.Conflict, "binding");
        var seen = new HashSet<Guid>();
        var signals = new HashSet<TaskSignal>();
        foreach (var pair in pairs)
        {
            if (pair?.Before is not { } a || pair.After is not { } b || a.Session != session || b.Session != session ||
                a.Item != b.Item || !roster.Contains(a.Item) || !seen.Add(a.Item) || a.Ms < 0 || b.Ms < a.Ms || b.Ms > now)
                return new(ActivityState.Conflict, "binding");
            signals.Add(now - a.Ms >= ActivityReview.MaxAgeMs ? TaskSignal.Unknown : PlaybackStudy.Observe(a, b).Signal);
        }
        if (signals.Contains(TaskSignal.Active)) return new(ActivityState.Active, "playing");
        if (signals.Contains(TaskSignal.Paused)) return new(ActivityState.BackgroundRequired, "paused");
        if (seen.Count != roster.Length || !signals.SetEquals([TaskSignal.Finishing])) return new(ActivityState.Unknown, "coverage");
        return new(ActivityState.Settling, "finishing");
    }
}
