using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class ExitCohortTests
{
    private static readonly OfflineProfile Profile = new("demo", "Demo", "Demo", "1", "1", "guide", "", "child.exe",
        [new("main.exe", "publisher", "main"), new("child.exe", "publisher", "child")], "map", "study", "1");
    private static readonly DeskPin Root = new(1, 20, "main.exe", 88, 5);
    private static readonly DeskPin Child = new(2, 25, "child.exe", 0, 0, 1);
    private static ExitCohort Start() => new(Profile, [], [Root, Child], [Child, Root], 1, 10);
    private static ExitCohort Ready()
    {
        var c = Start();
        Assert.False(c.ActionAuthorized);
        Assert.Equal(CohortState.Settling, c.ObserveExit(100, 20, Root, 0, [Child], false));
        Assert.Equal(CohortState.Settling, c.ObserveExit(5099, 20, Root, 0, [Child], false));
        Assert.Equal(CohortState.ReviewSingle, c.ObserveExit(5100, 20, Root, 0, [Child], false));
        return c;
    }

    [Fact] public void RejectsForeignOrUnstableStartingGroup()
    {
        DeskPin[] group = [Root, Child];
        Assert.Throws<InvalidDataException>(() => new ExitCohort(Profile, [Child], group, group, 1, 10));
        Assert.Throws<InvalidDataException>(() => new ExitCohort(Profile, [], group, group, 3, 10));
        foreach (var other in new[] { Child with { Parent = 0 }, Child with { Created = Root.Created }, Child with { Parent = 3 } })
        {
            DeskPin[] changed = [Root, other];
            Assert.Throws<InvalidDataException>(() => new ExitCohort(Profile, [], group, changed, 1, 10));
            Assert.Throws<InvalidDataException>(() => new ExitCohort(Profile, [], changed, changed, 1, 10));
        }
    }

    [Fact] public void OnlyExactCleanExitCanAdvance()
    {
        foreach (var pin in new DeskPin?[] { null, Child, Root with { Window = 0 }, Root with { Created = 18 } })
            Assert.Equal(CohortState.Retained, Start().ObserveExit(20, 20, pin, 0, [Child], false));
        foreach (int? status in new int?[] { null, -1, 259 })
            Assert.Equal(CohortState.Retained, Start().ObserveExit(20, 20, Root, status, [Child], false));
        foreach (var t in new long[] { 9, 90010, long.MaxValue })
            Assert.Equal(CohortState.Retained, Start().ObserveExit(t, 20, Root, 0, [Child], false));
        Assert.Equal(CohortState.Retained, Start().ObserveExit(20, 20, Root, 0, [Child], true));
        var c = Start();
        c.ObserveExit(20, 20, Root, 0, [Child], false);
        Assert.Equal(CohortState.Settling, c.ObserveExit(5020, 20, Root, 0, [], false));
        Assert.Equal(CohortState.AlreadyEmpty, c.ObserveExit(10020, 20, Root, 0, [], false));
        Assert.Null(c.TakeForReview(10021, [Child], false));
    }

    [Fact] public void RecheckVetoIsFinal()
    {
        foreach (var pins in new DeskPin[]?[] { null, [], [Root, Child], [Child with { Created = 28 }], [Child with { Parent = 0 }] })
        {
            var c = Ready();
            Assert.Null(c.TakeForReview(5100, pins, false));
            Assert.Null(c.TakeForReview(5101, [Child], false));
        }
        var cancelled = Ready();
        Assert.Equal(CohortState.Revoked, cancelled.Revoke());
        Assert.Null(cancelled.TakeForReview(5100, [Child], false));
        Assert.Null(Ready().TakeForReview(5100, [Child], true));
        Assert.Null(Ready().TakeForReview(5099, [Child], false));
        Assert.Null(Ready().TakeForReview(6100, [Child], false));
        Assert.Equal(Child, Ready().TakeForReview(6099, [Child], false));
    }

    [Fact] public void RejectsStaleOrSubstitutedSignalAndLongSamplingHoles()
    {
        foreach (long signal in new[] { 9, 19, 1521 })
            Assert.Equal(CohortState.Retained, Start().ObserveExit(1520, signal, Root, 0, [Child], false));
        foreach (long gap in new[] { 6499, 6500, 6501, 81000 })
        {
            var c = Start();
            Assert.Equal(CohortState.Settling, c.ObserveExit(1520, 20, Root, 0, [Child], false));
            Assert.Equal(gap <= 6500 ? CohortState.ReviewSingle : CohortState.Retained,
                c.ObserveExit(1520 + gap, 20, Root, 0, [Child], false));
        }
        var swapped = Start();
        swapped.ObserveExit(40, 20, Root, 0, [Child], false);
        Assert.Equal(CohortState.Retained, swapped.ObserveExit(5100, 21, Root, 0, [Child], false));
    }

    [Fact] public void RevokeAndTakeHaveOneWinner()
    {
        for (int i = 0; i < 32; i++)
        {
            var c = Ready();
            CohortState status = default;
            DeskPin? handoff = null;
            Parallel.Invoke(() => status = c.Revoke(), () => handoff = c.TakeForReview(5101, [Child], false));
            Assert.Equal(handoff == null ? CohortState.Revoked : CohortState.Spent, status);
            Assert.Null(c.TakeForReview(5102, [Child], false));
        }
    }

    [Fact] public void ParallelHandoffIsSingleUse()
    {
        var c = Ready();
        var results = Enumerable.Range(0, 32).AsParallel().Select(_ => c.TakeForReview(5101, [Child], false)).ToArray();
        Assert.Equal(Child, Assert.Single(results, x => x != null));
        Assert.Equal(CohortState.Spent, c.Revoke());
        Assert.False(c.ActionAuthorized);
    }
}
