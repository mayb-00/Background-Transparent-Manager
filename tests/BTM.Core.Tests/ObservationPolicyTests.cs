using BTM.Core;
using Xunit;

public class ObservationPolicyTests
{
    private static readonly DeskPin Pin = new(10, 20, "paper.exe", 30);

    [Fact]
    public void NewRoundNeedsANewStableGroup()
    {
        var policy = new ObservationPolicy();
        for (int i = 0; i < ObservationPolicy.Limit; i++)
        {
            long t = i * 10000;
            var pin = Pin with { Created = 20 + i };
            Assert.Equal("stabilizing", policy.Consider(t, [pin]));
            Assert.Equal("observing", policy.Consider(t + 2100, [pin]));
            Assert.Equal("observing", policy.Outcome(t + 2200, "deadline", "same-sample"));
            Assert.Equal(i == ObservationPolicy.Limit - 1 ? "expired" : "waiting",
                policy.Outcome(t + 8000, "member-exit", "twice-empty"));
            Assert.Equal(i + 1, policy.Completed);
            Assert.False(policy.ActionAuthorized);
        }
        Assert.Equal("expired", policy.Consider(400000, [Pin]));
    }

    [Theory]
    [InlineData("member-exit", "reappeared")]
    [InlineData("member-exit", "remaining")]
    [InlineData("member-exit", "incomplete")]
    [InlineData("run-key", "twice-empty")]
    [InlineData("deadline", "retain-changed")]
    public void NoNewCycleOnUncertainty(string wake, string state)
    {
        var p = new ObservationPolicy();
        p.Consider(0, [Pin]);
        p.Consider(2000, [Pin]);
        Assert.Equal("retained", p.Outcome(9000, wake, state));
        Assert.Equal("retained", p.Consider(19000, [Pin]));
        Assert.Equal(0, p.Completed);
    }

    [Fact]
    public void UnstableExpiredOrCancelledCannotRearm()
    {
        var policy = new ObservationPolicy();
        for (int i = 0; i < 4; i++) policy.Consider(3000 * i, [Pin with { Created = 20 + i }]);
        Assert.Equal("retained", policy.State);
        var c = new ObservationPolicy();
        c.Cancel();
        Assert.Equal("cancelled", c.Consider(0, [Pin]));
        Assert.Equal("cancelled", c.Outcome(5000, "member-exit", "twice-empty"));
        Assert.Equal("expired", new ObservationPolicy().Consider(1800000, [Pin]));
        Assert.Equal("retained", new ObservationPolicy().Consider(0, null));
    }
}
