using BTM.Core;
using Xunit;

public class MountReviewTests
{
    [Fact]
    public void OnlyTwoExactStableStatesAreKnown()
    {
        var all = Enumerable.Range(0, 256).Select(i =>
        {
            bool Flag(int bit) => (i & (1 << bit)) != 0;
            return new MountReview(Flag(0), Flag(1), Flag(2), Flag(3), Flag(4), Flag(5), Flag(6), Flag(7));
        }).ToArray();
        foreach (var a in all.Append(null))
        foreach (var b in all.Append(null))
        {
            var expected = a != b ? MountReading.Unconfirmed : a switch
            {
                (true, true, true, true, false, false, false, true) => MountReading.Matching,
                (false, false, false, false, false, false, false, true) => MountReading.Missing,
                _ => MountReading.Unconfirmed
            };
            Assert.Equal(expected, MountReview.Read(a, b));
        }
    }

    [Fact]
    public void CannotAttributeRestorationOrSkipAConflict()
    {
        var present = new MountReview(true, true, true, true, false, false, false, true);
        var missing = present with { User64 = false, User32 = false, SingleDefault32 = false, SingleDefault64 = false };
        var extra = present with { SingleDefault32 = false };
        static MountReading Read(MountReview sample) => MountReview.Read(sample, sample);
        Assert.Equal(MountChange.NowMissing, MountReview.Compare(Read(present), Read(missing)));
        Assert.Equal(MountChange.StillMissing, MountReview.Compare(Read(missing), Read(missing)));
        Assert.Equal(MountChange.MatchesAgain, MountReview.Compare(Read(missing), Read(present)));
        Assert.Equal(MountChange.StillMatches, MountReview.Compare(Read(present), Read(present)));
        Assert.Equal(MountChange.Unconfirmed, MountReview.Compare(Read(missing), Read(extra)));
        Assert.Equal(MountChange.Unconfirmed, MountReview.Compare(Read(extra), Read(present)));
    }
}
