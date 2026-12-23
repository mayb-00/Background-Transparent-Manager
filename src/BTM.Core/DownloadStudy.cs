namespace BTM.Core;

// Experimental, single observation segment. Slots are synthetic, not browser identifiers.
// A producer must keep every tracked slot (including terminal states) until the segment ends.
public enum TransferState { Unknown, Active, Paused, Resumable, Interrupted, Canceled, Complete }
public enum DownloadFinding
{
    Unverified, WindowPresent, NoWindowBaseline, Returned, Receiving, Paused, NeedsAttention,
    Settling, NoTrackedDownloads, TrackedDownloadsComplete
}
public sealed record DownloadFrame(TimeSpan At, int Windows, bool ScopeComplete, TransferState[] Slots);

// No process IDs, file paths, control verbs, timers or management callbacks.
public sealed class DownloadStudy
{
    private TimeSpan? last, since;
    private TransferState[] previous = [];
    private bool sawWindow, closed, invalid;
    private DownloadFinding finding = DownloadFinding.Unverified;
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(3);
    public DownloadFinding Read(TimeSpan now) => last is not { } at ? DownloadFinding.Unverified :
        now >= at && now - at <= Fresh ? finding : Invalidate();

    public DownloadFinding Observe(DownloadFrame frame)
    {
        var slots = frame.Slots;
        if (invalid || frame.At < TimeSpan.Zero || !frame.ScopeComplete || frame.Windows < 0 ||
            last is { } at && (frame.At <= at || frame.At - at > Fresh) ||
            slots is not { Length: <= 128 } || slots.Length < previous.Length ||
            slots.Any(x => !Enum.IsDefined(x) || x == TransferState.Unknown)) return Invalidate();
        for (int i = 0; i < previous.Length; i++)
            if (previous[i] is TransferState.Complete or TransferState.Canceled && slots[i] != previous[i]) return Invalidate();
        bool changed = !slots.SequenceEqual(previous);
        last = frame.At;
        previous = [.. slots];
        if (frame.Windows != 0)
        {
            bool returned = closed;
            sawWindow = true;
            closed = false;
            since = null;
            return finding = returned ? DownloadFinding.Returned : DownloadFinding.WindowPresent;
        }
        if (!sawWindow) return finding = DownloadFinding.NoWindowBaseline;
        closed = true;
        if (changed || slots.Any(x => x != TransferState.Complete)) since = null;
        if (slots.Any(x => x is TransferState.Resumable or TransferState.Interrupted or TransferState.Canceled))
            return finding = DownloadFinding.NeedsAttention;
        if (slots.Contains(TransferState.Paused)) return finding = DownloadFinding.Paused;
        if (slots.Contains(TransferState.Active)) return finding = DownloadFinding.Receiving;
        since ??= frame.At;
        if (frame.At - since.Value < TimeSpan.FromSeconds(5)) return finding = DownloadFinding.Settling;
        return finding = slots.Length == 0 ? DownloadFinding.NoTrackedDownloads : DownloadFinding.TrackedDownloadsComplete;
    }
    private DownloadFinding Invalidate()
    {
        invalid = true;
        previous = [];
        return finding = DownloadFinding.Unverified;
    }
}
