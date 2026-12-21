using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public sealed class RecoveryReviewTests
{
    private static readonly Plan Plan = Policy.Make("example", new("login", "1"), new("enabled", "2"), new("auto", "3"));
    private static readonly Backup Saved = new(Plan, DateTimeOffset.UnixEpoch, Phase.Managed, 3, DateTimeOffset.UnixEpoch);

    [Fact]
    public void SnapshotSeparatesCurrentOriginalAndConflictingFingerprints()
    {
        var items = RecoveryReview.Inspect(Plan, Saved, s => s switch
        {
            Slot.Login => Plan.Changes[0].After,
            Slot.Scheduled => Plan.Changes[1].Before,
            _ => Plan.Changes[2].After with { Fingerprint = "changed" }
        });
        Assert.Equal([RecoveryState.ManagedValue, RecoveryState.OriginalValue, RecoveryState.Conflict], items.Select(i => i.State));
    }

    [Fact]
    public void SkipsReleasedAndUnattemptedEntriesEvenIfReadWouldSucceed()
    {
        var saved = Saved with { Phase = Phase.Restoring, Attempted = 2, Released = 1 };
        var items = RecoveryReview.Inspect(Plan, saved, slot => { Assert.Equal(Slot.Scheduled, slot); return null; });
        Assert.Equal([RecoveryState.Released, RecoveryState.Unreadable, RecoveryState.NotAttempted], items.Select(i => i.State));
        Assert.Equal(Policy.PendingRestore(saved).Single().Slot, items.Single(i => i.State == RecoveryState.Unreadable).Slot);
    }

    [Theory]
    [InlineData(Phase.Restored, 3, 7)]
    [InlineData(Phase.Applying, 2, 1)]
    [InlineData(Phase.Restoring, 2, 4)]
    [InlineData(Phase.Managed, 2, 0)]
    [InlineData(Phase.Managed, 3, 2)]
    [InlineData(Phase.Restoring, 4, 0)]
    public void RejectsInvalidOrCompletedRecordsBeforeReading(Phase phase, int count, int mask)
    {
        Assert.Throws<InvalidDataException>(() => RecoveryReview.Inspect(Plan,
            Saved with { Phase = phase, Attempted = count, Released = mask }, _ => throw new Exception()));
    }

    [Fact]
    public void ForeignPlanIsNeverInspected() => Assert.Throws<InvalidDataException>(() =>
        RecoveryReview.Inspect(Plan with { Installation = "other" }, Saved, _ => throw new Exception()));
}
