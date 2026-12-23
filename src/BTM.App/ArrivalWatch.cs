using BTM.Core;
using System.Diagnostics;

namespace BTM.App;

// Name matches and process notifications are scheduling hints only. Neither returns an actionable process.
internal static class ArrivalHint
{
    internal const int IntervalMs = 500;
    internal static bool Present(string file)
    {
        var matches = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(file));
        try { return matches.Length != 0; }
        finally { foreach (var p in matches) p.Dispose(); }
    }
}

// No system-wide subscription. Bind only the already sampled instance and dispose with this observation.
internal sealed class ObservedExit : IDisposable
{
    private readonly Process process;
    private readonly Action<ObservedExit> notify;
    private int fired;
    private ObservedExit(Process process, long created, Action<ObservedExit> notify)
    {
        this.process = process; this.notify = notify; Created = created;
    }
    private long Created { get; }
    // Inspect only the pinned instance. Do not reopen a PID after receiving the notification.
    internal bool? ReturnedZero()
    {
        try { return process.HasExited ? process.ExitCode == 0 : null; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { return null; }
    }
    internal bool Matches(ObservedProcess p) => process.Id == p.Id && Created == p.Created;
    internal static ObservedExit? TryPin(ObservedProcess p, IEnumerable<string> expected, Action<ObservedExit> notify)
    {
        Process? process = null;
        try
        {
            process = Process.GetProcessById(p.Id);
            _ = process.SafeHandle;
            if (p.Role != Role.Main || process.StartTime.ToUniversalTime().Ticks != p.Created ||
                process.MainModule?.FileName is not string path || !expected.Contains(path, StringComparer.OrdinalIgnoreCase)) return null;
            var pin = new ObservedExit(process, p.Created, notify);
            process.Exited += pin.Exit;
            process.EnableRaisingEvents = true;
            process = null;
            return pin;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
        finally { process?.Dispose(); }
    }
    private void Exit(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref fired, 1) == 0) notify(this);
    }
    public void Dispose()
    {
        Interlocked.Exchange(ref fired, 1);
        process.Exited -= Exit;
        process.Dispose();
    }
}
