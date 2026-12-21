namespace BTM.Core;

public enum Departure { Unknown, Paired, Configured, Abnormal, Restart, Updating, Declared }

// A live, single-use declaration by the user. No disk representation, PID lookup or authority of its own.
public sealed class ExitIntent(TimeProvider? clock = null)
{
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly object gate = new();
    private PreservedInstance[]? preview;
    private Task? firstExit;
    private Instance[]? selection;
    private long stamp;
    private DateTimeOffset approved;
    private bool closed;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    public static Departure Classify(int main, int tray, TimeSpan delta, int? configured, bool reopened, bool updating)
    {
        if (updating) return Departure.Updating;
        if (reopened) return Departure.Restart;
        if (!SessionPolicy.MayAsk(configured, main, tray, delta))
            return main < 0 || tray < 0 ? Departure.Abnormal : Departure.Unknown;
        return main == 0 && tray == 0 ? Departure.Paired : Departure.Configured;
    }

    public void Offer(PreservedInstance[] items, Task first)
    {
        lock (gate)
        {
            if (closed || preview != null || first.IsCompleted || !PreservedStart.MatchesPreview(items, items)) return;
            preview = [.. items];
            firstExit = first;
        }
    }
    public Instance[] Preview()
    {
        lock (gate) return !closed && firstExit is { IsCompleted: false } && preview != null
            ? preview.Select(i => i.Instance).ToArray() : [];
    }
    public bool Approve(Instance[] chosen)
    {
        lock (gate)
        {
            var allowed = Preview();
            if (chosen.Length == 0 || chosen.Distinct().Count() != chosen.Length || !chosen.All(allowed.Contains)) return false;
            approved = time.GetUtcNow();
            stamp = time.GetTimestamp();
            selection = [.. chosen];
            return true;
        }
    }
    public void Revoke() { lock (gate) { closed = true; selection = null; preview = null; } }
    public Instance[] Consume(PreservedInstance[] live, DateTimeOffset earliestExit, Departure reason)
    {
        lock (gate)
        {
            var chosen = selection;
            var expected = preview;
            Revoke();
            if (chosen == null || expected == null || firstExit?.IsCompletedSuccessfully != true ||
                reason != Departure.Paired || earliestExit <= approved || earliestExit - approved > Limit ||
                time.GetElapsedTime(stamp) > Limit || !ContinuousReopen.Matches(expected, live)) return [];
            return chosen;
        }
    }
}
