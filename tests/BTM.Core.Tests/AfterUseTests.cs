using BTM.Core;
using Xunit;

public sealed class AfterUseTests
{
    private static readonly StudyRule Card = new(1, "Demo", "Demo", "Fixture", "1",
        [new("main.exe", Role.Main, "Main"), new("tray.exe", Role.Tray, "Tray"), new("worker.exe", Role.Background, "Worker")], []);
    private static readonly ObservedProcess Main = new(1, 100, 0, Role.Main, "Main", 0, 0, false);
    private static readonly ObservedProcess Tray = new(2, 110, 0, Role.Tray, "Tray", 0, 0, false);
    private static readonly ObservedProcess Worker = new(3, 120, 1, Role.Background, "Worker", 2097152, 0, false);
    private readonly LifecycleTrace trace = new(Card);
    private StudyPoint Frame(int second, params ObservedProcess[] items) => new(DateTimeOffset.UnixEpoch.AddSeconds(second), items, true, 0, "1");
    private AfterUseReport See(int second, params ObservedProcess[] items)
    {
        var point = Frame(second, items);
        trace.Add(point);
        return trace.Inspect(Card, [], point)!.AfterUse!;
    }

    [Fact]
    public void HiddenMainOrTrayDoesNotStartClock()
    {
        Assert.Equal(AfterUsePhase.NoBaseline, See(0, Worker).Phase);
        Assert.Equal(AfterUsePhase.InUse, See(5, Main, Tray, Worker).Phase);
        Assert.Equal(AfterUsePhase.TrayPresent, See(10, Tray, Worker).Phase);
        Assert.Equal(AfterUsePhase.Recheck, See(20, Worker).Phase);
        Assert.Equal(AfterUsePhase.Recheck, See(24, Worker).Phase);
        Assert.Equal(new AfterUseReport(AfterUsePhase.Background, 3, 1, 0, 0, 0, 0, 2), See(25, Worker));
    }

    [Fact]
    public void WindowsAreHintsAndLaterInstancesNeverInheritOriginalIdentity()
    {
        var visible = Worker with { Visible = true };
        See(0, Main, visible);
        Assert.Equal(0, See(1, visible).NewWindowHints);
        See(3, Worker);
        Assert.Equal(1, See(6, visible).NewWindowHints);
        Assert.Equal(1, See(8, visible).NewWindowHints);
        var next = visible with { Created = 220 };
        var report = See(10, next);
        Assert.Equal(new AfterUseReport(AfterUsePhase.Background, 5, 0, 1, 1, 2, 0, 2), report);
        Assert.DoesNotContain("PrivateMiB", System.Text.Json.JsonSerializer.Serialize(report));
        Assert.Equal(0, See(11, Worker).Original);
    }

    [Fact]
    public void ANewArrivalOrLastDepartureRestartsStabilityAndReopenClearsCounts()
    {
        See(0, Main, Worker); See(2, Worker);
        Assert.Equal(AfterUsePhase.Recheck, See(10).Phase);
        Assert.Equal(AfterUsePhase.Clear, See(15).Phase);
        Assert.Equal(new AfterUseReport(AfterUsePhase.Recheck, 4, 0, 1, 0, 0, 1, 2), See(16, Worker));
        Assert.Equal(AfterUsePhase.Background, See(21, Worker).Phase);
        Assert.Equal(0, See(23, Main).Reappearances);
        See(24); Assert.Equal(0, See(30).Later);
        See(31, Tray); Assert.Equal(AfterUsePhase.NoBaseline, See(33, Worker).Phase);
    }

    [Fact]
    public void GapsAndInvalidIdentityDiscardTheWholeInterval()
    {
        foreach (var broken in new[] {Frame(8) with { Complete = false }, Frame(8) with { Version = "2" },
            Frame(8, Worker, Worker), Frame(8, Worker with { Parent = 9 }), Frame(4), Frame(30)})
        {
            trace.Break(); See(0, Main, Worker); See(5, Worker);
            trace.Add(broken);
            Assert.Null(trace.Inspect(Card, [], broken));
            Assert.Equal(AfterUsePhase.NoBaseline, See(40, Worker).Phase);
        }
    }
}
