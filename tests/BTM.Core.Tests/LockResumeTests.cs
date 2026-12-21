using Xunit;

namespace BTM.Core.Tests;

[Trait("Case", "STOP-02")]
public sealed class LockResumeTests
{
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public void ResumeRequiresSeparateOptInAndCannotMixWithSampling()
    {
        var rule = new SessionRule("settings.json", "stage.exe", [], []);
        Assert.False(rule.AllowLockResume);
        Assert.False(rule.ExtendedLockWait);
        Assert.Throws<InvalidDataException>(() => (rule with { ExtendedLockWait = true }).Validate(null!));
        var invalid = rule with { AllowLockResume = true };
        Assert.Throws<InvalidDataException>(() => invalid.Validate(null!));
        var mixed = invalid with { AllowPreservedStart = true, ObserveLockPair = true };
        Assert.Throws<InvalidDataException>(() => mixed.Validate(null!));
    }

    [Fact]
    public async Task OnlyOneLockDuringActiveWaitCanResumeAndExitIsStillRequired()
    {
        var gate = new LockResume();
        var exit = Signal();
        var resumed = Signal();
        int calls = 0;
        Assert.False(gate.TryPause());
        var wait = gate.WaitForExit(exit.Task, () => ++calls == 1, step =>
        {
            if (step == "lock-resume continued") resumed.SetResult();
        }, default);
        gate.Unlock();
        Assert.True(gate.TryPause());
        Assert.False(gate.TryPause());
        Assert.False(wait.IsCompleted);
        Assert.Equal(0, calls);
        gate.Unlock();
        await resumed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(gate.TryPause());
        Assert.False(wait.IsCompleted);
        exit.SetResult();
        Assert.True(await wait);
        Assert.Equal(1, calls);
        Assert.False(gate.TryPause());
        await Assert.ThrowsAsync<InvalidOperationException>(() => gate.WaitForExit(exit.Task, () => true, _ => { }, default));
    }

    [Fact]
    public async Task OnlySuccessfulResumeReportsOneSplitEvenAfterDuplicateUnlock()
    {
        var gate = new LockResume();
        var exit = Signal();
        var events = new List<string>();
        var wait = gate.WaitForExit(exit.Task, () => true, step =>
        {
            events.Add(step);
            if (step == "lock-resume continued") exit.SetResult();
        }, default);
        Assert.True(gate.TryPause());
        gate.Unlock();
        gate.Unlock();
        Assert.True(await wait.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(4, events.Count);
        Assert.Equal("lock-resume continued", events[2]);
        Assert.Matches(@"^lock-timing waitMs=[0-9]{1,5} recheckMs=[0-9]{1,5} limitSec=60$", events[3]);
    }

    [Theory]
    [InlineData(false, 60)]
    [InlineData(true, 180)]
    public async Task CannotExtendAnExistingGatePastItsDisclosedLimit(bool extended, int seconds)
    {
        var gate = new LockResume(extended);
        Assert.Equal(seconds, gate.LimitSeconds);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => gate.WaitForExit(Signal().Task,
            () => true, _ => { }, default, TimeSpan.FromSeconds(seconds + 1)));
    }

    [Fact]
    public async Task QueryTimeoutIsNotEvidenceOfMissingUnlock()
    {
        var gate = new LockResume(true);
        var events = new List<string>();
        var wait = gate.WaitForExit(Signal().Task, () => throw new TimeoutException(), events.Add, default);
        Assert.True(gate.TryPause());
        gate.Unlock();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal("lock-resume query-timeout", events.Last());
        Assert.DoesNotContain("lock-timeout no-unlock", events);
    }

    [Fact]
    public async Task OrdinaryExitDoesNotCallVerifierOrArmAnotherRound()
    {
        var gate = new LockResume();
        Assert.False(await gate.WaitForExit(Task.CompletedTask, () => throw new Exception(), _ => { }, default));
        Assert.False(gate.TryPause());
        Assert.False(gate.StoppedOnLock);
    }

    [Theory]
    [InlineData("ended")]
    [InlineData("cancelled")]
    [InlineData("mismatch")]
    [InlineData("exception")]
    [InlineData("cancel-inside")]
    [InlineData("exit-inside")]
    [InlineData("timeout")]
    public async Task NoFallThroughToExitReviewOnConflict(string mode)
    {
        var gate = new LockResume();
        var exit = Signal();
        using var parent = new CancellationTokenSource();
        var events = new List<string>();
        var wait = gate.WaitForExit(exit.Task, () =>
        {
            if (mode == "exit-inside") exit.SetResult();
            if (mode == "cancel-inside") parent.Cancel();
            if (mode == "exception") throw new InvalidOperationException();
            return mode != "mismatch";
        }, events.Add, parent.Token, mode == "timeout" ? TimeSpan.FromMilliseconds(50) : null);
        Assert.True(gate.TryPause());
        if (mode == "ended") exit.SetResult();
        if (mode == "cancelled") parent.Cancel();
        if (mode != "timeout") gate.Unlock();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait.WaitAsync(TimeSpan.FromSeconds(3)));
        gate.Unlock();
        Assert.False(gate.TryPause());
        Assert.DoesNotContain("lock-resume continued", events);
        Assert.DoesNotContain(events, x => x.StartsWith("lock-timing", StringComparison.Ordinal));
        if (mode != "cancelled") Assert.True(gate.StoppedOnLock);
        if (mode == "timeout") Assert.Contains("lock-timeout no-unlock", events);
    }

    [Fact]
    public async Task ConcurrentExitAndPauseNeverReportSuccessfulContinuationWithoutUnlock()
    {
        for (int i = 0; i < 64; i++)
        {
            var gate = new LockResume();
            var exit = Signal();
            var wait = gate.WaitForExit(exit.Task, () => throw new Exception(), _ => { }, default);
            var pause = Task.Run(gate.TryPause);
            exit.SetResult();
            if (await pause) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
            else Assert.False(await wait);
        }
    }
}
