using System.Diagnostics;
using BTM.App;
using Xunit;

namespace BTM.Core.Tests;

public class ExitTimingTests
{
    [Theory, Trait("Case", "EXIT-03"), Trait("Case", "REOPEN-02")]
    [InlineData(0, 6000)]
    [InlineData(4000, 6000)]
    [InlineData(4001, 6001)]
    [InlineData(5999, 7999)]
    [InlineData(8000, 10000)]
    public void NaturalExitStillNeedsBothProtectionAndSettling(int at, int earliest)
    {
        Assert.Equal(TimeSpan.FromMilliseconds(earliest), ExitTiming.NaturalDeadline(TimeSpan.FromMilliseconds(at)));
    }

    [Fact, Trait("Case", "EXIT-06")]
    public async Task ImmediatePreferenceAndFaultedPromptsDoNotStartScans()
    {
        static void Unexpected() => throw new InvalidOperationException("unexpected callback");
        Assert.Equal(ExitResponse.KeepByPreference, await ExitTiming.WatchPrompt(
            Task.FromResult(ExitResponse.KeepByPreference), Unexpected, Unexpected));
        await Assert.ThrowsAsync<TimeoutException>(() => ExitTiming.WatchPrompt(
            Task.FromException<ExitResponse>(new TimeoutException()), Unexpected, Unexpected));
    }

    [Fact, Trait("Case", "REOPEN-04"), Trait("Case", "EXIT-05")]
    public async Task PromptConflictDrainsEvenLateConsentBeforeReleasingPins()
    {
        var answer = new TaskCompletionSource<ExitResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dismissed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var conflict = new InvalidOperationException("fixture inventory changed");
        var result = ExitTiming.WatchPrompt(answer.Task, () => throw conflict, () => dismissed.SetResult());
        await dismissed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(result.IsCompleted);
        answer.SetResult(ExitResponse.Confirmed);
        Assert.Same(conflict, await Assert.ThrowsAsync<InvalidOperationException>(() => result));
    }

    [Fact, Trait("Case", "EXIT-02")]
    public async Task CleanPromptScanDoesNotReplaceUserChoice()
    {
        var answer = new TaskCompletionSource<ExitResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        int checks = 0;
        var result = ExitTiming.WatchPrompt(answer.Task, () =>
        {
            checks++;
            answer.SetResult(ExitResponse.Keep);
        }, () => throw new Exception("unexpected dismissal"));
        Assert.Equal(ExitResponse.Keep, await result.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(1, checks);
    }

    [Theory, Trait("Case", "REOPEN-02")]
    [InlineData(0, 3000)]
    [InlineData(2000, 4000)]
    [InlineData(4000, 5000)]
    [InlineData(4001, null)]
    [InlineData(6000, null)]
    [InlineData(7000, null)]
    public void AdditionalCheckUsesOnlyRemainingProtection(int elapsed, int? expected)
    {
        var at = ExitTiming.Checkpoint(TimeSpan.FromMilliseconds(elapsed));
        Assert.Equal(expected, (int?)at?.TotalMilliseconds);
    }

    [Fact, Trait("Case", "EXIT-03")]
    public async Task AllGoneBeforeCheckpointSkipsExtraScanButNotNaturalDeadline()
    {
        Assert.True(await ExitTiming.ObserveGrace(_ => Task.CompletedTask, Stopwatch.StartNew(),
            () => throw new Exception("unnecessary check"), default));
        Assert.Equal(ExitTiming.Protection, ExitTiming.NaturalDeadline(TimeSpan.FromSeconds(1)));
    }

    [Fact, Trait("Case", "REOPEN-04"), Trait("Case", "EXIT-05")]
    public async Task ATransientConflictAtCheckpointStopsTheSecondWait()
    {
        int waits = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => ExitTiming.ObserveGrace(ct =>
        {
            waits++;
            return Task.Delay(Timeout.Infinite, ct);
        }, Stopwatch.StartNew(), () => throw new InvalidOperationException("fixture conflict"), default));
        Assert.Equal(1, waits);
    }

    [Fact, Trait("Case", "EXIT-03")]
    public async Task PartialExitCannotReportAllGone()
    {
        var clock = Stopwatch.StartNew();
        var duration = TimeSpan.FromMilliseconds(50);
        bool gone = await ExitTiming.ObserveUntil(ct => Task.WhenAll(Task.CompletedTask,
            Task.Delay(Timeout.Infinite, ct)), clock, duration, default);
        Assert.False(gone);
        Assert.True(clock.Elapsed >= duration);
        Assert.True(await ExitTiming.ObserveUntil(_ => Task.CompletedTask, Stopwatch.StartNew(), TimeSpan.FromSeconds(5), default));
    }

    [Fact, Trait("Case", "STOP-01")]
    public async Task StopInterruptsWaitWithoutFallingThroughToForce()
    {
        using var stop = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = ExitTiming.ObserveUntil(ct =>
        {
            started.SetResult();
            return Task.Delay(Timeout.Infinite, ct);
        }, Stopwatch.StartNew(), TimeSpan.FromMinutes(1), stop.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(5)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ExitTiming.DelayUntil(Stopwatch.StartNew(), TimeSpan.Zero, stop.Token));
    }

    [Fact, Trait("Case", "EXIT-04")]
    public async Task FaultOrCallerCancellationIsNotANormalTimeout()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => ExitTiming.ObserveUntil(
            _ => Task.FromException(new InvalidOperationException()), Stopwatch.StartNew(), ExitTiming.NormalClose, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ExitTiming.ObserveUntil(
            _ => Task.CompletedTask, Stopwatch.StartNew(), TimeSpan.Zero, new CancellationToken(true)));
        Assert.False(await ExitTiming.ObserveUntil(_ => throw new Exception("expired wait started"),
            Stopwatch.StartNew(), TimeSpan.Zero, default));
    }
}
