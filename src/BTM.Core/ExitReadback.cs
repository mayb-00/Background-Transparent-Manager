namespace BTM.Core;

public enum ExitResult { Waiting, Empty, Remaining, Reappeared, Changed, Unknown }

// A one-shot description of samples, never authority to act. Even Empty cannot
// rule out a restart between observations.
public sealed class ExitReadback(DeskPin[] reviewed)
{
    private readonly Lock gate = new();
    private readonly DeskPin[]? original = Snapshot(reviewed);
    private DeskPin[]? previous;
    private long lastStart, lastEnd;
    private long? emptySince;
    private ExitResult result;

    private static DeskPin[]? Snapshot(DeskPin[]? pins)
    {
        if (pins is null or { Length: > 2 }) return null;
        DeskPin[] copy = [.. pins];
        if (copy.Any(p => p is not { Id: > 0, Created: > 0, Parent: >= 0 } || p.Window < 0 ||
            (p.Window == 0) != (p.WindowThread == 0) || string.IsNullOrWhiteSpace(p.File)) ||
            copy.Length == 2 && copy[0].Id == copy[1].Id) return null;
        return copy;
    }

    public ExitResult Observe(long elapsedMs, DeskPin[]? current) => Observe(elapsedMs, elapsedMs, current);

    // Count guaranteed coverage only: each observation may have happened anywhere within its scan.
    public ExitResult Observe(long startMs, long endMs, DeskPin[]? current)
    {
        lock (gate)
        {
            // Never issue a successful endpoint twice or restart a failed review.
            if (result is ExitResult.Empty or ExitResult.Remaining) result = ExitResult.Unknown;
            if (result != ExitResult.Waiting) return result;
            if (original == null || startMs < lastEnd || endMs < startMs || endMs - lastStart > 3000 ||
                Snapshot(current) is not { } sample)
                return result = ExitResult.Unknown;

            bool changed = false;
            foreach (var pin in sample)
            {
                if ((previous ?? original).Contains(pin)) continue;
                if (original.Contains(pin) || original.Any(old =>
                    string.Equals(old.File, pin.File, StringComparison.OrdinalIgnoreCase) &&
                    (old.Id != pin.Id || old.Created != pin.Created)))
                    return result = ExitResult.Reappeared;
                changed = true;
            }
            if (changed) return result = ExitResult.Changed;

            // Only shrinking subsets reach here, so an empty interval cannot reset.
            lastStart = startMs;
            lastEnd = endMs;
            previous = sample;
            if (sample.Length == 0) emptySince ??= endMs;
            if (startMs < 10000) return ExitResult.Waiting;
            if (sample.Length != 0) return result = ExitResult.Remaining;
            if (startMs - emptySince >= 5000) return result = ExitResult.Empty;
            return ExitResult.Waiting;
        }
    }
}
