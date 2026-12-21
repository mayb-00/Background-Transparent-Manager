using Xunit;

namespace BTM.Core.Tests;

[Trait("Case", "STOP-02")]
public sealed class LockProbeTests
{
    [Fact]
    public async Task UnlockedByDefaultAndUnsolicitedUnlockCannotStartSample()
    {
        Assert.False(new SessionRule("settings", "stage", [], []).ObserveLockPair);
        using var probe = new LockProbe(default);
        probe.Unlock();
        await probe.Record(Task.CompletedTask, () => throw new Exception(), _ => Assert.Fail());
        probe.Lock();
        var events = new List<string>();
        var pending = probe.Record(new TaskCompletionSource().Task, () => true, events.Add);
        Assert.False(pending.IsCompleted);
        probe.Unlock();
        await pending.WaitAsync(TimeSpan.FromSeconds(3));
        await probe.Record(Task.CompletedTask, () => false, events.Add);
        Assert.Equal(["lock-probe pair-present"], events);
    }

    [Theory]
    [InlineData("exit", "pair-ended")]
    [InlineData("disconnect", "interrupted")]
    [InlineData("twice", "interrupted")]
    [InlineData("owner", "interrupted")]
    public async Task InterruptedBeforeUnlockNeverSamples(string action, string expected)
    {
        using var owner = new CancellationTokenSource();
        using var probe = new LockProbe(owner.Token);
        var exit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        probe.Lock();
        int scans = 0;
        string? result = null;
        var pending = probe.Record(exit.Task, () => { scans++; return true; }, value => result = value);
        switch (action)
        {
            case "exit": exit.SetResult(); break;
            case "disconnect": probe.Interrupt(); break;
            case "twice": probe.Lock(); break;
            case "owner": owner.Cancel(); break;
        }
        await pending.WaitAsync(TimeSpan.FromSeconds(3));
        probe.Unlock();
        Assert.Equal(0, scans);
        Assert.Equal("lock-probe " + expected, result);
    }

    [Theory]
    [InlineData("exit", "pair-ended")]
    [InlineData("interrupt", "interrupted")]
    [InlineData("error", "unavailable")]
    [InlineData("changed", "mismatch")]
    [InlineData("unlock", "interrupted")]
    public async Task UnlockDoesNotOverrideAnInFlightVeto(string action, string expected)
    {
        using var probe = new LockProbe(default);
        var exit = new TaskCompletionSource();
        probe.Lock();
        probe.Unlock();
        string? result = null;
        await probe.Record(exit.Task, () =>
        {
            switch (action)
            {
                case "exit": exit.SetResult(); break;
                case "interrupt": probe.Interrupt(); break;
                case "unlock": probe.Unlock(); break;
                case "error": throw new InvalidOperationException();
            }
            return action != "changed";
        }, value => result = value);
        Assert.Equal("lock-probe " + expected, result);
    }
}
