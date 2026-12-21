namespace BTM.Core;

// Comparison evidence only. The observer must also retain the original live handles,
// repeat the host/identity checks and obtain new consent. Never persisted or imported.
public static class ContinuousReopen
{
    public static bool Matches(PreservedInstance[] pinned, PreservedInstance[] observed) =>
        pinned.Length == observed.Length && PreservedStart.MatchesPreview(pinned, observed);

    public static bool CanOffer(SessionRule rule, int excluded, Instance[] pending, PreservedInstance[] pinned) =>
        rule.AllowContinuousReopen && rule.AllowPreservedStart && excluded == 0 &&
        pinned.Length <= rule.Residuals.Length && Matches(pinned, pinned) &&
        pending.Length == pinned.Length && pinned.All(p => pending.Contains(p.Instance));
}
