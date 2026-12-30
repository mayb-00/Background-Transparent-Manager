using BTM.Core;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

// Only the apphost is launched. File labels are fixture roles, never lookup keys.
internal static class ExitRehearsalTrial
{
    private enum Scene { Cooperate, Pause, Revoke, Natural, Abnormal, Reopen, Reappear, Widget, Cancel, Hide, PauseResume }
    private const int Cleanup = 17, Abnormal = 23;
    private const uint Access = 0x00cf;
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CreateDesktopW(string name, nint device, nint mode, uint flags, uint access, nint security);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint OpenDesktopW(string name, uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] private static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint desktop);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, System.Text.StringBuilder name, int size);
    private delegate bool Visit(nint window, nint data);
    [DllImport("user32.dll")] private static extern bool EnumDesktopWindows(nint desktop, Visit visit, nint data);

    private static void Check(bool ok, string stage)
    {
        if (!ok) throw new InvalidDataException(stage);
    }

    private static bool Allowed()
    {
        using var user = WindowsIdentity.GetCurrent();
        return !new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator) &&
            string.Equals(Path.GetFileName(Environment.ProcessPath), "BTM.FieldLab.exe", StringComparison.OrdinalIgnoreCase);
    }

    // Fresh background threads: no Forms/COM initialization before SetThreadDesktop.
    private static int Bounded(Func<int> body, int seconds)
    {
        int result = 1;
        var thread = new Thread(() =>
        {
            try { result = body(); }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Console.Error.WriteLine(e is InvalidDataException ? e.Message : e.GetType().Name);
            }
        }) { IsBackground = true };
        thread.Start();
        return thread.Join(TimeSpan.FromSeconds(seconds)) ? result : 4;
    }

    internal static int Run()
    {
        if (!Allowed()) return 2;
        string name = "FieldExit" + Guid.NewGuid().ToString("N");
        nint desktop = CreateDesktopW(name, 0, 0, 0, Access, 0);
        if (desktop == 0) return 5;
        try
        {
            return Bounded(() =>
            {
                Check(SetThreadDesktop(desktop), "private desktop");
                // Keep a non-visible observer handle so an empty desktop is enumerable.
                using var sentinel = new Form { ShowInTaskbar = false };
                Check(sentinel.Handle != 0 && !sentinel.Visible, "observer handle");
                foreach (var scene in Enum.GetValues<Scene>())
                {
                    Trial(scene, name, desktop);
                    Console.WriteLine($"verified={scene}");
                }
                return 0;
            }, 180);
        }
        finally { CloseDesktop(desktop); }
    }

    private static Process Launch(string desktop, string scope, string role, Scene scene)
    {
        var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
        {
            ArgumentList = { "--exit-rehearsal-worker" }, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true
        }) ?? throw new IOException();
        try
        {
            child.StandardInput.WriteLine($"{desktop}:{scope}:{role}:{scene}:{Environment.ProcessId}");
            child.StandardInput.Close();
            return child;
        }
        catch { child.Dispose(); throw; }
    }

    private static string Ready(Process p) => p.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8))
        .GetAwaiter().GetResult() ?? throw new IOException();

    internal static int Worker() => !Console.IsInputRedirected || !Console.IsOutputRedirected || !Allowed()
        ? 2 : Bounded(Serve, 45);

    private static int Serve()
    {
        using var self = Process.GetCurrentProcess();
        if (Console.ReadLine()?.Split(':') is not [var desktop, var scope, var role, var mode, var sender] ||
            !desktop.StartsWith("FieldExit", StringComparison.Ordinal) || !Guid.TryParseExact(desktop[9..], "N", out _) ||
            !Guid.TryParseExact(scope, "N", out _) || role is not ("main" or "guard" or "again" or "second" or "revived" or "widget") ||
            !Enum.TryParse<Scene>(mode, out var scene) || !Enum.IsDefined(scene) ||
            !int.TryParse(sender, out int parent) || parent <= 0 || BTM.App.ObservedParent.Read(self) != parent) return 2;
        using var cleanup = EventWaitHandle.OpenExisting(scope + "cleanup");
        using var stop = EventWaitHandle.OpenExisting(scope + role);
        // The worker process owns this desktop handle until its serving thread exits.
        nint handle = OpenDesktopW(desktop, 0, false, Access);
        if (handle == 0 || !SetThreadDesktop(handle) || cleanup.WaitOne(0)) return 5;
        if (role is "guard" or "second" or "revived")
        {
            using var owner = scene == Scene.Natural ? Process.GetProcessById(parent) : null;
            Console.WriteLine("ready");
            if (owner != null) return owner.WaitForExit(20000) ? 0 : 4;
            return WaitHandle.WaitAny([cleanup, stop], 35000) switch { 0 => Cleanup, 1 => 0, _ => 4 };
        }

        using var window = new Form { ShowInTaskbar = false, Width = 180, Height = 90 };
        window.Show();
        Application.DoEvents();
        using var guard = role == "widget" ? null : Launch(desktop, scope, role == "main" ? "guard" : "second", scene);
        using var widget = role == "main" && scene == Scene.Widget ? Launch(desktop, scope, "widget", scene) : null;
        if (guard == null) Console.WriteLine(window.Handle.ToInt64());
        else
        {
            Check(Ready(guard) == "ready", "guard startup");
            string extra = widget == null ? "" : $":{widget.Id}:{widget.StartTime.ToUniversalTime().Ticks}:{Ready(widget)}";
            Console.WriteLine($"{window.Handle.ToInt64()}:{guard.Id}:{guard.StartTime.ToUniversalTime().Ticks}{extra}");
        }
        while (true)
        {
            Application.DoEvents();
            switch (WaitHandle.WaitAny([cleanup, stop], 50))
            {
                case 0: return Cleanup;
                case 1:
                    if (scene is not (Scene.Cancel or Scene.Hide)) return scene == Scene.Abnormal ? Abnormal : 0;
                    if (scene == Scene.Hide) window.Hide();
                    Application.DoEvents();
                    Console.WriteLine("retained");
                    return cleanup.WaitOne(10000) ? Cleanup : 4;
            }
        }
    }

    private sealed record Member(Process Held, string Label, long Window, int Parent, long Created);

    private static void Trial(Scene scene, string desktopName, nint desktop)
    {
        Console.WriteLine($"scene={scene}");
        var clock = Stopwatch.StartNew();
        string scope = Guid.NewGuid().ToString("N");
        var signals = new Dictionary<string, EventWaitHandle>();
        var members = new List<Member>();
        var processes = new List<Process>();
        var completed = new HashSet<int>();
        var binding = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var choice = ExitChoice.Read(null, binding).Change(ExitMode.Enabled, true);
        string stored = choice.Encode();
        bool Active() => choice.Continues(ExitChoice.Read(stored, choice.Binding));

        Process Start(string role)
        {
            var p = Launch(desktopName, scope, role, scene);
            processes.Add(p);
            return p;
        }
        Member Track(Process p, string label, long window, int parent)
        {
            _ = p.SafeHandle;
            var member = new Member(p, label, window, parent, p.StartTime.ToUniversalTime().Ticks);
            members.Add(member);
            return member;
        }
        (Member Main, Member Guard) Open(string role)
        {
            var p = Start(role);
            var info = Ready(p).Split(':');
            Check(info.Length == (scene == Scene.Widget ? 6 : 3), "main startup");
            var main = Track(p, "entry", long.Parse(info[0]), Environment.ProcessId);
            var child = Process.GetProcessById(int.Parse(info[1]));
            processes.Add(child);
            var guard = Track(child, "guard", 0, p.Id);
            Check(main.Window > 0 && guard.Created == long.Parse(info[2]), "guard identity");
            if (info.Length == 6)
            {
                var extra = Process.GetProcessById(int.Parse(info[3]));
                processes.Add(extra);
                var widget = Track(extra, "widget", long.Parse(info[5]), p.Id);
                Check(widget.Window > 0 && widget.Created == long.Parse(info[4]), "widget identity");
            }
            return (main, guard);
        }
        DeskPin[] Scan(bool report = false)
        {
            var live = members.Where(m => !completed.Contains(m.Held.Id)).ToArray();
            // Scope is the launch ledger, not a machine-wide search. End verifies every removal.
            if (live.Length == 0) return [];
            var windows = new Dictionary<int, List<(long Handle, uint Thread)>>();
            Check(EnumDesktopWindows(desktop, (w, _) =>
            {
                uint thread = GetWindowThreadProcessId(w, out int pid);
                if (live.Any(m => m.Held.Id == pid) && IsWindowVisible(w))
                {
                    if (!windows.TryGetValue(pid, out var list)) windows.Add(pid, list = []);
                    // Private fixture only: Windows can add input-indicator windows to the
                    // worker thread. Never apply this exception to a third-party window.
                    var label = new System.Text.StringBuilder(128);
                    if (GetClassName(w, label, 128) <= 0) return false;
                    if (label.ToString() is "UAC_InputIndicatorOverlayWnd" or "UAC Input Indicator") return true;
                    list.Add((w.ToInt64(), thread));
                }
                return true;
            }, 0), "private window scan");
            return live.Select(m =>
            {
                var p = m.Held;
                int parent = BTM.App.ObservedParent.Read(p);
                var visible = windows.GetValueOrDefault(p.Id) ?? [];
                Check(parent == m.Parent, "parent mismatch");
                Check(!p.HasExited && p.StartTime.ToUniversalTime().Ticks == m.Created, "generation mismatch");
                Check(m.Window == 0 ? visible.Count == 0 : visible.Count == 1 && visible[0].Handle == m.Window &&
                    visible[0].Thread != 0, $"window mismatch {m.Label} count={visible.Count} expected={m.Window} seen={visible.FirstOrDefault().Handle}");
                var pin = new DeskPin(p.Id, m.Created, m.Label, m.Window, visible.SingleOrDefault().Thread, parent);
                if (report) Console.WriteLine($"ms={clock.ElapsedMilliseconds} {pin}");
                return pin;
            }).ToArray();
        }
        int End(Member m, int expected)
        {
            Check(m.Held.WaitForExit(8000), "exit timeout");
            int code = m.Held.ExitCode;
            Console.WriteLine($"ms={clock.ElapsedMilliseconds} pid={m.Held.Id} exit={code}");
            Check(code == expected && completed.Add(m.Held.Id), "unexpected exit");
            return code;
        }

        try
        {
            foreach (string key in new[] { "cleanup", "main", "guard", "again", "second", "revived", "widget" })
            {
                var signal = new EventWaitHandle(false, EventResetMode.ManualReset, scope + key, out bool fresh);
                if (!fresh) { signal.Dispose(); throw new IOException(); }
                signals.Add(key, signal);
            }
            var baseline = Scan();
            long boundary = DateTime.UtcNow.Ticks;
            Thread.Sleep(50);
            var (main, guard) = Open("main");
            var first = Scan(true);
            Thread.Sleep(250);
            var group = new ExitGroup(baseline, first, Scan(), "entry", "tray", "guard", "widget", boundary);
            Check(Active() && group.Main.Id == main.Held.Id && first.SequenceEqual(Scan()), "main gate");
            var elapsed = Stopwatch.StartNew();
            Check(signals["main"].Set(), "main request");
            Console.WriteLine($"ms={clock.ElapsedMilliseconds} mainRequest={main.Held.Id}");
            if (scene is Scene.Cancel or Scene.Hide)
            {
                Check(Ready(main.Held) == "retained", "native refusal");
                if (scene == Scene.Hide) members[members.IndexOf(main)] = main with { Window = 0 };
                Check(Scan(true).Length == 2 && !signals["guard"].WaitOne(0), "refusal guard");
                Console.WriteLine("mainAlive=true guardRequests=0");
                return;
            }
            int code = End(main, scene == Scene.Abnormal ? Abnormal : 0);
            if (scene == Scene.Natural) End(guard, 0);
            if (scene == Scene.Reopen) Open("again");
            long lastStart = elapsed.ElapsedMilliseconds;
            var before = Scan(true);
            long start = elapsed.ElapsedMilliseconds;
            if (scene is Scene.Pause or Scene.Revoke)
                stored = choice.Change(scene == Scene.Pause ? ExitMode.Paused : ExitMode.Off, false).Encode();
            if (scene == Scene.PauseResume)
                stored = choice.Change(ExitMode.Paused, false).Change(ExitMode.Enabled, false).Encode();
            DeskPin[] after;
            long ms;
            do
            {
                Thread.Sleep(400);
                long scanStart = elapsed.ElapsedMilliseconds;
                after = Scan();
                ms = elapsed.ElapsedMilliseconds;
                Check(ms - lastStart <= 3000 && after.SequenceEqual(before), "lost coverage");
                lastStart = scanStart;
            } while (lastStart - start < 5100);
            long stable = lastStart - start;
            bool blocked = scene is Scene.Pause or Scene.Revoke or Scene.PauseResume or Scene.Abnormal or Scene.Reopen;
            int expectedLive = scene switch { Scene.Reopen => 3, Scene.Widget => 2, Scene.Natural => 0, _ => 1 };
            Check(Active() == (scene is not (Scene.Pause or Scene.Revoke or Scene.PauseResume)) && before.Length == expectedLive &&
                before.SequenceEqual(after), "review inputs");
            Console.WriteLine($"reviewMs={ms} stableMs={stable} active={Active()} live={after.Length}");
            DeskPin[] reviewed;
            try { reviewed = group.Review(group.Main, code, ms, before, after, stable, !Active()); }
            catch (InvalidDataException) when (blocked && ms < 30000 && stable >= 5000)
            {
                Check(!signals["guard"].WaitOne(0) && !guard.Held.HasExited, "blocked guard");
                Console.WriteLine("review=rejected guardRequests=0");
                return;
            }
            Check(!blocked && reviewed.SequenceEqual(Scan()) && Active(), "guard gate");
            var readback = new ExitReadback(reviewed);
            var watch = Stopwatch.StartNew();
            if (scene != Scene.Natural)
            {
                if (scene == Scene.Widget)
                {
                    var widget = members.Single(m => m.Label == "widget");
                    Check(reviewed.Length == 2 && reviewed[1].Id == widget.Held.Id && signals["widget"].Set(), "widget request");
                    End(widget, 0);
                    Check(Active() && Scan().SequenceEqual(reviewed.Take(1)), "post-widget gate");
                }
                Check(reviewed[0].Id == guard.Held.Id && signals["guard"].Set(), "guard request");
                Console.WriteLine($"ms={clock.ElapsedMilliseconds} guardRequest={guard.Held.Id}");
                End(guard, 0);
            }
            else Check(reviewed.Length == 0, "natural departure");
            ExitResult result;
            int samples = 0;
            do
            {
                long scanStart = watch.ElapsedMilliseconds;
                var current = Scan(samples == 1);
                Check(Active() && watch.ElapsedMilliseconds < 20000, "readback gate");
                result = readback.Observe(scanStart, watch.ElapsedMilliseconds, current);
                if (++samples == 1 && scene == Scene.Reappear)
                {
                    var revived = Start("revived");
                    Check(Ready(revived) == "ready", "revival startup");
                    Track(revived, "guard", 0, Environment.ProcessId);
                }
                if (result == ExitResult.Waiting) Thread.Sleep(500);
            } while (result == ExitResult.Waiting);
            Console.WriteLine($"componentRequests={reviewed.Length} readback={result} samples={samples} readbackMs={watch.ElapsedMilliseconds}");
            Check(result == (scene == Scene.Reappear ? ExitResult.Reappeared : ExitResult.Empty), "readback result");
        }
        finally
        {
            try
            {
                // Separate event and exit code: teardown must never count as cooperation.
                if (signals.TryGetValue("cleanup", out var cleanup)) cleanup.Set();
                foreach (var m in members.Where(m => !completed.Contains(m.Held.Id))) End(m, Cleanup);
            }
            finally
            {
                foreach (var p in processes) p.Dispose();
                foreach (var signal in signals.Values) signal.Dispose();
            }
        }
    }
}
