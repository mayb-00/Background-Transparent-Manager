namespace BTM.Core;

// Coverage of completed shared snapshots, not evidence of continuous presence or absence.
public sealed class ScanWindow
{
    private long? first, last, gap;
    public int Count { get; private set; }

    public void Sample(long ms)
    {
        if (ms < 0 || ms < last) throw new ArgumentOutOfRangeException(nameof(ms));
        first ??= ms;
        if (last.HasValue) gap = Math.Max(gap ?? 0, ms - last.Value);
        last = ms;
        Count++;
    }

    public sealed record Summary(long RequestedMs, long ElapsedMs, int Completed, long? FirstDelayMs,
        long? SpanMs, long? LongestGapMs, long? TailMs, bool ReachedDuration);

    public Summary Measure(long requested, long elapsed)
    {
        if (requested <= 0 || elapsed < 0 || elapsed < last) throw new InvalidDataException();
        return new(requested, elapsed, Count, first, last - first, gap, elapsed - last, elapsed >= requested);
    }
}
