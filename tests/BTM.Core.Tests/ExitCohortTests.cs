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
    private static ExitCohort Counted() => new(Profile, [], [Root, Child], [Child, Root], 1, 10, new(3, 3));

    [Theory]
    [InlineData(4, 3)]
    [InlineData(3, 2)]
    [InlineData(2, 2)]
    public void RequiresExclusiveOriginalFixtureJob(int total, int active) =>
        Assert.Throws<InvalidDataException>(() => new ExitCohort(Profile, [], [Root, Child], [Root, Child],
            1, 10, new((uint)total, (uint)active)));

    [Fact]
    public void CounterCanOnlyVetoAndCannotReplaceIdentity()
    {
        foreach (var counts in new FixtureJobCounts?[] { null, new(4, 2), new(2, 2), new(3, 3) })
        {
            var c = Counted();
            Assert.Equal(CohortState.Settling, c.ObserveExit(100, 20, Root, 0, [Child], false, new(3, 2)));
            Assert.Equal(CohortState.Retained, c.ObserveExit(5100, 20, Root, 0, [Child], false, counts));
            Assert.Null(c.TakeForReview(5101, [Child], false, new(3, 2)));
        }
        Assert.Equal(CohortState.Retained, Counted().ObserveExit(100, 20, Root, 0, [Child], false));
        Assert.Equal(CohortState.Retained, Counted().ObserveExit(100, 20, Root, 0,
            [Child with { Created = 40 }], false, new(3, 2)));
        Assert.Equal(CohortState.Retained, Start().ObserveExit(100, 20, Root, 0, [Child], false, new(3, 2)));
    }

    [Fact]
    public void FinalHandoffCannotDowngradeOrIgnoreAnInterveningPulse()
    {
        static ExitCohort Candidate()
        {
            var c = Counted();
            Assert.Equal(CohortState.Settling, c.ObserveExit(100, 20, Root, 0, [Child], false, new(3, 2)));
            Assert.Equal(CohortState.ReviewSingle, c.ObserveExit(5100, 20, Root, 0, [Child], false, new(3, 2)));
            Assert.False(c.ActionAuthorized);
            return c;
        }
        var missing = Candidate();
        Assert.Null(missing.TakeForReview(5101, [Child], false));
        Assert.Null(missing.TakeForReview(5102, [Child], false, new(3, 2)));
        Assert.Null(Candidate().TakeForReview(5101, [Child], false, new(4, 2)));
        Assert.Equal(Child, Candidate().TakeForReview(5101, [Child], false, new(3, 2)));
    }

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

    [Fact] public void HelpersOnlyDisappearAndGraceStartsAfterLastHelper()
    {
        var profile = Profile with { Images = [.. Profile.Images, new("tray.exe", "publisher", "tray")] };
        DeskPin[] group = [Root, Child, .. Enumerable.Range(3, 8).Select(id =>
            new DeskPin(id, 21 + id, Root.File, 0)), new(11, 60, "tray.exe", 0)];
        ExitCohort Begin() => new(profile, [], group, group.Reverse().ToArray(), 1, 0);
        var c = Begin();
        Assert.Equal(CohortState.Settling, c.ObserveExit(10, 5, Root, 0, group[1..], false));
        Assert.Equal(CohortState.Settling, c.ObserveExit(5010, 5, Root, 0, [Child, group[^1]], false));
        Assert.Equal(CohortState.Settling, c.ObserveExit(10010, 5, Root, 0, [Child], false));
        Assert.Equal(CohortState.ReviewSingle, c.ObserveExit(15010, 5, Root, 0, [Child], false));
        Assert.Equal(Child, c.TakeForReview(15011, [Child], false));
        foreach (var pin in new[] { group[3], group[3] with { Created = 99 }, Root with { Id = 55 } })
        {
            c = Begin();
            c.ObserveExit(10, 5, Root, 0, [Child], false);
            Assert.Equal(CohortState.Retained, c.ObserveExit(5010, 5, Root, 0, [Child, pin], false));
            Assert.Null(c.TakeForReview(5011, [Child], false));
        }
        Assert.Throws<InvalidDataException>(() => new ExitCohort(profile, [Child], group, group, 1, 0));
    }

    [Fact] public void CoverageLossAndDuplicateGuardsCannotBeRepairedByLaterSnapshots()
    {
        foreach (var c in new[] { Start(), Ready() })
        {
            Assert.Equal(CohortState.Retained, c.Invalidate());
            Assert.Equal(CohortState.Retained, c.ObserveExit(5200, 20, Root, 0, [Child], false));
            Assert.Null(c.TakeForReview(5201, [Child], false));
        }
        DeskPin[] sixty = [Root, Child, .. Enumerable.Range(3, 58).Select(id => new DeskPin(id, 30, Root.File, 0))];
        Assert.False(new ExitCohort(Profile, [], sixty, sixty, 1, 0).ActionAuthorized);
        foreach (DeskPin[] bad in new DeskPin[][] { [.. sixty, new(61, 31, Root.File, 0)],
            [Root, Child, Child with { Id = 3 }], [Root, Child, Root with { Id = 4 }], [Root, Child, Child] })
            Assert.Throws<InvalidDataException>(() => new ExitCohort(Profile, [], bad, bad, 1, 0));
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
