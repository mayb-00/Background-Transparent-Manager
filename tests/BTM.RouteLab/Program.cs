using System.Diagnostics;
using System.Security.Cryptography;
using BTM.App;
using BTM.Core;

// Standalone fixture. The only executable target is the sibling apphost of this test project.
// No real desktop links, task registration, file/protocol associations or system event subscription.
internal static class Program
{
    private static readonly string Self = Path.Combine(AppContext.BaseDirectory, "BTM.RouteLab.exe");
    private const int TimeoutMs = 12000;
    private static string Name(string id, string kind) => @"Local\BTM.RouteLab." + id + "." + kind;
    private static EventWaitHandle Create(string id, string kind)
    {
        var e = new EventWaitHandle(false, EventResetMode.ManualReset, Name(id, kind), out bool fresh);
        if (!fresh) { e.Dispose(); throw new IOException(); }
        return e;
    }
    private static Process Start(string mode, string id) => Process.Start(new ProcessStartInfo(Self)
    {
        UseShellExecute = false, CreateNoWindow = true, ArgumentList = { mode, id }
    }) ?? throw new IOException();
    private static void Done(Process child)
    {
        if (!child.WaitForExit(TimeoutMs) || child.ExitCode != 0) throw new IOException("child exit");
    }
    private static int Worker(string mode, string id)
    {
        using var ready = EventWaitHandle.OpenExisting(Name(id, "ready"));
        using var release = EventWaitHandle.OpenExisting(Name(id, "release"));
        if (mode is "--duplicate" or "--reopen")
        {
            using var incoming = new LaunchSlot("Lab" + id);
            if (incoming.Enter(false) != LaunchAdmission.Busy) return 4;
            var expected = mode == "--duplicate" ? LaunchAdmission.Observing : LaunchAdmission.ReopenRequested;
            return incoming.Enter(true) == expected ? 0 : 4;
        }
        if (mode == "--relay")
        {
            using var child = Start("--target", id);
            Done(child); return 0;
        }
        if (mode == "--agent")
        {
            using var listening = EventWaitHandle.OpenExisting(Name(id, "listening"));
            using var signal = EventWaitHandle.OpenExisting(Name(id, "signal"));
            listening.Set();
            if (!signal.WaitOne(TimeoutMs)) return 5;
        }
        else if (mode != "--target") return 2;
        using var link = EventWaitHandle.OpenExisting(Name(id, "link"));
        if (EntryEvidence.Origin() == "link") link.Set();
        ready.Set();
        return release.WaitOne(TimeoutMs) ? 0 : 6;
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args is [var mode, var id] && Guid.TryParseExact(id, "N", out _)) return Worker(mode, id);
            if (args is not (["--routes"] or ["--shell"])) return 2;
            if (!File.Exists(Self)) return 3;
            if (args[0] == "--shell") { Measure("link"); return 0; }
            TimingMatrix.Verify();
            if (ArrivalHint.Present(Self)) throw new InvalidOperationException("Start the coordinator via dotnet DLL with no other RouteLab running.");
            for (int i = 0; i < 5; i++)
            {
                Measure(i % 2 == 0 ? "direct" : "relay");
                Measure(i % 2 == 0 ? "relay" : "direct");
            }
            var times = new double[20];
            for (int i = 0; i < times.Length; i++)
            {
                long start = Stopwatch.GetTimestamp();
                if (ArrivalHint.Present(Self)) throw new IOException();
                times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Thread.Sleep(50);
            }
            Array.Sort(times);
            Console.WriteLine($"negative_hint_p50_ms={times[9]:F2} p95_ms={times[18]:F2}");
            Measure("agent");
            Measure("probe");
            Console.WriteLine("PASS: route, bounded wake, exit notification, duplicate and release checks");
            return 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Console.Error.WriteLine($"RouteLab failed: {e.GetType().Name} at {e.TargetSite?.Name}"); return 1;
        }
    }
    private static void Measure(string route)
    {
        var id = Guid.NewGuid().ToString("N");
        using var ready = Create(id, "ready");
        using var release = Create(id, "release");
        using var link = Create(id, "link");
        using var listening = Create(id, "listening");
        using var signal = Create(id, "signal");
        var file = Path.Combine(AppContext.BaseDirectory, id + ".lnk");
        byte[]? digest = null;
        Process? proc = null;
        try
        {
            if (route == "link")
            {
                if (File.Exists(file)) throw new IOException();
                ShellShortcut.WriteVerified(file, Self, "--target " + id);
                digest = SHA256.HashData(File.ReadAllBytes(file));
            }
            if (route == "agent")
            {
                proc = Start("--agent", id);
                if (!listening.WaitOne(TimeoutMs)) throw new TimeoutException();
                var cpu = proc.TotalProcessorTime;
                Thread.Sleep(1500);
                proc.Refresh();
                Console.WriteLine($"agent idle_ms=1500 private_B={proc.PrivateMemorySize64} cpu_ms={(proc.TotalProcessorTime - cpu).TotalMilliseconds:F1}");
            }
            long start = Stopwatch.GetTimestamp();
            if (route == "agent") signal.Set();
            else if (route == "link") proc = Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
            else proc = Start(route == "relay" ? "--relay" : "--target", id);
            if (!ready.WaitOne(TimeoutMs)) throw new TimeoutException();
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Console.WriteLine($"route={route} ready_ms={ms:F2} link_flag={link.WaitOne(0)}");
            if (route == "probe") Probe(id, proc!, release);
            release.Set();
            if (proc != null && route != "link") Done(proc);
        }
        finally
        {
            release.Set(); signal.Set(); proc?.Dispose();
            if (digest != null && File.Exists(file) && (File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0 &&
                digest.SequenceEqual(SHA256.HashData(File.ReadAllBytes(file)))) File.Delete(file);
        }
    }
    private static void Probe(string id, Process child, EventWaitHandle release)
    {
        using var owner = new LaunchSlot("Lab" + id);
        if (owner.Enter(false) != LaunchAdmission.Acquired) throw new IOException();
        owner.SetObserving(true);
        using (var duplicate = Start("--duplicate", id)) Done(duplicate);
        if (owner.Reopened || child.HasExited) throw new IOException();
        owner.SetObserving(false);
        int ticket = owner.BeginExit();
        using (var reopen = Start("--reopen", id)) Done(reopen);
        if (!owner.Reopened || owner.ConfirmExit(CancellationToken.None, ticket)) throw new IOException();
        var clock = Stopwatch.StartNew();
        Thread.Sleep(ArrivalHint.IntervalMs);
        if (!ArrivalHint.Present(Self)) throw new IOException();
        var p = new ObservedProcess(child.Id, child.StartTime.ToUniversalTime().Ticks, 0, Role.Main, "main", 0, 0, false);
        using var exited = new ManualResetEvent(false);
        using var bad = ObservedExit.TryPin(p with { Created = p.Created + 1 }, [Self], _ => exited.Set());
        using var wrong = ObservedExit.TryPin(p, [Self + ".other"], _ => exited.Set());
        using var pin = ObservedExit.TryPin(p, [Self], _ => exited.Set());
        if (bad != null || wrong != null || pin == null || exited.WaitOne(0)) throw new IOException();
        Console.WriteLine($"probe scheduled_ms={ArrivalHint.IntervalMs} check_ms={clock.Elapsed.TotalMilliseconds:F2}");
        clock.Restart(); release.Set();
        if (!exited.WaitOne(TimeoutMs) || !child.HasExited || pin.ReturnedZero() != true) throw new IOException();
        Console.WriteLine($"release_to_event_ms={clock.Elapsed.TotalMilliseconds:F2}");
    }
}
