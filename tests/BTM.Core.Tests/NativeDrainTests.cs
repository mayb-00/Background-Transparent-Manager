using BTM.Core;
using Xunit;

public class NativeDrainTests
{
    private static readonly DeskPin Main = new(1, 10, "app", 11, 12);
    private static readonly DeskPin A = new(2, 20, "worker", 0, Parent: 1);
    private static readonly DeskPin B = A with { Id = 3 };

    [Fact]
    public void OriginalRequiresCompleteIdentitiesAndUniqueProcessIds()
    {
        var full = Enumerable.Range(1, 60).Select(id => A with { Id = id, Parent = 0 }).ToArray();
        Assert.False(new NativeDrain(full).Observe(0, 0, []));
        DeskPin[][] invalid = [null!, [], [.. full, A with { Id = 61 }], [null!], [A, A with { Created = 21 }],
            [A with { Id = 0 }], [A with { Created = 0 }], [A with { Parent = -1 }], [A with { File = " " }],
            [Main with { Window = -1 }], [Main with { WindowThread = 0 }], [A with { WindowThread = 1 }]];
        foreach (var pins in invalid) Assert.Throws<InvalidDataException>(() => new NativeDrain(pins));
    }

    [Fact]
    public void CopiesInputsAndMeasuresUnorderedStabilityBetweenScanEdges()
    {
        DeskPin[] original = [A, Main, B], sample = [B, A];
        var drain = new NativeDrain(original);
        original[0] = Main;
        Assert.False(drain.Observe(100, 300, sample));
        sample[0] = Main;
        Assert.False(drain.Observe(3000, 3100, [A, B]));
        Assert.False(drain.Observe(5299, 5300, [B, A]));
        Assert.True(drain.Observe(5300, 5400, [A, B]));
        Assert.Throws<InvalidDataException>(() => drain.Observe(5400, 5400, [A, B]));
    }

    [Fact]
    public void ShrinkingToEmptyRestartsTheClock()
    {
        var drain = new NativeDrain([Main, A]);
        Assert.False(drain.Observe(0, 0, [A]));
        Assert.False(drain.Observe(3000, 3000, [A]));
        Assert.False(drain.Observe(5000, 5500, []));
        Assert.False(drain.Observe(8000, 8000, []));
        Assert.False(drain.Observe(10499, 10499, []));
        Assert.True(drain.Observe(10500, 10500, []));
    }

    [Fact]
    public void RejectsUnchangedOriginalAndAnyLaterReplacementPermanently()
    {
        var unchanged = new NativeDrain([Main]);
        Assert.Throws<InvalidDataException>(() => unchanged.Observe(0, 0, [Main]));
        Assert.Throws<InvalidDataException>(() => unchanged.Observe(1, 1, []));

        DeskPin[][] invalid = [null!, [null!], [A, A], [Main], [A, B, Main], [A with { Id = 4 }],
            [A with { Created = 21 }, B], [A with { Parent = 0 }], [A with { File = "Worker" }],
            [A with { Window = 2, WindowThread = 3 }]];
        foreach (var pins in invalid)
        {
            var drain = new NativeDrain([Main, A, B]);
            Assert.False(drain.Observe(0, 0, [A, B]));
            Assert.Throws<InvalidDataException>(() => drain.Observe(1, 1, pins));
            Assert.Throws<InvalidDataException>(() => drain.Observe(2, 2, []));
        }
        var swapped = new NativeDrain([Main, A, B]);
        Assert.False(swapped.Observe(0, 0, [A]));
        Assert.Throws<InvalidDataException>(() => swapped.Observe(1, 1, [B]));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(10, 9)]
    [InlineData(0, 3001)]
    [InlineData(long.MaxValue, long.MaxValue)]
    public void InvalidFirstFrameIsTerminal(long start, long end)
    {
        var drain = new NativeDrain([Main]);
        Assert.Throws<InvalidDataException>(() => drain.Observe(start, end, []));
        Assert.Throws<InvalidDataException>(() => drain.Observe(1000, 1000, []));
    }

    [Theory]
    [InlineData(2999, 3000)]
    [InlineData(3000, 4001)]
    public void RejectsOverlapOrGapMeasuredFromPriorStart(long start, long end)
    {
        var drain = new NativeDrain([Main]);
        Assert.False(drain.Observe(1000, 3000, []));
        Assert.Throws<InvalidDataException>(() => drain.Observe(start, end, []));
        Assert.Throws<InvalidDataException>(() => drain.Observe(3000, 3000, []));
    }

    [Theory]
    [InlineData(29999)]
    [InlineData(30000)]
    public void DeadlineAppliesEvenToStableFinalScan(long end)
    {
        var drain = new NativeDrain([Main, A, B, A with { Id = 4 }, A with { Id = 5 }, A with { Id = 6 }]);
        for (int i = 0; i <= 9; i++)
        {
            var sample = Enumerable.Range(2, 4 - i / 2).Select(id => A with { Id = id }).ToArray();
            Assert.False(drain.Observe(i * 3000, i * 3000, sample));
        }
        if (end == 29999) Assert.True(drain.Observe(29000, end, []));
        else Assert.Throws<InvalidDataException>(() => drain.Observe(29000, end, []));
        Assert.Throws<InvalidDataException>(() => drain.Observe(29999, 29999, []));
    }
}
