using Xunit;

namespace BTM.Core.Tests;

public sealed class ReturnBrakeTests
{
    [Fact]
    public void CountsReturnsNotProcessesOrHelperChurn()
    {
        var brake = new ReturnBrake();
        Assert.False(brake.Observe(0, [], false));
        Assert.False(brake.Observe(1, ["a"], false));
        Assert.False(brake.Observe(2, ["a", "b", "c", "c"], false));
        Assert.False(brake.Observe(3, ["c", "b", "a"], false));
        Assert.False(brake.Observe(4, ["c", "d"], false));
        Assert.False(brake.Observe(5, ["d"], false));
        Assert.False(brake.Observe(6, [], false));
        Assert.False(brake.Observe(7, [], false));
        Assert.False(brake.Observe(8, ["d"], false)); // first, even with the same identity
        Assert.False(brake.Observe(9, ["e", "f", "g"], false));
        Assert.True(brake.Observe(10, ["h", "i"], false));
        Assert.True(brake.Locked);
    }

    [Theory]
    [InlineData(30000, true)]
    [InlineData(30001, false)]
    public void UsesSlidingWindowWithInclusiveBoundaries(long elapsed, bool expected)
    {
        var brake = new ReturnBrake();
        Assert.False(brake.Observe(0, ["a"], false));
        Assert.False(brake.Observe(1, ["b"], false));
        for (int t = 5001; t <= 30001; t += 5000)
            Assert.False(brake.Observe(t, [t < 15001 ? "b" : "c"], false));
        Assert.Equal(expected, brake.Observe(1 + elapsed, ["d"], false));
        Assert.Equal(expected, brake.Locked);
        Assert.True(brake.Observe(2 + elapsed, ["e"], false));
        Assert.True(brake.Locked);
    }

    [Fact]
    public void InterruptionsBrakeImmediatelyAndCannotCreateReturns()
    {
        var brake = new ReturnBrake();
        Assert.False(brake.Observe(0, ["a"], false));
        Assert.False(brake.Observe(1, ["b"], false));
        Assert.False(brake.Observe(2, ["c"], false));
        Assert.False(brake.Observe(3, [], false));
        Assert.True(brake.Observe(4, null, false));
        Assert.False(brake.Observe(5, ["d"], false));
        Assert.True(brake.Observe(6, [], true));
        Assert.False(brake.Observe(7, ["e"], false));
        Assert.True(brake.Observe(5008, ["f"], false));
        Assert.False(brake.Observe(5009, ["g"], false));
        Assert.False(brake.Locked);
        Assert.True(brake.Observe(5010, ["h"], false));
        Assert.True(brake.Locked);
    }

    [Fact]
    public void RejectsInvalidOrOversizedSamplesAndClockDiscontinuities()
    {
        var brake = new ReturnBrake();
        Assert.True(brake.Observe(0, ["a", null!], false));
        Assert.True(brake.Observe(1, [" "], false));
        Assert.True(brake.Observe(2, [new string('x', 1025)], false));
        Assert.True(brake.Observe(3, Enumerable.Repeat("a", 1025).ToArray(), false));
        Assert.True(brake.Observe(long.MaxValue, ["a"], false));
        Assert.True(brake.Observe(10, ["b"], false));
        Assert.True(brake.Observe(long.MinValue, [], false));
        Assert.False(brake.Locked);
    }

    [Fact]
    public void SnapshotsCallerDataAndOnlyExplicitResetUnlocksThisApplication()
    {
        var brake = new ReturnBrake();
        string[] sample = ["a"];
        Assert.False(brake.Observe(0, sample, false));
        sample[0] = "b";
        Assert.False(brake.Observe(1, sample, false));
        Assert.False(brake.Observe(2, ["c"], false));
        Assert.True(brake.Observe(3, ["d"], false));
        Assert.True(brake.Observe(4, null, false));
        Assert.True(brake.Observe(5, [], true));
        Assert.True(brake.Observe(100000, ["d"], false));
        Assert.True(brake.Observe(0, [], false));
        Assert.True(brake.Locked);
        Assert.False(new ReturnBrake().Observe(0, ["x"], false));
        brake.Reset();
        Assert.False(brake.Locked);
        Assert.False(brake.Observe(0, ["x"], false));
        Assert.False(brake.Observe(1, ["y"], false));
        Assert.False(brake.Observe(2, ["z"], false));
    }
}
