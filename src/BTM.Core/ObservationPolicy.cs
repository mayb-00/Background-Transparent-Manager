namespace BTM.Core;

// One opt-in, read-only policy. It contains no action tickets, paths or launch commands.
public sealed class ObservationPolicy
{
    public const int LifetimeMs = 30 * 60 * 1000;
    public const int Limit = 32;
    private long last = -1;
    private DeskPin[]? candidate;
    private int attempts;
    private long since;
    public int Completed { get; private set; }
    public string State { get; private set; } = "waiting";
    public bool ActionAuthorized => false;

    private bool Accept(long ms)
    {
        if (State is "retained" or "expired" or "cancelled") return false;
        if (ms < last || ms < 0) { State = "retained"; return false; }
        if (ms >= LifetimeMs) { State = "expired"; return false; }
        last = ms;
        return true;
    }

    public string Consider(long ms, DeskPin[]? pins)
    {
        if (!Accept(ms)) return State;
        if (State is not ("waiting" or "stabilizing") || pins == null || pins.Length == 0 ||
            QuietReview.Compare(pins, pins) != "same-sample") return State = "retained";
        if (candidate != null && ms - since >= 2000 && ms - since <= 15000 &&
            QuietReview.Compare(candidate, pins) == "same-sample") return State = "observing";
        if (++attempts >= 4) return State = "retained";
        candidate = [.. pins];
        since = ms;
        return State = "stabilizing";
    }

    public string Outcome(long ms, string wake, string result)
    {
        if (!Accept(ms)) return State;
        if (State != "observing") return State = "retained";
        if (wake == "deadline" && result == "same-sample") return State;
        if (wake != "member-exit" || result != "twice-empty") return State = "retained";
        candidate = null;
        attempts = 0;
        return State = ++Completed >= Limit ? "expired" : "waiting";
    }

    public void Cancel()
    {
        if (State is not ("retained" or "expired" or "cancelled")) State = "cancelled";
    }
}
