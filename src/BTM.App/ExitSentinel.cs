using BTM.Core;
using System.Diagnostics;

namespace BTM.App;

// A veto, not a source of identity or proof of absence. Discovery of any new same-name
// instance invalidates this round, even if it has gone by the next full directory scan.
internal sealed class ExitSentinel : IDisposable
{
    private readonly Dictionary<string, Dictionary<int, long>> members;
    private readonly FileSystemWatcher files;
    private readonly CancellationTokenSource cancel = new();
    private readonly Task polling;
    private int changed;
    private long last;

    internal ExitSentinel(string root, OfflineProfile profile, DeskPin[] original)
    {
        members = profile.Images.Select(i => i.File).ToDictionary(f => Path.GetFileNameWithoutExtension(f),
            f => original.Where(p => p.File == f).ToDictionary(p => p.Id, p => p.Created), StringComparer.OrdinalIgnoreCase);
        members.Add("app_shell_updater", []);
        files = new FileSystemWatcher(root, "*.exe") { IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
        files.Created += Reject; files.Deleted += Reject; files.Changed += Reject; files.Renamed += Reject;
        files.Error += (_, _) => Interlocked.Exchange(ref changed, 1);
        try
        {
            files.EnableRaisingEvents = true;
            Poll();
            polling = Task.Run(async () =>
            {
                try
                {
                    while (!cancel.IsCancellationRequested)
                    {
                        await Task.Delay(200, cancel.Token);
                        Poll();
                    }
                }
                catch (Exception e) when (e is not OutOfMemoryException) { Interlocked.Exchange(ref changed, 1); }
            });
        }
        catch { files.Dispose(); cancel.Dispose(); throw; }
    }

    private void Reject(object sender, FileSystemEventArgs args) => Interlocked.Exchange(ref changed, 1);

    private void Poll()
    {
        long start = Environment.TickCount64;
        var all = Process.GetProcesses();
        try
        {
            foreach (var p in all)
                if (members.TryGetValue(p.ProcessName, out var set) &&
                    (!set.TryGetValue(p.Id, out long created) || p.StartTime.ToUniversalTime().Ticks != created))
                    throw new InvalidOperationException();
        }
        finally { foreach (var p in all) p.Dispose(); }
        if (last != 0 && Environment.TickCount64 - last > 1500) throw new TimeoutException();
        Interlocked.Exchange(ref last, start);
    }

    internal void Check()
    {
        if (Volatile.Read(ref changed) != 0 || Environment.TickCount64 - Interlocked.Read(ref last) > 1500)
            throw new InvalidOperationException("新实例、更新或采样缺口");
    }

    public void Dispose()
    {
        cancel.Cancel();
        files.Dispose();
        _ = polling.ContinueWith(_ => cancel.Dispose(), TaskScheduler.Default);
    }
}
