using BTM.Core;
using Xunit;

public sealed class LifeTrackTests
{
    private readonly LifeTrack track = new();
    private string At(long ms, params string[] ids) => track.Observe(ms, ids, ids.Length, false);

    [Fact]
    public void BaselineIsNotAnArrivalAndIdentityIsOpaque()
    {
        string[] sample = ["private-A", "private-a", "private-A"];
        var text = At(0, sample);
        Assert.Contains("先存", text);
        Assert.DoesNotContain("private", text);
        sample[0] = "changed";
        Assert.Equal(At(1, "private-a", "private-A"), At(2, "private-A", "private-a"));
        Assert.Contains("部分", At(3, "private-A"));
        Assert.Contains("再次启动", At(4, "private-a"));
    }

    [Fact]
    public void TokensAreNotTrimmedAndAnUnknownFrameBreaksHandoffEvidence()
    {
        At(0, " ");
        Assert.Contains("新增", At(1, " ", "  "));
        Assert.Contains("未知", track.Observe(2, null, 0, false));
        Assert.Contains("先存", At(3, " "));
        Assert.Contains("新增", At(4, " ", "  "));
        Assert.Contains("转交", At(5, " "));
    }

    [Fact]
    public void InitialSilenceNeverBecomesExitAndHiddenIsStillAlive()
    {
        At(0);
        Assert.DoesNotContain("退出", At(10000));
        Assert.Contains("首次出现", At(10001, "a"));
        Assert.Contains("隐藏", track.Observe(11000, ["a"], 0, false));
        Assert.Contains("不能判定退出", track.Observe(18000, ["a"], 0, false));
        Assert.DoesNotContain("启动", At(19000, "a"));
    }

    [Fact]
    public void OnlyLastDepartureStartsGraceAndReturnRestartsIt()
    {
        At(0, "a", "b");
        Assert.Contains("部分", At(1, "a"));
        Assert.Contains("宽限", At(6000));
        Assert.Contains("宽限", At(10999));
        Assert.Contains("保护", At(11000, "b"));
        At(11001);
        Assert.Contains("宽限", At(16000));
        Assert.Contains("任务是否结束仍未知", At(16001));
        Assert.Contains("再次启动", At(16002, "c"));
    }

    [Fact]
    public void OverlappingShortArrivalsNeedAnOlderSurvivor()
    {
        At(0, "a");
        At(100, "a", "b");
        At(200, "a", "b", "c");
        Assert.Contains("可能转交给旧实例", At(300, "a", "c", "d"));
        Assert.DoesNotContain("转交", At(400, "c", "d"));
        Assert.DoesNotContain("转交", At(500, "d"));
        Assert.DoesNotContain("转交", At(600, "e"));
    }

    [Fact]
    public void SameFramePeersAndLongLivedInstancesAreNotHandoffs()
    {
        At(0, "base");
        At(0, "base", "a", "b");
        Assert.DoesNotContain("转交", At(1, "b"));
        At(2, "b", "c");
        At(3000, "b", "c");
        Assert.DoesNotContain("转交", At(3003, "b"));
        At(4000, "b", "d");
        Assert.DoesNotContain("转交", At(4001));
    }

    [Fact]
    public void RepeatedArrivalHintDoesNotSuppressObservationOrCountStableFrames()
    {
        At(0);
        At(1, "a", "b", "c");
        for (int i = 2; i < 10; i++) Assert.DoesNotContain("限流", At(i, "c", "a", "b"));
        Assert.DoesNotContain("限流", At(10, "d"));
        At(11);
        var hint = At(12, "e");
        Assert.Contains("保护", hint);
        Assert.Contains("仅提示限流", hint);
        Assert.DoesNotContain("限流", At(13, "e"));
        At(18000, "e");
        Assert.DoesNotContain("限流", At(31000, "f"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PauseOrUnknownDropsGraceAndRepeatHistory(bool paused)
    {
        At(0);
        At(1, "a");
        At(2, "b");
        At(3);
        Assert.Contains(paused ? "暂停" : "未知", track.Observe(4, paused ? ["b"] : null, 0, paused));
        Assert.DoesNotContain("退出", At(9000));
        var first = At(9001, "b");
        Assert.Contains("首次出现", first);
        Assert.DoesNotContain("限流", first);
        track.Observe(9002, paused ? [] : null, 0, paused);
        Assert.Contains("先存", At(9003, "b"));
    }

    [Theory]
    [InlineData(99)]
    [InlineData(20101)]
    public void ClockBreakIsNotEvidenceOfExit(long next)
    {
        At(0, "a");
        At(100);
        Assert.Contains("中断", At(next));
        Assert.Contains("首次出现", At(next + 1, "a"));
    }
}
