using System.Runtime.Versioning;
using BTM.App;
using Xunit;

namespace BTM.Core.Tests;

public sealed class LaunchTests
{
    [Fact]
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

    [Fact]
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
