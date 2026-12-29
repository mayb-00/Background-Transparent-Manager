namespace BTM.Core;

// One posted close. Two snapshots can veto a later manual review; they never prove continuous absence.
public sealed class LauncherReview(DeskPin root, long postedAt)
{
    private bool pending = true;
    public bool MayReview { get; private set; }

    public void Complete(DeskPin[]? first, long firstAt, DeskPin[]? last, long lastAt)
    {
        bool fresh = pending;
        Stop();
        MayReview = fresh && postedAt >= 0 && firstAt >= postedAt && firstAt - postedAt <= 15000 &&
            lastAt >= firstAt && lastAt - firstAt is >= 5000 and <= 15000 &&
            root is { Id: > 0, Created: > 0, Window: 0, WindowThread: 0 } &&
            first is [var a] && a == root && last is [var b] && b == root;
    }

    public void Observe(DeskPin[]? current)
    {
        if (!MayReview || current is not [var only] || only != root) Stop();
    }

    public void Stop() => pending = MayReview = false;
}
