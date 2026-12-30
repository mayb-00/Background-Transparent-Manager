namespace BTM.Core;

// The caller has witnessed normal main-process exit. Stability describes samples only, never authorization.
public sealed class NativeDrain(DeskPin[] original)
{
    private readonly Lock gate = new();
    private HashSet<DeskPin>? remaining = Baseline(original);
    private long lastStart, lastEnd, stableSince = -1;

    private static HashSet<DeskPin> Baseline(DeskPin[] pins)
    {
        if (pins is not { Length: >= 1 and <= 60 }) throw new InvalidDataException();
        DeskPin[] copy = [.. pins];
        if (copy.Any(p => p is not { Id: > 0, Created: > 0, Parent: >= 0, Window: >= 0 } ||
            string.IsNullOrWhiteSpace(p.File) || (p.Window == 0) != (p.WindowThread == 0)) ||
            copy.DistinctBy(p => p.Id).Count() != copy.Length)
            throw new InvalidDataException();
        return copy.ToHashSet();
    }

    public bool Observe(long startMs, long endMs, DeskPin[] current)
    {
        lock (gate)
        {
            var prior = remaining ?? throw new InvalidDataException();
            remaining = null; // Only a valid, unfinished observation can continue.
            if (startMs < lastEnd || endMs < startMs || endMs >= 30000 || endMs - lastStart > 3000 ||
                current == null || current.Length > prior.Count)
                throw new InvalidDataException();

            var sample = current.ToHashSet();
            if (sample.Count != current.Length || !sample.IsSubsetOf(prior))
                throw new InvalidDataException();

            // The first scan must already have lost at least the main process.
            if (sample.Count < prior.Count) stableSince = endMs;
            if (stableSince < 0) throw new InvalidDataException();
            if (startMs - stableSince >= 5000) return true;

            remaining = sample;
            lastStart = startMs;
            lastEnd = endMs;
            return false;
        }
    }
}
