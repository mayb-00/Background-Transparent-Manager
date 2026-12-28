namespace BTM.Core;

// Only the parent is eligible. A separate singleton decision is required for the peer.
public sealed record ExitPair(string Parent, string Reporter)
{
    public bool ValidFor(OfflineProfile p) => p.Residual.Length > 0 && p.Tree == null && !p.TrackLauncher &&
        new[] { Parent, Reporter, p.Residual }.Distinct().Count() == 3 &&
        new[] { Parent, Reporter }.All(file => p.Images.Skip(1).Any(i => i.File == file && i.Signer == p.Images[0].Signer));

    public DeskPin? Select(OfflineProfile p, DeskPin[] pins)
    {
        if (!p.Current || !ValidFor(p) || pins.Length != 3 || pins.Any(i => i.Id <= 0 || i.Created <= 0 || i.Window != 0 || i.WindowThread != 0) ||
            pins.DistinctBy(i => i.Id).Count() != 3 || pins.DistinctBy(i => i.File).Count() != 3) return null;
        var parent = pins.SingleOrDefault(i => i.File == Parent);
        var child = pins.SingleOrDefault(i => i.File == Reporter);
        var peer = pins.SingleOrDefault(i => i.File == p.Residual);
        return parent != null && child != null && peer != null && child.Parent == parent.Id && child.Created > parent.Created &&
            parent.Parent > 0 && peer.Parent == parent.Parent && !pins.Any(i => i.Id == parent.Parent) ? parent : null;
    }
}

public sealed record ServiceBoundary(string Name, string Image)
{
    public bool ValidFor(OfflineProfile p) => Name is { Length: > 0 and <= 96 } && Name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') &&
        p.Images.Skip(1).Any(i => i.File == Image && i.Signer == p.Images[0].Signer) && Image != p.Residual && p.Pair == null && p.Tree == null && !p.TrackLauncher;
    public static bool Inactive(bool dedicated, bool exactPath, string state, int pid) => dedicated && exactPath && state == "Stopped" && pid == 0;
}

public enum UseStep { Watching, CheckTray, ReviewResidual, Settling, Empty, Retain, Expired }

// Finite, observation only. A closed window is not proof of idle work or exit.
public sealed class UseWatch
{
    private readonly OfflineProfile profile;
    private DeskPin[] previous;
    private long last = -1, empty = -1;
    private UseStep state;
    public UseWatch(OfflineProfile profile, DeskPin[] initial)
    {
        this.profile = profile;
        previous = [.. initial];
        if (DeskReview.Follow(profile, initial, initial) == ManualStep.Stop) state = UseStep.Retain;
    }
    public UseStep Observe(long ms, DeskPin[]? pins, bool? idle) => Advance(ms, pins, idle == true);

    // No operation follows this observation. In particular, do not assert that the user has no active work.
    public UseStep FollowUser(long ms, DeskPin[]? pins) => Advance(ms, pins, true);

    private UseStep Advance(long ms, DeskPin[]? pins, bool allowObservation)
    {
        if (state is UseStep.Empty or UseStep.Retain or UseStep.Expired or UseStep.ReviewResidual) return state;
        if (ms >= 90000) return state = UseStep.Expired;
        if (ms < 0 || ms < last || !allowObservation || pins == null || DeskReview.Compare(previous, pins, pins, 5000) is DeskOutcome.Incomplete or DeskOutcome.Changed)
            return state = UseStep.Retain;
        last = ms;
        previous = [.. pins];
        if (pins.Length == 0)
        {
            if (empty < 0) empty = ms;
            return state = ms - empty >= 5000 ? UseStep.Empty : UseStep.Settling;
        }
        if (DeskApproval.CanFinish(profile, pins) || profile.Pair?.Select(profile, pins) != null) return state = UseStep.ReviewResidual;
        return state = pins.Any(i => i.Window != 0) ? UseStep.Watching : UseStep.CheckTray;
    }
}
