using Xunit;

namespace BTM.Core.Tests;

public sealed class ExitIntentTests
{
    private sealed class Clock : TimeProvider
    {
        internal long Seconds;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddSeconds(Seconds);
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }
    private static readonly PreservedInstance A = new(new(8, "a.exe", Role.Background, "a", "a.exe"), 900);
    private static readonly PreservedInstance B = new(new(9, "b.exe", Role.Background, "b", "b.exe"), 800);
    private readonly Clock clock = new();
    private readonly TaskCompletionSource exit = new();
    private ExitIntent Offer()
    {
        var intent = new ExitIntent(clock);
        intent.Offer([A, B], exit.Task);
        return intent;
    }
    [Fact]
    public void OnceForOnlyTheChosenInstance()
    {
        var plan = Offer();
        Assert.True(plan.Approve([A.Instance]));
        exit.SetResult();
        clock.Seconds = 3;
        Assert.False(plan.Approve([B.Instance]));
        Assert.Equal([A.Instance], plan.Consume([B, A], clock.GetUtcNow(), Departure.Paired));
        Assert.Empty(plan.Consume([B, A], clock.GetUtcNow(), Departure.Paired));
    }
    [Theory]
    [InlineData(Departure.Unknown)]
    [InlineData(Departure.Abnormal)]
    [InlineData(Departure.Updating)]
    [InlineData(Departure.Restart)]
    [InlineData(Departure.Configured)]
    public void NothingButReviewedSignal(Departure reason)
    {
        var plan = Offer();
        Assert.True(plan.Approve([A.Instance, B.Instance]));
        exit.SetResult();
        clock.Seconds++;
        Assert.Empty(plan.Consume([A, B], clock.GetUtcNow(), reason));
    }
    [Theory]
    [InlineData("revoke")]
    [InlineData("expired")]
    [InlineData("changed")]
    [InlineData("early")]
    [InlineData("missing")]
    [InlineData("no-choice")]
    public void VetoesDoNotBecomePermission(string mode)
    {
        var plan = Offer();
        Assert.False(plan.Approve([]));
        Assert.False(plan.Approve([A.Instance, A.Instance]));
        Assert.False(plan.Approve([A.Instance with { Pid = 1 }]));
        if (mode != "no-choice") Assert.True(plan.Approve([A.Instance]));
        if (mode == "revoke") plan.Revoke();
        exit.SetResult();
        clock.Seconds = mode == "expired" ? 31 : 1;
        var pair = mode == "changed" ? B with { CreatedUtcTicks = 801 } : B;
        Assert.Empty(plan.Consume(mode == "missing" ? [A] : [A, pair], mode == "early" ? DateTimeOffset.UnixEpoch : clock.GetUtcNow(), Departure.Paired));
    }
    [Fact]
    public void ClassifierNeverInfersDeclaration()
    {
        var gap = TimeSpan.FromMilliseconds(200);
        Assert.Equal(Departure.Abnormal, ExitIntent.Classify(-1, 0, gap, 1, false, false));
        Assert.Equal(Departure.Paired, ExitIntent.Classify(0, 0, gap, 1, false, false));
        Assert.Equal(Departure.Configured, ExitIntent.Classify(1, 0, gap, 1, false, false));
        Assert.Equal(Departure.Restart, ExitIntent.Classify(0, 0, gap, 1, true, false));
        Assert.Equal(Departure.Updating, ExitIntent.Classify(0, 0, gap, 1, false, true));
    }
}
