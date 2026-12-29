using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class ObservationHistoryTests
{
    [Fact]
    public void HistoryBelongsToOneWindowAndIsReplacedEvenOnFailure()
    {
        var history = new ObservationHistory();
        var ended = new DateTimeOffset(2026, 4, 5, 6, 7, 8, TimeSpan.Zero);
        Assert.Null(history.Details);
        history.Record("甲", true, ended, "已撤销连续复查。");
        Assert.Equal("甲", history.Target);
        Assert.Contains("连续复查", history.Details);
        Assert.Contains("轮数不是清理次数", history.Details);
        Assert.Contains("06:07:08", history.Details);
        Assert.Null(new ObservationHistory().Details);
        history.Record("乙", false, ended.AddMinutes(1), ObservationHistory.Result("incomplete", null));
        Assert.Equal("乙", history.Target);
        Assert.DoesNotContain("甲", history.Details);
        Assert.DoesNotContain("撤销", history.Details);
        Assert.DoesNotContain("计数规则", history.Details);
        Assert.Contains("单次静候", history.Details);
        Assert.Contains("未能确认", history.Details);
        Assert.Contains("不是当前状态", history.Details);
    }

    [Theory]
    [InlineData(ObservationMode.Guided, "引导退出")]
    [InlineData(ObservationMode.Following, "用后跟随")]
    [InlineData(ObservationMode.Quiet, "单次静候")]
    [InlineData(ObservationMode.Interval, "间隔复查")]
    [InlineData(ObservationMode.Continuous, "连续复查")]
    public void KeepsOriginalTargetAndObservationMode(ObservationMode mode, string label)
    {
        var history = new ObservationHistory();
        history.Record("初始应用", mode, DateTimeOffset.UnixEpoch, "未确认退出");
        Assert.Contains("初始应用 · " + label, history.Details);
        Assert.Contains("未确认退出", history.Details);
        Assert.Contains("不能据此结束进程", history.Details);
    }

    [Fact]
    public void PartialAndReappearanceAreNotCleanExitOrPermission()
    {
        DeskPin a = new(1, 10, "a", 0), b = new(2, 20, "b", 0);
        var partial = new ExitFollowup([a, b]);
        partial.Observe(0, [b]);
        var survivor = partial.Observe(5100, [b]);
        Assert.False(survivor.ActionAuthorized);
        Assert.Contains("仍有 1 个原实例", ObservationHistory.Result(survivor.State, 1));
        var again = new ExitFollowup([a]);
        again.Observe(0, []);
        var seen = again.Observe(5100, [b]);
        Assert.False(seen.ActionAuthorized);
        Assert.Contains("又观察到", ObservationHistory.Result(seen.State, 1));
    }

    [Theory]
    [InlineData("remaining", 0)]
    [InlineData("reappeared", null)]
    [InlineData("twice-empty", 1)]
    [InlineData("retain-changed", 2)]
    public void InconsistentEvidenceFallsBack(string state, int? count) =>
        Assert.Contains("未能确认", ObservationHistory.Result(state, count));
}
