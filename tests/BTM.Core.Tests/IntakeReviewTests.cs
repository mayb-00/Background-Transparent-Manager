using BTM.Core;
using Xunit;

public class IntakeReviewTests
{
    private static readonly DeskPin Pin = new(1, 1, "boat.exe", 0);
    [Fact]
    public void EmptyTwiceIsTheOnlyObservationBaseline()
    {
        DeskPin[]?[] snapshots = [null, [], [Pin], [Pin with { Created = 2 }], [Pin, Pin]];
        foreach (var first in snapshots)
        foreach (var second in snapshots)
        foreach (var fact in Enum.GetValues<AudioFact>())
        {
            var review = IntakeReview.Inspect(first, second, false, new(fact));
            Assert.Equal(first?.Length == 0 && second?.Length == 0 && fact == AudioFact.Unknown, review.CanStartPolicy);
            Assert.False(review.ActionAuthorized);
        }
    }

    [Fact]
    public void SilenceCannotSupplyMissingProvenance()
    {
        var silent = new TaskEvidence(AudioFact.NoActiveSessionSeen);
        Assert.Equal("missing-witness", IntakeReview.Inspect([Pin], [Pin], true, silent).State);
        Assert.Equal("preexisting", IntakeReview.Inspect([Pin], [Pin], false, silent).State);
        Assert.Equal("active", IntakeReview.Inspect([Pin], [Pin], false, new(AudioFact.Capture)).State);
        Assert.Equal("unknown", IntakeReview.Inspect([Pin], [Pin], false, new(AudioFact.Unknown)).State);
        Assert.Equal("changed", IntakeReview.Inspect([Pin], [Pin with { Window = 4 }], false, silent).State);
    }
}
