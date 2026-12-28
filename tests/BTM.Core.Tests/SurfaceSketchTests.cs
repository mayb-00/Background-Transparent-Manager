using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class SurfaceSketchTests
{
    [Fact] public void ARepeatedSiblingCannotExhaustTheHost()
    {
        var visits = 0;
        var sample = SurfaceSketch.Read("root", _ => "same", x => x, _ => { visits++; return SketchRole.Button; }, default);
        Assert.Equal(16, visits);
        var r = SurfaceSketch.Compare(sample, sample);
        Assert.Equal("partial", r.State);
        Assert.False(r.ActionAuthorized);
    }

    [Theory]
    [InlineData("first")]
    [InlineData("next")]
    [InlineData("limit")]
    public void CancellationDuringTheLastCallbackInvalidatesTheFrame(string phase)
    {
        using var stop = new CancellationTokenSource();
        int count = 0;
        string? End() { stop.Cancel(); return null; }
        var error = Assert.Throws<OperationCanceledException>(() => SurfaceSketch.Read("root",
            _ => phase == "first" ? End() : "item", _ => phase == "next" ? End() : "item",
            _ => { if (++count == SurfaceSketch.Limit) stop.Cancel(); return SketchRole.Button; }, stop.Token));
        Assert.Equal(stop.Token, error.CancellationToken);
        Assert.Equal(phase == "first" ? 0 : phase == "next" ? 1 : 16, count);
    }

    [Fact] public void CommandsOnlyRecommendFurtherReview()
    {
        var a = SurfaceSketch.Read("root", _ => "button", x => x == "button" ? "menu" : null,
            x => x == "button" ? SketchRole.Button : SketchRole.MenuItem, default);
        Assert.Equal(new SketchReport("sampled", "review-controls", 2, 2), SurfaceSketch.Compare(a, a));
        using var stop = new CancellationTokenSource();
        Assert.Throws<IOException>(() => SurfaceSketch.Read("root", _ => "child", _ => null,
            _ => { stop.Cancel(); throw new IOException(); }, stop.Token));
    }

    [Fact] public void NeverWalkPrivateOrDeepBranches()
    {
        string? First(string x) => x switch { "root" => "private", "menu" => "deep", _ => throw new Exception() };
        string? Next(string x) => x switch { "private" => "menu", "deep" => "button", _ => null };
        var sample = SurfaceSketch.Read("root", First, Next, x => x switch
        {
            "private" => SketchRole.Boundary, "button" => SketchRole.Button, _ => SketchRole.Container
        }, default);
        var result = SurfaceSketch.Compare(sample, sample);
        Assert.Equal("partial", result.State);
        Assert.Equal(4, result.Items);
        Assert.Equal(1, result.Commands);
        Assert.Equal(1, sample.Nodes[3].Parent);
        Assert.False(result.ActionAuthorized);
    }

    [Fact] public void DifferentPartialFramesDoNotReturnPreviousCounts()
    {
        var frame = new SurfaceSketch([new(-1, SketchRole.MenuItem)], true);
        var result = SurfaceSketch.Compare(frame, new([new(-1, SketchRole.Button)], true));
        Assert.Equal("changed", result.State);
        Assert.Null(result.Commands);
        Assert.Null(result.Items);
        Assert.False(result.ActionAuthorized);
    }

    [Fact] public void CancelBeforeProviderAndKeepEmptyScoped()
    {
        var empty = SurfaceSketch.Read("root", _ => null, _ => null, _ => throw new Exception(), default);
        Assert.Equal("review-alternative", SurfaceSketch.Compare(empty, empty).Next);
        Assert.Throws<OperationCanceledException>(() => SurfaceSketch.Read("root", _ => throw new Exception(),
            _ => null, _ => SketchRole.Other, new CancellationToken(true)));
    }
}
