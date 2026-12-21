using System.Runtime.Versioning;
using BTM.App;
using Xunit;

namespace BTM.Core.Tests;

public sealed class LaunchTests
{
    [Fact]
    [Trait("Case", "OPEN-01")]
    public void LaunchAcceptsExactlyOneRegisteredIdAndNoOtherArguments()
    {
        Assert.True(LaunchRequest.Matches(["--launch", "example-player"], "example-player"));
        Assert.False(LaunchRequest.Matches(["--launch", "example-player"], null));
        Assert.False(LaunchRequest.Matches(["--launch", "example-player"], "other"));
        Assert.False(LaunchRequest.Matches(["--launch", "Example-player"], "Example-player"));
        Assert.False(LaunchRequest.Matches(["--launch", "example-player", "--manage"], "example-player"));
        Assert.False(LaunchRequest.Matches(["--example", "--launch", "example-player"], "example-player"));
        Assert.False(LaunchRequest.Matches(["--launch"], "example-player"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" app")]
    [InlineData("--restore")]
    [InlineData("..\u001fapp")]
    [InlineData("../app")]
    [InlineData(@"C:\app.exe")]
    [InlineData("file:///app.exe")]
    public void PathSwitchAndNonIdsAreRejectedEvenIfConfigured(string value) =>
        Assert.False(LaunchRequest.Matches(["--launch", value], value));

    [Fact]
    [Trait("Case", "OPEN-01")]
    [SupportedOSPlatform("windows")]
    public void ActiveSlotRejectsDuplicatesAndMaintenanceWithoutRevocation()
    {
        if (!OperatingSystem.IsWindows()) return;
        var scope = Guid.NewGuid().ToString("N");
        using var owner = new LaunchSlot(scope);
        using var other = new LaunchSlot(scope);
        using var unrelated = new LaunchSlot(Guid.NewGuid().ToString("N"));
        Assert.Equal(LaunchAdmission.Acquired, owner.Enter(requestReopen: true));
        Assert.Equal(LaunchAdmission.Busy, other.Enter(requestReopen: false));
        Assert.Equal(LaunchAdmission.Busy, other.Enter(requestReopen: true));
        Assert.False(owner.Reopened);
        Assert.Equal(LaunchAdmission.Acquired, unrelated.Enter(requestReopen: true));
        Assert.Throws<OperationCanceledException>(() => owner.Cleanup(CancellationToken.None, () => true));
    }

    [Fact, Trait("Case", "OPEN-01"), Trait("Case", "REOPEN-01")]
    [SupportedOSPlatform("windows")]
    public void ObservingOnlyChangesDuplicatePresentationUntilExitStarts()
    {
        if (!OperatingSystem.IsWindows()) return;
        var scope = Guid.NewGuid().ToString("N");
        using var owner = new LaunchSlot(scope);
        using var other = new LaunchSlot(scope);
        Assert.Throws<InvalidOperationException>(() => other.SetObserving(true));
        Assert.Equal(LaunchAdmission.Acquired, owner.Enter(true));
        owner.SetObserving(true);
        Assert.Equal(LaunchAdmission.Observing, other.Enter(true, true));
        Assert.Equal(LaunchAdmission.Busy, other.Enter(false));
        Assert.False(owner.Reopened);
        Assert.Throws<OperationCanceledException>(() => owner.Cleanup(default, () => true));
        owner.SetObserving(false);
        Assert.Equal(LaunchAdmission.Busy, other.Enter(true));
        owner.SetObserving(true);
        var ticket = owner.BeginExit();
        Assert.Throws<InvalidOperationException>(() => owner.SetObserving(true));
        Assert.True(owner.OfferContinuation(ticket));
        Assert.Equal(LaunchAdmission.Forwarded, other.Enter(true, true));
        Assert.False(owner.ConfirmExit(default, ticket));
    }

    [Fact, Trait("Case", "OPEN-01"), Trait("Case", "STOP-01")]
    public void DashboardPeekNeverAcquiresOrReopensASession()
    {
        if (!OperatingSystem.IsWindows()) return;
        string scope = Guid.NewGuid().ToString("N");
        Assert.Equal(SessionHint.None, LaunchSlot.Peek(scope));
        using (var slot = new LaunchSlot(scope))
        {
            Assert.Equal(LaunchAdmission.Acquired, slot.Enter(true));
            slot.SetObserving(true);
            Assert.Equal(SessionHint.Observing, LaunchSlot.Peek(scope));
            var ticket = slot.BeginExit();
            Assert.Equal(SessionHint.Pending, LaunchSlot.Peek(scope));
            Assert.False(slot.Reopened);
            Assert.True(slot.ConfirmExit(default, ticket));
            Assert.Equal(SessionHint.Cleaning, LaunchSlot.Peek(scope));
            Assert.False(slot.Reopened);
        }
        Assert.Equal(SessionHint.None, LaunchSlot.Peek(scope));
    }

    [Fact, Trait("Case", "OPEN-01"), Trait("Case", "STOP-01")]
    public void ReplacementOwnerDoesNotInheritObservationHint()
    {
        if (!OperatingSystem.IsWindows()) return;
        var scope = Guid.NewGuid().ToString("N");
        using var next = new LaunchSlot(scope);
        using (var previous = new LaunchSlot(scope))
        {
            Assert.Equal(LaunchAdmission.Acquired, previous.Enter(true));
            previous.SetObserving(true);
            Assert.Equal(LaunchAdmission.Observing, next.Enter(true));
        }
        Assert.Equal(LaunchAdmission.Acquired, next.Enter(true));
        using var third = new LaunchSlot(scope);
        Assert.Equal(LaunchAdmission.Busy, third.Enter(true));
    }

    [Theory]
    [Trait("Case", "EXIT-02")]
    [Trait("Case", "EXIT-05")]
    [InlineData(0, 200)]
    [InlineData(1, 759)]
    [InlineData(0, 184)]
    [InlineData(1, 643)]
    [SupportedOSPlatform("windows")]
    public void MatchingExitPatternCannotAuthorizeCleanupWithoutConsent(int main, int deltaMs)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var slot = new LaunchSlot(Guid.NewGuid().ToString("N"));
        Assert.Equal(LaunchAdmission.Acquired, slot.Enter(true));
        slot.BeginExit();
        // An app-initiated restart can produce exactly the same pair as a user exit.
        Assert.True(SessionPolicy.MayAsk(1, main, 0, TimeSpan.FromMilliseconds(deltaMs)));
        Assert.Throws<OperationCanceledException>(() => slot.Cleanup(CancellationToken.None, () => true));
        Assert.Throws<OperationCanceledException>(() => slot.CompleteCleanup(CancellationToken.None));
    }

    [Fact]
    [Trait("Case", "STOP-01")]
    [SupportedOSPlatform("windows")]
    public void StoppingAfterFirstActionBlocksTheNextActionAndCompletion()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var slot = new LaunchSlot(Guid.NewGuid().ToString("N"));
        using var stop = new CancellationTokenSource();
        Assert.Equal(LaunchAdmission.Acquired, slot.Enter(true));
        slot.BeginExit();
        Assert.True(slot.ConfirmExit(stop.Token));
        int actions = 0;
        slot.Cleanup(stop.Token, () => ++actions);
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => slot.Cleanup(stop.Token, () => ++actions));
        Assert.Throws<OperationCanceledException>(() => slot.CompleteCleanup(stop.Token));
        Assert.Equal(1, actions);
    }

    [Fact]
    [Trait("Case", "REOPEN-01")]
    [SupportedOSPlatform("windows")]
    public void PendingReopenRevokesOldCleanupAndNextLeaseDoesNotInheritState()
    {
        if (!OperatingSystem.IsWindows()) return;
        var scope = Guid.NewGuid().ToString("N");
        using var next = new LaunchSlot(scope);
        using (var old = new LaunchSlot(scope))
        {
            Assert.Equal(LaunchAdmission.Acquired, old.Enter(requestReopen: true));
            old.BeginExit();
            Assert.Equal(LaunchAdmission.Busy, next.Enter(requestReopen: false));
            Assert.False(old.Reopened);
            Assert.Equal(LaunchAdmission.ReopenRequested, next.Enter(requestReopen: true));
            Assert.Equal(LaunchAdmission.Busy, next.Enter(requestReopen: true));
            Assert.Equal(LaunchAdmission.Busy, next.Enter(requestReopen: false));
            Assert.True(old.Reopened);
            Assert.False(old.ConfirmExit(CancellationToken.None));
            Assert.Throws<OperationCanceledException>(() => old.Cleanup(CancellationToken.None, Never));
        }
        Assert.Equal(LaunchAdmission.Acquired, next.Enter(requestReopen: false));
        Assert.False(next.Reopened);
        Assert.Throws<OperationCanceledException>(() => next.Cleanup(CancellationToken.None, Never));
        next.BeginExit();
        Assert.Throws<OperationCanceledException>(() => next.Cleanup(CancellationToken.None, Never));
        Assert.True(next.ConfirmExit(CancellationToken.None));
        Assert.True(next.Cleanup(CancellationToken.None, () => true));
        Assert.Throws<OperationCanceledException>(() => next.Cleanup(new CancellationToken(true), Never));

        static bool Never() => throw new InvalidOperationException("Cleanup ran without admission.");
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ReopenInAnotherThreadBeforeConsentPreventsCleanup()
    {
        if (!OperatingSystem.IsWindows()) return;
        var scope = Guid.NewGuid().ToString("N");
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var requested = new ManualResetEventSlim();
        var actions = 0;
        var session = Task.Run(() =>
        {
            using var old = new LaunchSlot(scope);
            Assert.Equal(LaunchAdmission.Acquired, old.Enter(requestReopen: true));
            old.BeginExit();
            pending.SetResult();
            Assert.True(requested.Wait(TimeSpan.FromSeconds(5)));
            Assert.Throws<OperationCanceledException>(() => old.Cleanup(CancellationToken.None, () => ++actions));
        });
        try
        {
            await pending.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var next = new LaunchSlot(scope);
            Assert.Equal(LaunchAdmission.ReopenRequested, next.Enter(requestReopen: true));
        }
        finally
        {
            requested.Set();
            await session;
        }
        Assert.Equal(0, actions);
    }

    [Fact]
    [Trait("Case", "REOPEN-02")]
    [SupportedOSPlatform("windows")]
    public void ConfirmedReopenBetweenTwoResidualsQueuesExactlyOneLaunch()
    {
        if (!OperatingSystem.IsWindows()) return;
        var scope = Guid.NewGuid().ToString("N");
        using var next = new LaunchSlot(scope);
        using var duplicate = new LaunchSlot(scope);
        using var maintenance = new LaunchSlot(scope);
        var actions = new List<string>();
        using (var old = new LaunchSlot(scope))
        {
            Assert.Equal(LaunchAdmission.Acquired, old.Enter(true));
            old.BeginExit();
            Assert.True(old.ConfirmExit(CancellationToken.None));
            Assert.False(old.ConfirmExit(CancellationToken.None));
            actions.Add(old.Cleanup(CancellationToken.None, () => "widget"));
            Assert.Equal(LaunchAdmission.Queued, next.Enter(true));
            Assert.Equal(LaunchAdmission.Busy, next.Enter(false));
            Assert.Equal(LaunchAdmission.Busy, duplicate.Enter(true));
            Assert.Equal(LaunchAdmission.Busy, maintenance.Enter(false));
            Assert.False(old.Reopened);
            actions.Add(old.Cleanup(CancellationToken.None, () => "helper"));
            old.CompleteCleanup(CancellationToken.None);
            Assert.Throws<OperationCanceledException>(() => old.Cleanup(CancellationToken.None, () => true));
            Assert.Equal(LaunchAdmission.Busy, next.Enter(false));
        }
        Assert.Equal(LaunchAdmission.Busy, duplicate.Enter(true));
        Assert.Equal(LaunchAdmission.Acquired, next.Enter(false));
        Assert.False(next.Reopened);
        Assert.Throws<OperationCanceledException>(() => next.Cleanup(CancellationToken.None, () => true));
        Assert.Equal(new[] { "widget", "helper" }, actions);
    }

    [Fact]
    [Trait("Case", "REOPEN-03")]
    [SupportedOSPlatform("windows")]
    public void CancelledOrUnverifiedCleanupDoesNotHandOffToWaitingRequest()
    {
        if (!OperatingSystem.IsWindows()) return;
        var scope = Guid.NewGuid().ToString("N");
        using var next = new LaunchSlot(scope);
        using (var old = new LaunchSlot(scope))
        {
            Assert.Equal(LaunchAdmission.Acquired, old.Enter(true));
            old.BeginExit();
            Assert.False(old.ConfirmExit(new CancellationToken(true)));
            Assert.True(old.ConfirmExit(CancellationToken.None));
            Assert.Equal(LaunchAdmission.Queued, next.Enter(true));
            Assert.Throws<OperationCanceledException>(() => old.CompleteCleanup(new CancellationToken(true)));
        }
        Assert.Equal(LaunchAdmission.CleanupIncomplete, next.Enter(false));
    }

    [Fact]
    [Trait("Case", "REOPEN-03")]
    [SupportedOSPlatform("windows")]
    public void WithdrawingWaiterReleasesQueueWithoutCancellingConfirmedCleanup()
    {
        if (!OperatingSystem.IsWindows()) return;
        var scope = Guid.NewGuid().ToString("N");
        using var old = new LaunchSlot(scope);
        Assert.Equal(LaunchAdmission.Acquired, old.Enter(true));
        old.BeginExit();
        Assert.True(old.ConfirmExit(CancellationToken.None));
        using (var abandoned = new LaunchSlot(scope)) Assert.Equal(LaunchAdmission.Queued, abandoned.Enter(true));
        using var replacement = new LaunchSlot(scope);
        Assert.Equal(LaunchAdmission.Queued, replacement.Enter(true));
        Assert.False(old.Reopened);
        old.CompleteCleanup(CancellationToken.None);
    }
}
