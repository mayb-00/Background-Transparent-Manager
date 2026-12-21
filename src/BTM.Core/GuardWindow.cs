namespace BTM.Core;

// Issued only after a separate opt-in. One original login value, one transaction,
// at most once. A mismatch is terminal; an observation is never a new plan.
public sealed class GuardWindow(DateTimeOffset transaction, TimeProvider? clock = null)
{
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly long started = (clock ?? TimeProvider.System).GetTimestamp();
    private readonly DateTimeOffset at = (clock ?? TimeProvider.System).GetUtcNow();
    private long? first;
    private Change? candidate;
    private bool ended;
    public bool InTime => time.GetElapsedTime(started) < TimeSpan.FromMinutes(30) &&
        time.GetUtcNow() >= at && time.GetUtcNow() - at < TimeSpan.FromMinutes(30);
    public bool Check(DateTimeOffset current, Change[] exact)
    {
        if (ended || !InTime || transaction != current || exact.Length > 1 ||
            (exact.Length == 1 && exact[0].Slot != Slot.Login) || (candidate != null && exact.SingleOrDefault() != candidate))
        {
            ended = true;
            throw new InvalidOperationException("限时维护过期或配置冲突，已停止。");
        }
        if (exact.Length == 0) return false;
        if (first == null) { first = time.GetTimestamp(); candidate = exact[0]; return false; }
        if (time.GetElapsedTime(first.Value) < TimeSpan.FromSeconds(5)) return false;
        ended = true;
        return true;
    }
}
