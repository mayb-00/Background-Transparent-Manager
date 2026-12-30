using BTM.Core;
using Xunit;

public class ExitReadbackTests
{
    private static readonly DeskPin Main = new(1, 10, "editor.exe", 12, 13);
    private static readonly DeskPin Worker = new(2, 20, "worker.exe", 0, Parent: 1);

    [Fact]
    public void CompletionTimesCannotMaskBlindIntervalsOrEarlyLastSamples()
    {
        var gap = new ExitReadback([]);
        Assert.Equal(ExitResult.Waiting, gap.Observe(50, 1500, []));
        Assert.Equal(ExitResult.Unknown, gap.Observe(3550, 3600, []));
        var clock = new ExitReadback([]);
        foreach (int ms in new[] { 50, 2050, 4050, 6050, 8050 })
            Assert.Equal(ExitResult.Waiting, clock.Observe(ms, ms + 50, []));
        Assert.Equal(ExitResult.Waiting, clock.Observe(8950, 10100, []));
        Assert.Equal(ExitResult.Empty, clock.Observe(10200, 10300, []));
        Assert.Equal(ExitResult.Unknown, new ExitReadback([]).Observe(20, 10, []));
        Assert.Equal(ExitResult.Unknown, new ExitReadback([]).Observe(0, [Main with { WindowThread = 0 }]));
    }

    [Fact]
    public void EmptyBaselineStillNeedsObservedCoverageAndCannotBeReplayed()
    {
        var review = new ExitReadback([]);
        foreach (int ms in new[] { 3000, 3000, 6000, 9000, 9999 })
            Assert.Equal(ExitResult.Waiting, review.Observe(ms, []));
        Assert.Equal(ExitResult.Empty, review.Observe(10000, []));
        Assert.Equal(ExitResult.Unknown, review.Observe(10000, []));
        Assert.Equal(ExitResult.Changed, new ExitReadback([]).Observe(0, [Main]));
    }

    [Fact]
    public void LateDisappearanceNeedsFiveSecondsFromFirstEmptySample()
    {
        var review = new ExitReadback([Main]);
        foreach (int ms in new[] { 0, 3000, 6000 })
            Assert.Equal(ExitResult.Waiting, review.Observe(ms, [Main]));
        foreach (int ms in new[] { 6000, 9000, 10000, 10999 })
            Assert.Equal(ExitResult.Waiting, review.Observe(ms, []));
        Assert.Equal(ExitResult.Empty, review.Observe(11000, []));
    }

    [Fact]
    public void ReorderedGroupCanShrinkToOneSurvivor()
    {
        var review = new ExitReadback([Main, Worker]);
        Assert.Equal(ExitResult.Waiting, review.Observe(1000, [Worker, Main]));
        Assert.Equal(ExitResult.Waiting, review.Observe(4000, [Worker]));
        Assert.Equal(ExitResult.Waiting, review.Observe(7000, [Worker]));
        Assert.Equal(ExitResult.Remaining, review.Observe(10000, [Worker]));
        Assert.Equal(ExitResult.Unknown, review.Observe(11000, []));
    }

    [Fact]
    public void CallerCannotRewriteEitherSnapshotToHidePartialReturn()
    {
        DeskPin[] baseline = [Main, Worker];
        var review = new ExitReadback(baseline);
        baseline[0] = Worker;
        DeskPin[] sample = [Worker];
        Assert.Equal(ExitResult.Waiting, review.Observe(0, sample));
        sample[0] = Main;
        Assert.Equal(ExitResult.Reappeared, review.Observe(1, sample));
        Assert.Equal(ExitResult.Reappeared, review.Observe(2, []));
    }

    [Fact]
    public void ReturnAfterEmptyCannotBeWashedOutByLaterEmptySamples()
    {
        var review = new ExitReadback([Main]);
        Assert.Equal(ExitResult.Waiting, review.Observe(0, []));
        Assert.Equal(ExitResult.Reappeared, review.Observe(1000, [Main]));
        foreach (int ms in new[] { 2000, 5000, 8000, 10000 })
            Assert.Equal(ExitResult.Reappeared, review.Observe(ms, []));
    }

    [Fact]
    public void SameImageReplacementDoesNotRequireAnEmptySample()
    {
        foreach (var replacement in new[] { Main with { Created = 11 }, Main with { Id = 4, File = "EDITOR.EXE" } })
        {
            var review = new ExitReadback([Main]);
            Assert.Equal(ExitResult.Reappeared, review.Observe(0, [replacement]));
            Assert.Equal(ExitResult.Reappeared, review.Observe(3000, []));
        }
    }

    [Fact]
    public void NewImageOrChangedMetadataIsNotAnExactSurvivor()
    {
        foreach (var other in new[] { Worker, Main with { File = "other.exe" }, Main with { Parent = 5 } })
        {
            var review = new ExitReadback([Main]);
            Assert.Equal(ExitResult.Changed, review.Observe(0, [other]));
            Assert.Equal(ExitResult.Changed, review.Observe(1000, []));
        }
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(3001, 3001)]
    [InlineData(100, 99)]
    [InlineData(3000, 6001)]
    [InlineData(1, long.MinValue)]
    [InlineData(0, long.MaxValue)]
    public void BadCoverageIsPermanent(long first, long second)
    {
        var review = new ExitReadback([]);
        review.Observe(first, []);
        Assert.Equal(ExitResult.Unknown, review.Observe(second, []));
        Assert.Equal(ExitResult.Unknown, review.Observe(2000, []));
    }

    [Fact]
    public void InvalidEvidenceIsNeverAbsence()
    {
        DeskPin[]?[] invalid = [null, [null!], [Main, Main with { Created = 30 }], [Main, Worker, Main with { Id = 3 }],
            [Main with { Id = 0 }], [Main with { Created = -1 }], [Main with { File = " " }]];
        foreach (var pins in invalid)
        {
            Assert.Equal(ExitResult.Unknown, new ExitReadback(pins!).Observe(0, []));
            var review = new ExitReadback([Main]);
            Assert.Equal(ExitResult.Unknown, review.Observe(0, pins));
            Assert.Equal(ExitResult.Unknown, review.Observe(1000, []));
        }
    }
}
