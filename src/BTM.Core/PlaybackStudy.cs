namespace BTM.Core;

// Finite, normal-speed media. Trusted host rotates Item on reload, seek or rate changes.
public sealed record MediaPoint(Guid Session, Guid Item, long Ms, long PositionMs, long DurationMs,
    bool Paused, bool Ended, bool Started);

public static class PlaybackStudy
{
    public static TaskFact Observe(MediaPoint before, MediaPoint after)
    {
        TaskFact Result(TaskSignal signal) => new(before.Session, TaskDomain.Playback, signal,
            SignalSource.MediaClock, before.Ms);
        if (before.Session == Guid.Empty || before.Item == Guid.Empty || before.Session != after.Session ||
            before.Item != after.Item || before.DurationMs != after.DurationMs || before.DurationMs <= 0 ||
            before.Ms < 0 || after.Ms < before.Ms || after.Ms - before.Ms is < 100 or >= ActivityReview.MaxAgeMs ||
            before.PositionMs < 0 || after.PositionMs < before.PositionMs || after.PositionMs > after.DurationMs ||
            before.Ended != after.Ended || before.Paused != after.Paused || !before.Started || !after.Started)
            return Result(TaskSignal.Unknown);
        var advance = after.PositionMs - before.PositionMs;
        if (after.Ended)
            return Result(after.Paused && advance == 0 && after.PositionMs == after.DurationMs
                ? TaskSignal.Finishing : TaskSignal.Unknown);
        if (after.PositionMs == after.DurationMs) return Result(TaskSignal.Unknown);
        if (after.Paused) return Result(advance == 0 ? TaskSignal.Paused : TaskSignal.Unknown);
        return Result(advance >= 100 && Math.Abs(advance - (after.Ms - before.Ms)) <= 100 ? TaskSignal.Active : TaskSignal.Unknown);
    }
}
