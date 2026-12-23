using BTM.Core;
using Xunit;

public sealed class AdaptationTests
{
    private static readonly StudyRule Card = StudyExample.Cards()[0];
    private static readonly ObservedProcess Main = new(1, 10, 0, Role.Main, "播放器", 0, 0, true);
    private static readonly ObservedProcess Worker = new(2, 20, 1, Role.Background, "缓存组件", 0, 0, false);
    private static StudyPoint At(int sec, params ObservedProcess[] items) => new(DateTimeOffset.UnixEpoch.AddSeconds(sec), items, true, 0, "1.0");
    private static Adaptation Result(params StudyPoint[] points)
    {
        var trace = new LifecycleTrace(Card);
        foreach (var p in points) trace.Add(p);
        return Adaptation.Assess(Card, [], points[^1], trace);
    }

    [Fact]
    public void CardBoundSeriesRejectsRepeatedForeignVersionAndGapAfterMissingPoint()
    {
        var series = new StudySeries { ExpectedVersion = "1.0" };
        foreach (var point in new[] { At(0, Main), At(5), At(10) })
        {
            series.Add(point with { Version = "2.0" });
            Assert.Equal(RunPhase.Interrupted, series.Run.Phase);
            Assert.Equal(0, series.Behavior.Facts.Empty);
        }
        series.Add(At(12) with { Complete = false });
        series.Add(At(33));
        Assert.Equal(RunPhase.Interrupted, series.Run.Phase);
        series.Add(At(35, Main)); series.Add(At(40)); series.Add(At(45));
        Assert.True(series.Run.Finished);
        Assert.Equal(1, series.Behavior.Facts.Empty);
    }
    [Fact]
    public void OldCountsDoNotProveLiveUse()
    {
        var facts = new BehaviorFacts(30, 5, 1, 1);
        var offline = Adaptation.Assess(Card, [], null, saved: facts);
        Assert.Equal(Coverage.L0, offline.Level);
        Assert.Equal([ReviewStep.CheckIdentity], offline.Steps);
        Assert.All(offline.Components, c => Assert.Null(c.Instances));
        var empty = Adaptation.Assess(Card, [], At(0), saved: facts);
        Assert.Equal(Coverage.L1, empty.Level);
        Assert.Contains(ReviewStep.PreserveTasks, empty.Steps);
        Assert.Contains(ReviewStep.CheckActivation, empty.Steps);
        Assert.All(empty.Components, c => Assert.Equal(0, c.Instances));
    }
    [Fact]
    public void LevelThreeRequiresObservedIdleStartAndStableEnd()
    {
        Assert.Equal(Coverage.L2, Result(At(0, Main), At(5), At(10)).Level);
        Assert.Equal(Coverage.L2, Result(At(0), At(5, Main), At(10), At(14)).Level);
        var full = Result(At(0), At(5, Main), At(10), At(15));
        Assert.Equal(Coverage.L3, full.Level);
        Assert.Contains(Pattern.Cleared, full.Patterns);
        Assert.Equal([ReviewStep.RepeatCycle], full.Steps);
        Assert.Equal(Coverage.L3, Result(At(0, Main), At(5), At(10), At(15, Main), At(20), At(25)).Level);
    }
    [Fact]
    public void ReplacementOrQuickReopenIsNotAnUnbrokenCycle()
    {
        foreach (var p in new[] { At(7), At(7, Main) })
        {
            var result = Result(At(0), At(5, Main), p, At(9, Main with { Created = 11 }), At(12), At(17));
            Assert.Equal(Coverage.L2, result.Level);
            Assert.Contains(Pattern.Replacement, result.Patterns);
            Assert.Contains(ReviewStep.CheckActivation, result.Steps);
        }
    }
    [Fact]
    public void PendingWorkAndPreexistingAreDistinct()
    {
        var result = Result(At(0, Worker), At(5, Main, Worker), At(10, Worker), At(15, Worker));
        Assert.Equal(Coverage.L2, result.Level);
        Assert.Contains(Pattern.Preexisting, result.Patterns);
        Assert.Contains(Pattern.Persistent, result.Patterns);
        Assert.Contains(ReviewStep.PreserveTasks, result.Steps);
        Assert.Equal(1, result.Components[1].Instances);
    }
    [Fact]
    public void ReturnAndLoginChangeRemainCautionsAfterClear()
    {
        var r = Result(At(0), At(5, Main), At(10), At(15), At(20, Worker) with { Enabled = 1 });
        Assert.Contains(Pattern.Returned, r.Patterns);
        Assert.Contains(Pattern.LoginChanged, r.Patterns);
        Assert.Contains(ReviewStep.CheckActivation, r.Steps);
        Assert.DoesNotContain(ReviewStep.ObserveOnly, r.Steps);
    }
    [Fact]
    public void MismatchBreaksEvenIfOldVersionReturns()
    {
        foreach (var bad in new[] { At(11) with { Complete = false }, At(11) with { Version = "2" }, At(11) with { Version = null },
            At(11, Main, Main), At(11, Worker with { Label = "foreign" }), At(9), At(31) })
            Assert.Equal(Coverage.L1, Result(At(0), At(5, Main), At(10), bad, At(35), At(40)).Level);
    }
    [Fact]
    public void TraceCannotPromoteAnotherCardOrSample()
    {
        var trace = new LifecycleTrace(Card);
        var end = At(15);
        foreach (var p in new[] { At(0), At(5, Main), At(10), end }) trace.Add(p);
        Assert.Equal(Coverage.L3, Adaptation.Assess(Card, [], end, trace).Level);
        Assert.Equal(Coverage.L1, Adaptation.Assess(Card with { Publisher = "other" }, [], end, trace).Level);
        Assert.Equal(Coverage.L1, Adaptation.Assess(Card, [], At(15), trace).Level);
        trace.Break();
        Assert.Equal(Coverage.L1, Adaptation.Assess(Card, [], end, trace).Level);
    }
    [Fact]
    public void AmbiguousRoleIsNeverAssignedToTwoFiles()
    {
        var card = Card with { Components = [.. Card.Components, new("other.exe", Role.Background, Worker.Label)] };
        var result = Adaptation.Assess(card, [], At(5, Main, Worker));
        Assert.Equal(Coverage.L1, result.Level);
        Assert.Contains(ReviewStep.CheckRoles, result.Steps);
        Assert.All(result.Components, c => Assert.Null(c.Instances));
    }
    [Fact]
    public void OverlapIsPerComponentAndCaseInsensitive()
    {
        var other = Card with { Components = [new("Other.exe", Role.Main, "other"), new("HELPER.exe", Role.Background, "shared")], Services = [] };
        var r = Adaptation.Assess(Card, [other], At(5, Main));
        Assert.False(r.Components[0].Shared);
        Assert.True(r.Components[1].Shared);
        Assert.Contains(ReviewStep.ReviewSharing, r.Steps);
        Assert.Contains(Pattern.Shared, Adaptation.Assess(Card, StudyExample.Cards(), At(5)).Patterns);
    }
    [Fact]
    public void DraftIsSelectiveAndRejectsOverlapsAndStaleInput()
    {
        var other = Card with { Components = [new("Other.exe", Role.Main, "other")] };
        var d = new ComponentDraft(Card, [other], ["b.exe", "B.EXE", "player.exe", "../escape.exe", "z.dll", "OTHER.exe", "bin\\c.exe"], false);
        Assert.True(d.Partial);
        Assert.Equal(3, d.Options.Count);
        Assert.True(d.Options[2].Shared);
        Assert.Throws<InvalidOperationException>(() => d.Preview(Card, 2));
        Assert.Throws<InvalidOperationException>(() => d.Preview(Card, -1));
        Assert.Throws<InvalidOperationException>(() => d.Preview(Card, 0, 0));
        Assert.Throws<InvalidOperationException>(() => d.Preview(Card with { Version = "new" }, 0));
        var next = d.Preview(Card, 0, 1);
        Assert.Equal(2, Card.Components.Length);
        Assert.Equal(4, next.Components.Length);
        Assert.Equal(4, next.Components.Select(c => c.Label).Distinct().Count());
        Assert.Equal(Card.Key, next.Key);
        Assert.Equal(Card.Main, StudyRule.Decode(next.Encode()).Main);
    }
    [Fact]
    public void DraftLimitsApplyToBothDiscoveryAndSelection()
    {
        var d = new ComponentDraft(Card, [], Enumerable.Range(0, 500).Select(i => $"a{i}.exe"), false);
        Assert.True(d.Partial);
        Assert.Equal(32, d.Options.Count);
        Assert.Throws<InvalidOperationException>(() => d.Preview(Card, Enumerable.Range(0, 31).ToArray()));
        Assert.Equal(32, d.Preview(Card, Enumerable.Range(0, 30).ToArray()).Components.Length);
    }
}
