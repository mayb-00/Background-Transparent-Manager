namespace BTM.App;

internal enum StopSource { TrayMenu, MainWindow, HostClosing, Disposing }

// The UI thread owns cancellation. Record the first source before callbacks run;
// never infer user intent from a cancelled wait or a missing log entry.
internal sealed class ObservationLifetime : IDisposable
{
    private readonly CancellationTokenSource source = new();
    internal CancellationToken Token => source.Token;
    internal BTM.Core.ExitIntent Intent { get; set; } = new();
    internal bool IsCancellationRequested => source.IsCancellationRequested;
    internal string? StopEvent { get; private set; }

    // WM_WTSSESSION_CHANGE and WM_POWERBROADCAST. A resume is a fallback
    // veto if Windows did not first deliver the corresponding suspend event.
    internal static string? Interruption(int message, nint code) => (message, code) switch
    {
        (0x02B1, 7) => "session-lock",
        (0x02B1, 2 or 4 or 6) => "session-disconnect",
        (0x0218, 4) => "power-suspend",
        (0x0218, 6 or 7 or 18) => "power-resume",
        (0x0082, _) => "listener-lost", // WM_NCDESTROY outside normal disposal
        _ => null
    };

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
