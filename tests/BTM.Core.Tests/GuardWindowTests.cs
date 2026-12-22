using Xunit;

namespace BTM.Core.Tests;

public sealed class GuardWindowTests
{
    private sealed class Clock : TimeProvider
    {
        public int Seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddSeconds(Seconds);
    }
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;
    private static readonly Change Entry = new(Slot.Login, new("original", "a"), new("absent", "a"));
    [Fact]
    public void RequiresTwoStableSamplesAndCanOnlyFireOnce()
    {
        var clock = new Clock();
        var guard = new GuardWindow(Start, clock);
        Assert.False(guard.Check(Start, []));
        Assert.False(guard.Check(Start, [Entry]));
        clock.Seconds = 4;
        Assert.False(guard.Check(Start, [Entry]));
        clock.Seconds = 6;
        Assert.True(guard.Check(Start, [Entry]));
        Assert.Throws<InvalidOperationException>(() => guard.Check(Start, [Entry]));
    }
    [Theory]
    [InlineData("timeout")]
    [InlineData("changed")]
    [InlineData("transaction")]
    [InlineData("task")]
    [InlineData("multiple")]
    [InlineData("vanished")]
    public void AConflictIsTerminal(string what)
    {
        var clock = new Clock();
        var guard = new GuardWindow(Start, clock);
        Assert.False(guard.Check(Start, [Entry]));
        clock.Seconds = what == "timeout" ? 1800 : 6;
        Change[] items = what switch
        {
            "task" => [Entry with { Slot = Slot.Scheduled }],
            "multiple" => [Entry, Entry],
            "changed" => [Entry with { Before = new("other", "a") }],
            "vanished" => [],
            _ => [Entry]
        };
        Assert.Throws<InvalidOperationException>(() => guard.Check(what == "transaction" ? Start.AddTicks(1) : Start, items));
        Assert.Throws<InvalidOperationException>(() => guard.Check(Start, [Entry]));
    }
    [Fact]
    public void SamplingDoesNotResetExternalCountdownOrProveSelectedEntry()
    {
        var window = new ActivationWindow(Start, "任务栏");
        Assert.Equal("任务栏", window.Source);
        Assert.Equal(90, window.Remaining(Start));
        for (int i = 5; i <= 85; i += 5)
        {
            Assert.Null(window.Observe(new(Start.AddSeconds(i), [], true, 0, "1")));
            Assert.Equal(90 - i, window.Remaining(Start.AddSeconds(i)));
        }
        Assert.Equal(1, window.Remaining(Start.AddMilliseconds(89999)));
        Assert.Equal(0, window.Remaining(Start.AddSeconds(90)));
        Assert.Contains("超时", window.Observe(new(Start.AddSeconds(90), [], true, 0, "1")));
        Assert.Null(window.Observe(new(Start.AddSeconds(91), [], true, 0, "1")));
    }

    [Fact]
    public void ExternalLabelsRequireAnObservedFreshMainAndDoNotClaimProvenance()
    {
        var window = new ActivationWindow(Start, "文件关联");
        var main = new ObservedProcess(99, Start.AddSeconds(6).UtcTicks, 1, Role.Main, "app", 20, 12, true);
        Assert.Null(window.Observe(new(Start.AddSeconds(5), [], true, 0, "1")));
        var point = new StudyPoint(Start.AddSeconds(10), [main], true, 0, "1");
        var evidence = window.Observe(point);
        Assert.Contains("仅为时间线索", evidence);
        Assert.Contains("实际入口未核实", evidence);
        Assert.Equal(0, window.Remaining(point.At));
        Assert.Null(window.Observe(point));
        foreach (var bad in new[] { point with { Complete = false }, point with { At = Start.AddSeconds(21) },
            point with { Processes = [main with { Source = ParentHint.Manager }] }, point with { Processes = [main with { Created = Start.UtcTicks }] },
            point with { Processes = [main with { Role = Role.Background }] } })
            Assert.DoesNotContain("文件关联", new ActivationWindow(Start, "文件关联").Observe(bad));
    }
}
