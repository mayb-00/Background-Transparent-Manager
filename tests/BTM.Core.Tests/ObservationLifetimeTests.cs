using BTM.App;
using Xunit;

namespace BTM.Core.Tests;

public class ObservationLifetimeTests
{
    [Theory, Trait("Case", "STOP-02")]
    [InlineData(0x02B1, 7, "session-lock")]
    [InlineData(0x02B1, 2, "session-disconnect")]
    [InlineData(0x02B1, 4, "session-disconnect")]
    [InlineData(0x02B1, 6, "session-disconnect")]
    [InlineData(0x0218, 4, "power-suspend")]
    [InlineData(0x0218, 6, "power-resume")]
    [InlineData(0x0218, 7, "power-resume")]
    [InlineData(0x0218, 18, "power-resume")]
    [InlineData(0x0082, 0, "listener-lost")]
    [InlineData(0x02B1, 8, null)] // unlock must not restart an observation
    [InlineData(0x0218, 10, null)] // battery status
    [InlineData(0x0218, 0x8013, null)] // power setting change
    [InlineData(0x000F, 7, null)]
    public void OnlyContinuityBreaksRevokeObservation(int message, int code, string? expected) =>
        Assert.Equal(expected, ObservationLifetime.Interruption(message, code));

    [Fact]
    [Trait("Case", "STOP-01")]
    public void TrayRequestIsVisibleToCancellationCallbacksAndSurvivesDisposalRequest()
    {
        using var lifetime = new ObservationLifetime();
        Assert.Null(lifetime.StopEvent);
        string? observed = null;
        using var registration = lifetime.Token.Register(() => observed = lifetime.StopEvent);
        lifetime.Cancel(StopSource.TrayMenu);
        lifetime.Cancel(StopSource.Disposing);
        Assert.True(lifetime.Token.IsCancellationRequested);
        Assert.Equal("observation-stop-request tray-menu", observed);
        Assert.Equal(observed, lifetime.StopEvent);
    }

    [Fact]
    [Trait("Case", "STOP-01")]
    [Trait("Case", "STOP-02")]
    public void HostShutdownIsNotLabeledAsAnExplicitStop()
    {
        using var host = new ObservationLifetime();
        using var window = new ObservationLifetime();
        host.Cancel(StopSource.HostClosing);
        host.Cancel(StopSource.TrayMenu);
        window.Cancel(StopSource.MainWindow);
        Assert.Equal("observation-stop-request host-closing", host.StopEvent);
        Assert.Equal("observation-stop-request main-window", window.StopEvent);
    }
}
