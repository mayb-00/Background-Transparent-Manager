using BTM.Core;
using Xunit;

public sealed class ActivationTrackTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;
    private static TimeSpan Ms(int n) => TimeSpan.FromMilliseconds(n);
    private static ObservedProcess App(int ms, int id = 1) => new(id, Start.AddMilliseconds(ms).UtcTicks, 0, Role.Main, "App", 0, 0, true);
    private static StudyPoint At(int ms, params ObservedProcess[] processes) => new(Start.AddMilliseconds(ms), processes, true, 0, "1");
    private static ActivationTrack Empty()
    {
        var track = new ActivationTrack("1");
        Assert.Equal(ActivationChange.Idle, track.Observe(At(0), Ms(0)));
        return track;
    }
    [Fact]
    public void NameHintAloneIsNotAnArrival()
    {
        var track = Empty();
        Assert.Equal(WakeReason.NameHint, track.Request(Ms(500), true, false));
        Assert.Null(track.AnchorId);
        Assert.Equal(ActivationChange.None, track.Observe(At(600), Ms(600)));
        Assert.True(track.Armed(Ms(610)));
        Assert.False(track.Waiting(Ms(610)));
        Assert.Equal(WakeReason.None, track.Request(Ms(1499), true, false));
        Assert.Equal(WakeReason.NameHint, track.Request(Ms(1500), true, false));
        Assert.Equal(ActivationChange.Appeared, track.Observe(At(1600, App(1100)), Ms(1600)));
        Assert.Equal(Ms(500), track.SampleDelay);
        Assert.False(track.Armed(Ms(1700)));
        Assert.Equal(WakeReason.InstanceExit, track.Request(Ms(1710), false, true));
    }
    [Fact]
    public void RepeatedFalseHintsAreBoundedButRegularObservationsContinue()
    {
        var t = Empty();
        for (int i = 1; i <= 15; i++)
        {
            t.Request(Ms(i * 1000), true, false);
            t.Observe(At(i * 1000), Ms(i * 1000));
        }
        Assert.Equal(12, t.Requests);
        Assert.False(t.Waiting(Ms(17000)));
        Assert.Equal(ActivationChange.Appeared, t.Observe(At(20000, App(19000)), Ms(20000)));
    }
    [Fact]
    public void FirstWindowDoesNotExtendOnEachSample()
    {
        var t = Empty();
        for (int i = 5000; i < 90000; i += 5000) t.Observe(At(i), Ms(i));
        Assert.True(t.Waiting(Ms(89999)));
        Assert.False(t.Waiting(Ms(90000)));
        Assert.Equal(WakeReason.None, t.Request(Ms(90000), true, false));
    }
    [Fact]
    public void ReopenRevokesOldEmptyInference()
    {
        var t = Empty();
        t.Observe(At(500, App(100)), Ms(500));
        Assert.Equal(ActivationChange.MainGone, t.Observe(At(700), Ms(700)));
        Assert.Null(t.AnchorId);
        Assert.True(t.Armed(Ms(10699)));
        Assert.False(t.Armed(Ms(10700)));
        Assert.Equal(ActivationChange.Reopened, t.Observe(At(1100, App(990)), Ms(1100)));
        Assert.Equal(ActivationChange.Replaced, t.Observe(At(1500, App(1300)), Ms(1500)));
    }
    [Fact]
    public void ExistingAndPriorBackgroundAreSeparate()
    {
        var t = new ActivationTrack("1");
        var old = App(-1, 22) with { Role = Role.Background };
        t.Observe(At(0, old), Ms(0));
        Assert.Equal(ActivationChange.WithBackground, t.Observe(At(500, old, App(100)), Ms(500)));
        var active = new ActivationTrack("1");
        Assert.Equal(ActivationChange.Existing, active.Observe(At(0, App(-1)), Ms(0)));
        Assert.Null(active.SampleDelay);
    }
    [Fact]
    public void AmbiguousRootDoesNotEnableExitAccelerator()
    {
        var t = Empty();
        t.Observe(At(500, App(100), App(200, 2)), Ms(500));
        Assert.Null(t.AnchorId);
        Assert.False(t.Waiting(Ms(510)));
        Assert.Equal(WakeReason.None, t.Request(Ms(510), false, true));
        t.Observe(At(1000, App(100), App(600, 3) with { Parent = 1 }), Ms(1000));
        Assert.Equal(1, t.AnchorId);
        Assert.Equal(ActivationChange.None, t.Change);
    }
    [Fact]
    public void BrokenEvidenceDisarmsAndLaterNotificationsCannotRearm()
    {
        foreach (var bad in new[] { At(500) with { Complete = false }, At(500) with { Version = "2" }, At(500, App(600)),
            At(500, App(-10)), At(500, App(250), App(320)), At(0), At(-1), At(20001), At(500, App(1, 0)) })
        {
            var t = Empty();
            Assert.Equal(ActivationChange.Interrupted, t.Observe(bad, Ms(500)));
            Assert.Equal(WakeReason.None, t.Request(Ms(600), true, true));
            Assert.Equal(ActivationChange.Interrupted, t.Observe(At(1000, App(800)), Ms(1000)));
            Assert.Null(t.AnchorId);
        }
    }
    [Fact]
    public void RealMatchDoesNotThrottleSubsequentReopen()
    {
        var t = Empty();
        Assert.Equal(WakeReason.NameHint, t.Request(Ms(500), true, false));
        t.Observe(At(530, App(300)), Ms(530));
        Assert.Equal(WakeReason.InstanceExit, t.Request(Ms(620), false, true));
        t.Observe(At(660), Ms(660));
        Assert.Equal(WakeReason.NameHint, t.Request(Ms(1160), true, false));
        Assert.Equal(ActivationChange.Reopened, t.Observe(At(1190, App(750)), Ms(1190)));
    }
    [Theory]
    [InlineData("桌面")]
    [InlineData("任务栏")]
    [InlineData("开始菜单")]
    [InlineData("系统搜索")]
    [InlineData("关联文件")]
    [InlineData("外部链接")]
    [InlineData("其他应用")]
    public void SameSamplesNeverAuthenticateASelectedRoute(string declared)
    {
        var window = new ActivationWindow(Start, declared);
        var point = At(510, App(220) with { Source = ParentHint.Shell });
        Assert.Equal(ActivationChange.Appeared, Empty().Observe(point, Ms(510)));
        Assert.Contains("实际入口未核实", window.Observe(point));
        var manager = new ActivationWindow(Start, declared);
        Assert.Contains("冲突", manager.Observe(At(510, App(220) with { Source = ParentHint.Manager })));
    }
    [Fact]
    public void ClockDivergenceOrExplicitStopCancelsBothHints()
    {
        var t = Empty();
        Assert.Equal(ActivationChange.Interrupted, t.Observe(At(8000), Ms(500)));
        t = Empty(); t.Observe(At(500, App(200)), Ms(500)); t.Stop();
        Assert.Null(t.AnchorId);
        Assert.Equal(WakeReason.None, t.Request(Ms(700), true, true));
    }
}
