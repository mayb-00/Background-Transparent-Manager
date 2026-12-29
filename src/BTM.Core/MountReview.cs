namespace BTM.Core;

public enum MountReading { Unconfirmed, Matching, Missing }
public enum MountChange { Unconfirmed, StillMissing, NowMissing, MatchesAgain, StillMatches }

// Both views must agree. A match after absence cannot distinguish restoration from recreation.
public sealed record MountReview(bool User64, bool User32, bool SingleDefault64, bool SingleDefault32,
    bool Machine64, bool Machine32, bool ClassConflict, bool CommandsMatch)
{
    public static MountReading Read(MountReview? before, MountReview? after)
    {
        if (before == null || before != after || before.User32 != before.User64 || before.ClassConflict ||
            before.Machine64 || before.Machine32 || !before.CommandsMatch ||
            before.User64 != before.SingleDefault64 || before.User32 != before.SingleDefault32)
            return MountReading.Unconfirmed;
        return before.User64 ? MountReading.Matching : MountReading.Missing;
    }

    public static MountChange Compare(MountReading baseline, MountReading latest) => (baseline, latest) switch
    {
        (MountReading.Matching, MountReading.Matching) => MountChange.StillMatches,
        (MountReading.Matching, MountReading.Missing) => MountChange.NowMissing,
        (MountReading.Missing, MountReading.Matching) => MountChange.MatchesAgain,
        (MountReading.Missing, MountReading.Missing) => MountChange.StillMissing,
        _ => MountChange.Unconfirmed
    };
}
