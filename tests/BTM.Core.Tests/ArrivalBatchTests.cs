using BTM.Core;
using Xunit;

public class ArrivalBatchTests
{
    [Theory]
    [InlineData(299996, false)]
    [InlineData(299999, false)]
    [InlineData(300000, true)]
    [InlineData(300001, true)]
    public void ActualWindowDoesNotRoundEarlyTimeoutUp(long elapsed, bool reached)
    {
        var window = new ScanWindow();
        Assert.Null(window.Measure(300000, elapsed).SpanMs);
        window.Sample(4);
        var single = window.Measure(300000, elapsed);
        Assert.Equal(0L, single.SpanMs);
        Assert.Null(single.LongestGapMs);
        window.Sample(5011);
        window.Sample(10012);
        var summary = window.Measure(300000, elapsed);
        Assert.Equal(reached, summary.ReachedDuration);
        Assert.Equal(5007L, summary.LongestGapMs);
        Assert.Equal(3, summary.Completed);
        Assert.Equal(elapsed, summary.FirstDelayMs + summary.SpanMs + summary.TailMs);
        Assert.Throws<ArgumentOutOfRangeException>(() => window.Sample(10011));
        Assert.Throws<InvalidDataException>(() => window.Measure(300000, 10011));
    }

    [Fact]
    public void SharedNamesWakeEachProfileOnce()
    {
        var batch = new ArrivalBatch([("one", "App.exe"), ("two", "app.exe"), ("three", "other.exe")]);
        var hints = new HashSet<string>();
        for (int i = 0; i < 1000; i++) batch.Match("APP.exe", hints);
        batch.Match("unrelated.exe", hints);
        Assert.Equal(new[] { "one", "two" }, batch.Claim(hints));
        Assert.Equal(1, batch.Remaining);
        Assert.Empty(batch.Claim(hints));
        batch.Match("other.exe", hints);
        Assert.Equal(new[] { "three" }, batch.Claim(hints));
        Assert.Equal(0, batch.Remaining);
        Assert.False(batch.ActionAuthorized);
        Assert.Throws<InvalidDataException>(() => new ArrivalBatch([("one", "a"), ("one", "b")]));
        Assert.Throws<InvalidDataException>(() => new ArrivalBatch(Enumerable.Range(0, 14).Select(i => (i.ToString(), "a")).ToArray()));
    }

    [Fact]
    public void OneDeferredHintCannotStarveOtherProfiles()
    {
        var batch = new ArrivalBatch([("one", "a"), ("two", "b")]);
        Assert.False(batch.RetryEmptyHint("one", 10));
        Assert.Single(batch.Claim(["one"]));
        Assert.True(batch.RetryEmptyHint("one", 12));
        batch.ReopenDue(10011);
        Assert.Equal(new[] { "two" }, batch.Claim(["one", "two"]));
        batch.ReopenDue(10012);
        Assert.Single(batch.Claim(["one"]));
        Assert.False(batch.RetryEmptyHint("one", 10012));
        batch.ReopenDue(999999);
        Assert.Empty(batch.Claim(["one"]));
    }

    [Fact]
    public void LateObservationStartsFromTheSecondFrameAndStopsOnAnyChange()
    {
        var main = new DeskPin(1, 44, "a", 0);
        Assert.Equal("retain-changed", ArrivalBatch.Decide([], [main], "a", 2300));
        foreach (var gap in new[] { -1, 1999, 2000, 15000, 15001 })
        {
            var late = new ArrivalBatch.Late([main], "a", 3000);
            Assert.Equal("late-check", late.Observe([main], 8000));
            Assert.Equal(gap is >= 2000 and <= 15000 ? "late-stable" : "late-retained", late.Observe([main], 8000 + gap));
            Assert.Throws<InvalidOperationException>(() => late.Observe([main], 28000));
        }
        foreach (var changed in new DeskPin[]?[] { null, [], [main with { Created = 45 }], [main with { Window = 5 }] })
        {
            var late = new ArrivalBatch.Late([main], "a", 3000);
            Assert.Equal("late-retained", late.Observe(changed, 8000));
        }
    }

    [Fact]
    public void AHintNeedsTheMainImageAndStableInstances()
    {
        DeskPin main = new(1, 42, "app.exe", 0), helper = new(2, 44, "other.exe", 0);
        string Check(DeskPin[]? before, DeskPin[]? after, int gap = 2000) => ArrivalBatch.Decide(before, after, main.File, gap);
        Assert.Equal("stable-arrival", Check([main, helper], [helper, main]));
        Assert.Equal("unconfirmed-hint", Check([helper], [helper]));
        Assert.Equal("unconfirmed-hint", Check([], []));
        Assert.Equal("retain-changed", Check([main], []));
        Assert.Equal("retain-changed", Check([main], [main with { Created = 45 }]));
        Assert.Equal("retain-changed", Check([main], [main, helper]));
        Assert.Equal("incomplete", Check([main], null));
        Assert.Equal("incomplete", Check([main], [main], 1999));
        Assert.Equal("incomplete", Check([main], [main], 15001));
    }
}
