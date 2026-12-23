using BTM.Core;
using Xunit;

public class HandoffTests
{
    private static HandoffStep[] Plan(string journal, string recovery, string session = "None", string desktop = "Missing",
        int? links = 0, int? logins = 0, int? cards = 0, int? shared = 0, int? upgrades = 0, int? unknown = 0) =>
        HandoffReview.Plan(journal, recovery, session, desktop, "Missing", links, logins, cards, shared, upgrades, unknown);

    [Fact]
    public void CrossCheckEveryPhaseAgainstEveryRecoveryCategory()
    {
        foreach (string phase in new[] { "None", "Managed", "Restored", "Restoring", "Unknown" })
        foreach (string state in new[] { "NotRequired", "ManagedValues", "Released", "Conflict", "Changed", "Unavailable" })
        {
            var steps = Plan(phase, state);
            Assert.Contains(HandoffStep.VerifyOtherAccounts, steps);
            if (phase == "None" && state == "NotRequired" || phase == "Restored" && state == "Released") Assert.Single(steps);
            else if (phase == "Managed" && state == "ManagedValues") Assert.Contains(HandoffStep.KeepManagedDeployment, steps);
            else Assert.Contains(HandoffStep.InspectRecovery, steps);
        }
    }
    [Theory]
    [InlineData("Observing")]
    [InlineData("Cleaning")]
    [InlineData("Pending")]
    public void SessionComesFirst(string state) => Assert.Equal(HandoffStep.WaitForSession,
        Plan("Managed", "ManagedValues", state, "StaleTarget", 1, 1)[0]);
    [Fact]
    public void PublicAndIncompleteAreNotClean()
    {
        var steps = Plan("None", "NotRequired", "NotChecked", "NotChecked", null, null, null, null, null, null);
        Assert.Contains(HandoffStep.VerifyOriginalBuild, steps);
        Assert.Contains(HandoffStep.CheckLinks, steps);
        Assert.Contains(HandoffStep.ResolveLoginReceipts, steps);
        Assert.Contains(HandoffStep.CheckLibrary, steps);
        Assert.Contains(HandoffStep.ReviewCardVersions, steps);
        Assert.Contains(HandoffStep.ReviewSharedUse, steps);
    }
    [Fact]
    public void ContradictoryTotalsNeedInvestigation()
    {
        Assert.Contains(HandoffStep.CheckLibrary, Plan("None", "NotRequired", cards: 2, shared: 2));
        Assert.Contains(HandoffStep.CheckLibrary, Plan("None", "NotRequired", cards: 1, upgrades: 1, unknown: 1));
        Assert.DoesNotContain(HandoffStep.CheckLibrary, Plan("None", "NotRequired", cards: 2, upgrades: 1, unknown: 1, shared: 1));
    }
}
