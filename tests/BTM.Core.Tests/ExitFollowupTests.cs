using BTM.Core;
using Xunit;

public class ExitFollowupTests
{
    private static readonly DeskPin Root = new(2, 20, "paper.exe", 15);
    private static readonly DeskPin Child = new(3, 21, "worker.exe", 0, Parent: 2);

    [Fact]
    public void ADelayedExitRequiresAnotherIndependentSample()
    {
        var review = new ExitFollowup([Root, Child]);
        Assert.Equal("sample", review.Observe(100, [Child]).Next);
        Assert.Equal("sample", review.Observe(5100, []).Next);
        var done = review.Observe(10100, []);
        Assert.Equal("twice-empty", done.State);
        Assert.False(done.ActionAuthorized);
    }

    [Theory]
    [InlineData(4999)]
    [InlineData(15001)]
    [InlineData(-1)]
    public void NoConfirmationAcrossTimingGap(long ms)
    {
        var review = new ExitFollowup([Root]);
        review.Observe(0, []);
        Assert.Equal("incomplete", review.Observe(ms, []).State);
        Assert.Equal("incomplete", review.Observe(18000, []).State);
    }

    [Fact]
    public void ProtectsAddedMemberNewWindowReusedPidAndReappearance()
    {
        foreach (var pin in new[] { Root, Child with { Created = 25 }, Child with { Window = 51 }, Child with { Parent = 4 } })
        {
            var review = new ExitFollowup([Root, Child]);
            review.Observe(0, [Child]);
            Assert.Equal("retain-changed", review.Observe(5000, [pin], true).State);
        }
        var reopened = new ExitFollowup([Root]);
        reopened.Observe(0, []);
        Assert.Equal("reappeared", reopened.Observe(6000, [Root]).State);
        Assert.Equal("incomplete", new ExitFollowup([Root]).Observe(0, null).State);
        Assert.Equal("incomplete", new ExitFollowup([]).Observe(0, []).State);
    }

    [Fact]
    public void EvenConfirmedIdleCanOnlySuggestReview()
    {
        foreach (bool? idle in new bool?[] { true, false, null })
        {
            var review = new ExitFollowup([Root, Child]);
            review.Observe(0, [Child]);
            var result = review.Observe(6000, [Child], idle);
            Assert.Equal(idle == true ? "review-only" : "retain", result.Next);
            Assert.False(result.ActionAuthorized);
        }
    }
}
