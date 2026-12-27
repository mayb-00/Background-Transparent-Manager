namespace BTM.Core;

// Evidence of absence is never an authorization. A missing sample is not an empty sample.
public enum DeskOutcome { Incomplete, Changed, Remaining, LateExit, TwiceEmpty }

public enum ManualStep { Wait, Recheck, Stop }

public static class DeskReview
{
    public static ManualStep Follow(OfflineProfile profile, DeskPin[] baseline, DeskPin[]? sample)
    {
        if (!profile.Current || !Valid(baseline) || baseline.Length == 0) return ManualStep.Stop;
        if (sample == null || !Valid(sample)) return ManualStep.Wait;
        if (Added(baseline, sample)) return ManualStep.Stop;
        return sample.Length == 0 || DeskApproval.CanFinish(profile, sample) ? ManualStep.Recheck : ManualStep.Wait;
    }

    public static DeskOutcome Compare(DeskPin[]? baseline, DeskPin[]? first, DeskPin[]? last, long elapsedMs)
    {
        if (baseline == null || first == null || last == null || elapsedMs < 5000 ||
            !Valid(baseline) || !Valid(first) || !Valid(last)) return DeskOutcome.Incomplete;
        if (Added(baseline, first) || Added(first, last)) return DeskOutcome.Changed;
        if (last.Length != 0) return DeskOutcome.Remaining;
        return first.Length == 0 ? DeskOutcome.TwiceEmpty : DeskOutcome.LateExit;
    }

    private static bool Valid(DeskPin[] pins) => pins.Length <= 128 && pins.All(p => p is { Id: > 0, Created: > 0 } &&
        !string.IsNullOrWhiteSpace(p.File)) && pins.DistinctBy(p => p.Id).Count() == pins.Length;

    private static bool Added(DeskPin[] before, DeskPin[] after) => after.Any(p => !before.Any(old =>
        old.Id == p.Id && old.Created == p.Created && old.File == p.File && old.Parent == p.Parent));
}
