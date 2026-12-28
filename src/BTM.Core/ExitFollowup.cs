namespace BTM.Core;

// A post-event observation is not a task detector or an approval. Only exact survivors are tracked.
public sealed record FollowupResult(string State, string Next)
{
    public bool ActionAuthorized => false;
}

public sealed class ExitFollowup
{
    private DeskPin[] prior;
    private long last = -1;
    private int samples;
    private FollowupResult? terminal;
    public ExitFollowup(DeskPin[] baseline) => prior = [.. baseline];

    public FollowupResult Observe(long ms, DeskPin[]? current, bool? confirmedIdle = null)
    {
        if (terminal != null) return terminal;
        if (current == null || ms < 0 || (last >= 0 && (ms - last < 5000 || ms - last > 15000)))
            return terminal = new("incomplete", "retain");
        if (samples == 0 && prior.Length == 0) return terminal = new("incomplete", "retain");
        bool empty = prior.Length == 0;
        if (empty && current.Length != 0) return terminal = new("reappeared", "retain");
        if (!empty)
        {
            string result = QuietReview.Compare(prior, current);
            if (result is "incomplete" or "retain-changed") return terminal = new(result, "retain");
        }
        last = ms;
        samples++;
        prior = [.. current];
        if (empty) return terminal = new("twice-empty", "stop");
        if (samples == 1 || current.Length == 0) return new("settling", "sample");
        if (confirmedIdle != true || current.Any(p => p.Window != 0)) return terminal = new("remaining", "retain");
        return terminal = new("remaining", "review-only");
    }
}
