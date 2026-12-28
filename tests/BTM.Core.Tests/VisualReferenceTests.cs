using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class VisualReferenceTests
{
    private readonly VisualSurface surface = new(Guid.NewGuid(), Guid.NewGuid(), new(-500, -100, 0, 500), 144);
    private readonly PixelBox region = new(-400, -40, -300, 20);
    private readonly byte[] sample = Enumerable.Repeat((byte)113, 18000).ToArray();

    private VisualResult Compare(int at, Func<VisualCheck, VisualCheck> modify, int reads, bool corrupt = false)
    {
        var evidence = new VisualReference(surface, region, sample);
        int index = 0;
        var owned = new List<byte[]>();
        VisualCheck Check()
        {
            var normal = new VisualCheck(surface, index * 150, true, []);
            return index++ == at ? modify(normal) : normal;
        }
        int Read(byte[] pixels)
        {
            sample.CopyTo(pixels, 0);
            if (corrupt && owned.Count == 1) pixels[^1]++;
            owned.Add(pixels);
            return pixels.Length;
        }
        var result = evidence.Compare(Check, Read, () => { });
        Assert.Equal(reads, owned.Count);
        Assert.All(owned, pixels => Assert.True(pixels.All(v => v == 0)));
        Assert.False(result.ActionAuthorized);
        Assert.False(result.IdleConfirmed);
        return result;
    }

    [Fact] public void EvenOneCoveredPixelBlocksBeforeReading()
    {
        foreach (int width in new[] { 1, 10, 15 })
            Assert.False(Compare(0, x => x with { Above = [new(-450, -41, -400 + width, -39)] }, 0).Matched);
        Assert.True(Compare(0, x => x with { Above = [new(-450, -41, -400, 20)] }, 2).Matched);
    }

    [Fact] public void RecheckEveryBoundaryAndDiscardBuffersOnFailure()
    {
        for (int i = 0; i < 4; i++)
        {
            int expected = (i + 1) / 2;
            Assert.False(Compare(i, x => x with { Surface = surface with { Window = Guid.NewGuid() } }, expected).Matched);
            Assert.False(Compare(i, x => x with { Surface = surface with { Binding = Guid.NewGuid() } }, expected).Matched);
            Assert.False(Compare(i, x => x with { Surface = surface with { Dpi = 96 } }, expected).Matched);
            Assert.False(Compare(i, x => x with { Surface = surface with { Bounds = new(-510, -100, 0, 500) } }, expected).Matched);
            Assert.False(Compare(i, x => x with { Verified = false }, expected).Matched);
            Assert.False(Compare(i, x => x with { Above = [region] }, expected).Matched);
            Assert.False(Compare(i, _ => throw new IOException(), expected).Matched);
        }
        Assert.False(Compare(-1, x => x, 2, true).Matched);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PartialWritesAndReaderFailuresAreWiped(bool throws)
    {
        var owned = new List<byte[]>();
        int ms = 0;
        int Read(byte[] pixels)
        {
            owned.Add(pixels);
            sample.CopyTo(pixels, 0);
            if (owned.Count == 1) return pixels.Length;
            if (throws) throw new IOException();
            return pixels.Length - 1;
        }
        var result = new VisualReference(surface, region, sample).Compare(
            () => new(surface, ms += 200, true, []), Read, () => { });
        Assert.False(result.Matched);
        Assert.Equal(2, owned.Count);
        Assert.All(owned, pixels => Assert.True(pixels.All(v => v == 0)));
        Assert.False(Compare(0, x => x with { Above = new PixelBox[513] }, 0).Matched);
        Assert.False(Compare(0, x => x with { Above = [default] }, 0).Matched);
    }

    [Fact] public void RequireTwoSeparatedFreshSamples()
    {
        Assert.False(Compare(2, x => x with { Ms = 249 }, 1).Matched);
        Assert.True(Compare(2, x => x with { Ms = 250 }, 2).Matched);
        Assert.False(Compare(3, x => x with { Ms = 3000 }, 2).Matched);
        Assert.False(Compare(1, x => x with { Ms = -1 }, 1).Matched);
        Assert.Throws<InvalidDataException>(() => new VisualReference(surface, new(int.MinValue, 0, int.MaxValue, 1), sample));
        Assert.Throws<InvalidDataException>(() => new VisualReference(surface, region, sample[..^1]));
    }
}
