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
            Assert.Throws<OperationCanceledException>(() => old.Cleanup(CancellationToken.None, Never));
        }
        Assert.Equal(LaunchAdmission.Acquired, next.Enter(requestReopen: false));
        Assert.False(next.Reopened);
        Assert.Throws<OperationCanceledException>(() => next.Cleanup(CancellationToken.None, Never));
        next.BeginExit();
        Assert.True(next.Cleanup(CancellationToken.None, () => true));
        Assert.Throws<OperationCanceledException>(() => next.Cleanup(new CancellationToken(true), Never));

        static bool Never() => throw new InvalidOperationException("Cleanup ran without admission.");
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ReopenInAnotherThreadPreventsEverySubsequentCleanupAction()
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
            old.Cleanup(CancellationToken.None, () => ++actions);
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
        Assert.Equal(1, actions);
    }
}
