using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class LauncherReviewTests
{
    private static readonly DeskPin Root = new(10, 100, "Lab", 0);
    private static readonly DeskPin Child = new(11, 120, "Lab", 8, 9);

    [Fact]
    public void TransientReplacementCannotBeErasedByFinalListRefresh()
    {
        var replacement = Child with { Created = 130 };
        DeskPin[] first = [Root, replacement];
        Assert.Equal(DeskOutcome.Changed, DeskReview.Compare([Root, Child], first, [Root], 5200));
        var review = new LauncherReview(Root, 0);
        review.Complete(first, 1200, [Root], 6400);
        review.Observe([Root]);
        Assert.False(review.MayReview);
        review.Complete([Root], 7000, [Root], 12500);
        Assert.False(review.MayReview);
    }

    [Theory]
    [InlineData(0, 5000, true)]
    [InlineData(15000, 15000, true)]
    [InlineData(15001, 5000, false)]
    [InlineData(1200, 4999, false)]
    [InlineData(1200, 15001, false)]
    [InlineData(-1, 5200, false)]
    [InlineData(1200, -1, false)]
    public void BothWaitsAreBounded(long delay, long gap, bool expected)
    {
        var review = new LauncherReview(Root, 20);
        Assert.False(review.MayReview);
        review.Complete([Root], 20 + delay, [Root], 20 + delay + gap);
        review.Observe([Root]);
        Assert.Equal(expected, review.MayReview);
    }

    [Fact]
    public void MissingChangedOrStillRunningBlocksAtEveryStep()
    {
        DeskPin[]?[] bad = [null, [], [Root, Child], [Root with { Created = 101 }],
            [Root with { Window = 7, WindowThread = 9 }], [Root, Root], [Child]];
        foreach (var sample in bad)
        {
            for (int i = 0; i < 3; i++)
            {
                var review = new LauncherReview(Root, 0);
                review.Complete(i == 0 ? sample : [Root], 1000, i == 1 ? sample : [Root], 6200);
                if (i == 2) review.Observe(sample);
                review.Observe([Root]);
                Assert.False(review.MayReview);
            }
        }
    }

    [Fact]
    public void IncompleteObservationNeverArmsThroughLateCompletion()
    {
        var review = new LauncherReview(Root, 0);
        review.Observe([Root]);
        review.Complete([Root], 1200, [Root], 6400);
        Assert.False(review.MayReview);
    }
}
