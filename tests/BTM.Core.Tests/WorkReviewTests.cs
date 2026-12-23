using BTM.Core;
using Xunit;
using System.Text.Json;

public sealed class WorkReviewTests
{
    private static readonly ObservedProcess App = new(1, 1, 0, Role.Main, "main", 0, 0, true);
    private static readonly ObservedProcess Job = new(2, 2, 0, Role.Background, "job", 0, 0, false) { Io = new(0, 0) };
    private static StudyPoint At(int s, params ObservedProcess[] items) => new(DateTimeOffset.UnixEpoch.AddSeconds(s), items, true, 0, "1");
    private static WorkReview Review(params StudyPoint[] points)
    {
        var review = new WorkReview();
        foreach (var point in points) review.Add(point);
        return review;
    }
    [Fact]
    public void HiddenAndTrayAreNotExit()
    {
        var r = Review(At(0, App), At(1, App with { Visible = false }));
        Assert.Equal(Turn.WindowHidden, r.Current.Transition);
        Assert.Equal(Presence.Hidden, r.Current.Presence);
        r.Add(At(2, App));
        Assert.Equal(Turn.WindowReturned, r.Current.Transition);
        r.Add(At(3, Job with { Role = Role.Tray }));
        Assert.Equal(Presence.TrayRole, r.Current.Presence);
        Assert.Equal(WorkQuestion.KeepAvailable, r.Current.Question);
    }
    [Fact]
    public void StableEmptyNeedsMainAndTwoSamples()
    {
        var r = Review(At(0), At(5));
        Assert.Equal(Presence.NotSeen, r.Current.Presence);
        r.Add(At(6, App)); r.Add(At(7)); r.Add(At(11));
        Assert.Equal(WorkQuestion.Wait, r.Current.Question);
        r.Add(At(12));
        Assert.Equal(WorkQuestion.NoRegisteredProcess, r.Current.Question);
        r.Add(At(14, Job));
        Assert.Equal(Turn.ComponentReturned, r.Current.Transition);
        r.Add(At(15, App with { Created = 99 }));
        Assert.Equal(Turn.MainReturned, r.Current.Transition);
    }
    [Fact]
    public void SamePidDoesNotTransferActivity()
    {
        var r = Review(At(0, App), At(1, App with { Created = 3, CpuTicks = 88 }));
        Assert.Equal(Turn.MainReplaced, r.Current.Transition);
        Assert.Equal(WorkQuestion.CheckReturn, r.Current.Question);
        Assert.Equal(CounterTrend.Unknown, r.Current.Cpu);
    }
    [Fact]
    public void StableJobCanStillBeWorking()
    {
        var r = Review(At(0, App, Job), At(1, Job), At(6, Job with { Io = new(1, 1) }), At(11, Job with { Io = new(2, 1) }));
        Assert.Equal(Presence.StableBackground, r.Current.Presence);
        Assert.Equal(CounterTrend.Repeated, r.Current.Reads);
        Assert.Equal(CounterTrend.NoIncrease, r.Current.Writes);
        Assert.Equal(WorkQuestion.CheckActivity, r.Current.Question);
    }
    [Fact]
    public void NoGrowthDoesNotProveTaskCompletion()
    {
        var r = Review(At(0, App), At(1, Job), At(6, Job));
        Assert.Equal(WorkQuestion.Wait, r.Current.Question);
        Assert.Equal(CounterTrend.NoIncrease, r.Current.Reads);
    }
    [Fact]
    public void MissingIoDoesNotEraseCpuOrImplyZero()
    {
        var r = Review(At(0, Job), At(5, Job with { Io = null, CpuTicks = 5 }));
        Assert.Equal(CounterTrend.Unknown, r.Current.Reads);
        Assert.Equal(CounterTrend.Increase, r.Current.Cpu);
        Assert.Equal(WorkQuestion.CheckActivity, r.Current.Question);
        r.Add(At(10, Job with { CpuTicks = 5 }));
        Assert.Equal(WorkQuestion.Verify, r.Current.Question);
    }
    [Fact]
    public void SetOrderDoesNotMatterButTurnoverBreaksTrend()
    {
        var other = Job with { Id = 3, Created = 3 };
        var r = Review(At(0, Job, other), At(5, other, Job with { CpuTicks = 1 }));
        Assert.Equal(CounterTrend.Increase, r.Current.Cpu);
        r.Add(At(10, Job with { CpuTicks = 2 }));
        Assert.Equal(CounterTrend.Unknown, r.Current.Cpu);
    }
    [Fact]
    public void InvalidFramesResetEvidence()
    {
        var prior = Job with { CpuTicks = 50, Io = new(100, 200) };
        foreach (var bad in new[] { At(5, prior, prior), At(5, prior with { Role = Role.Main }), At(5, prior with { Label = "changed" }),
            At(5, prior with { Created = long.MaxValue }), At(5, prior with { Io = new(99, 200) }), At(5, prior with { Io = new(100, 199) }),
            At(5, prior with { CpuTicks = 49 }), At(5) with { Version = "2" }, At(5) with { Complete = false }, At(0), At(21) })
        {
            var r = Review(At(0, App, prior), bad);
            Assert.Equal(Presence.Unknown, r.Current.Presence);
            Assert.Equal(0, r.Frames);
            r.Add(At(23, App));
            Assert.Equal(Turn.None, r.Current.Transition);
        }
    }
    [Fact]
    public void VersionChangeAndPauseCutTheSeries()
    {
        var s = new StudySeries { ExpectedVersion = "1" };
        s.Add(At(0, App)); s.Add(At(5) with { Version = "2" }); s.Add(At(10) with { Version = "2" });
        Assert.Equal(Presence.Unknown, s.Work.Current.Presence);
        s.Add(At(15, App)); s.BreakContinuity(); s.Add(At(20)); s.Add(At(25));
        Assert.Equal(Presence.NotSeen, s.Work.Current.Presence);
    }
    [Fact]
    public void ByteCountsStayOutOfJson()
    {
        var item = Job with { Io = new(987654321, 777777777) };
        Assert.DoesNotContain("987654321", JsonSerializer.Serialize(item));
        Assert.DoesNotContain("777777777", JsonSerializer.Serialize(Review(At(0, Job), At(5, item)).Current));
    }
}
