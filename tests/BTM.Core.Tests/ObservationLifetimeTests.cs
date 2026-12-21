using BTM.App;
using Xunit;

namespace BTM.Core.Tests;

public class ObservationLifetimeTests
{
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
