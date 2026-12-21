namespace BTM.App;

internal enum StopSource { TrayMenu, MainWindow, HostClosing, Disposing }

// The UI thread owns cancellation. Record the first source before callbacks run;
// never infer user intent from a cancelled wait or a missing log entry.
internal sealed class ObservationLifetime : IDisposable
{
    private readonly CancellationTokenSource source = new();
    internal CancellationToken Token => source.Token;
    internal bool IsCancellationRequested => source.IsCancellationRequested;
    internal string? StopEvent { get; private set; }

    internal void Cancel(StopSource reason)
    {
        if (IsCancellationRequested) return;
        StopEvent = reason switch
        {
            StopSource.TrayMenu => "observation-stop-request tray-menu",
            StopSource.MainWindow => "observation-stop-request main-window",
            StopSource.HostClosing => "observation-stop-request host-closing",
            _ => "observation-stop-request disposing"
        };
        source.Cancel();
    }

    public void Dispose() => source.Dispose();
}
