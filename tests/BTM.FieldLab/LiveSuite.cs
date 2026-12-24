using BTM.Core;
using System.Diagnostics;
using System.Runtime.InteropServices;

internal sealed class LabProcess : IDisposable
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CreateDesktopW(string name, nint device, nint mode, uint flags, uint access, nint security);
    [DllImport("user32.dll")]
    private static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);
    private static readonly string Token = Guid.NewGuid().ToString("N");
    private static readonly nint Desktop = CreateDesktopW("Field" + Token, 0, 0, 0, 0x00cf, 0);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    private readonly Process child;
    public bool Exited => child.HasExited;
    private nint handle;
    private long created;
    private bool closed;
    private LabProcess()
    {
        if (Desktop == 0) throw new IOException("Desktop unavailable");
        string file = Environment.ProcessPath!;
        if (!Path.GetFileNameWithoutExtension(file).Equals("BTM.FieldLab", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Start using the field lab apphost.");
        child = Process.Start(new ProcessStartInfo(file)
        {
            ArgumentList = { "--fixture" }, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true
        }) ?? throw new IOException();
    }
    public static async Task<LabProcess> Open()
    {
        var worker = new LabProcess();
        try
        {
            worker.child.StandardInput.WriteLine(Token);
            worker.handle = (nint)long.Parse(await worker.Read());
            worker.created = worker.child.StartTime.ToUniversalTime().Ticks;
            if (worker.Visible()) throw new InvalidDataException();
            return worker;
        }
        catch
        {
            worker.child.StandardInput.Close();
            worker.child.Dispose();
            throw;
        }
    }
    private async Task<string> Read() => await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10))
        ?? throw new IOException("Fixture unavailable; no interactive fallback.");
    private bool Visible()
    {
        bool? visible = null;
        var probe = new Thread(() =>
        {
            if (SetThreadDesktop(Desktop) && GetWindowThreadProcessId(handle, out uint pid) != 0 && pid == child.Id)
                visible = IsWindowVisible(handle);
        });
        probe.Start();
        if (!probe.Join(3000) || visible == null || child.HasExited || child.StartTime.ToUniversalTime().Ticks != created)
            throw new InvalidDataException("Fixture identity lost");
        return visible.Value;
    }
    public ObservedProcess Sample(Role role) => new(child.Id, created, BTM.App.ObservedParent.Read(child), role, role.ToString(),
        child.PrivateMemorySize64, child.TotalProcessorTime.Ticks, Visible()) { Io = BTM.App.ProcessIo.Read(child.SafeHandle) };
    public async Task<string> Send(string request)
    {
        child.StandardInput.WriteLine(request);
        return await Read();
    }
    public async Task End(string mode = "exit")
    {
        var clock = Stopwatch.StartNew();
        child.StandardInput.WriteLine(mode);
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        closed = true;
        if (child.ExitCode != (mode == "abnormal" ? 23 : 0) || mode == "delayed" && clock.ElapsedMilliseconds < 150)
            throw new InvalidDataException("Fixture exit mismatch");
    }
    public void Dispose()
    {
        try
        {
            child.StandardInput.Close();
            if (!closed && (!child.WaitForExit(10000) || child.ExitCode != 0)) throw new IOException("Fixture shutdown failed");
        }
        finally { child.Dispose(); }
    }
}

internal static class LiveSuite
{
    // Ground truth comes from the script and OS handles, not a second invocation of the classifier.
    private static void Require(bool value, string check)
    {
        if (!value) throw new InvalidDataException(check);
    }
    // Private desktop only. Shutdown is a cooperative command on the fixture's own pipe.
    private static async Task AfterUseTrial()
    {
        var card = new StudyRule(1, "AfterUse", "Fixture", "Synthetic", "1",
            [new("main.exe", Role.Main, "Main"), new("worker.exe", Role.Background, "Background")], []);
        var trace = new LifecycleTrace(card);
        int step = 0;
        AfterUseReport Observe(params ObservedProcess[] items)
        {
            var point = new StudyPoint(DateTimeOffset.UtcNow.AddSeconds(5 * step++), items, true, 0, "1");
            trace.Add(point);
            return trace.Inspect(card, [], point)!.AfterUse!;
        }
        using var primary = await LabProcess.Open();
        using var background = await LabProcess.Open();
        await primary.Send("show");
        Observe(primary.Sample(Role.Main), background.Sample(Role.Background));
        await primary.End();
        Observe(background.Sample(Role.Background));
        await background.Send("show");
        var hint = Observe(background.Sample(Role.Background));
        Require(hint is { Phase: AfterUsePhase.Background, Original: 1, NewWindowHints: 1 }, "late fixture window");
        await background.Send("hide");
        Require(Observe(background.Sample(Role.Background)).WindowHints == 0, "hidden fixture");
        await background.End();
        Observe(); Require(Observe().Phase == AfterUsePhase.Clear, "cooperative release");
        using var later = await LabProcess.Open();
        Require(Observe(later.Sample(Role.Background)) is { Original: 0, Later: 1, Reappearances: 1 }, "independent later instance");
        await later.End();
        Console.WriteLine("Live: isolated post-use window, cooperative release and later instance passed (synthetic time)");
    }
    public static async Task<int> Run()
    {
        var series = new StudySeries();
        int seconds = 0;
        void Frame(RuntimeState expected, string version, int login, params ObservedProcess[] items)
        {
            series.Add(new(DateTimeOffset.UnixEpoch.AddSeconds(seconds), items, true, login, version));
            seconds += 5;
            Require(series.Last!.State == expected, "state: " + expected);
        }
        using var driver = Process.GetCurrentProcess();
        var owner = new ObservedProcess(driver.Id, driver.StartTime.ToUniversalTime().Ticks, 0, Role.Main, "Main", 0, 0, false);
        var card = new StudyRule(1, "Fixture", "Fixture", "Synthetic", "1",
            [new("driver.exe", Role.Main, "Main"), new("job.exe", Role.Background, "Background")], []);
        var trace = new LifecycleTrace(card);
        trace.Add(new(DateTimeOffset.UnixEpoch, [owner], true, 0, "1"));
        await BatchTrial.Run(2);
        await OptionalTrial.Run();
        await SettingTrial.Run();
        await AfterUseTrial();
        using var main = await LabProcess.Open();
        using var helper = await LabProcess.Open();
        using var tray = await LabProcess.Open();
        var pair = new StudyPoint(DateTimeOffset.UnixEpoch.AddSeconds(5), [owner, helper.Sample(Role.Background), tray.Sample(Role.Background)], true, 0, "1");
        trace.Add(pair);
        Require(trace.Inspect(card, [], pair)?.Edges.Single() == new Relationship(1, 2, 1, 2), "native parent evidence");
        var repeat = pair with { At = pair.At.AddSeconds(5), Processes = [owner, tray.Sample(Role.Background), helper.Sample(Role.Background)] };
        trace.Add(repeat);
        Require(trace.Inspect(card, [], repeat)?.Edges.Single() == new Relationship(1, 2, 2, 2), "repeat must not inflate counts");
        Console.WriteLine("Live: independently checked two worker parent links and repeat counts");
        // Pipe traffic is real I/O, not evidence of downloads or synchronization.
        var io = new WorkReview();
        for (int i = 0; i < 3; i++)
        {
            if (i > 0) Require(await helper.Send("sync") == "0:0:0", "empty payload");
            var sample = helper.Sample(Role.Background);
            io.Add(new(DateTimeOffset.UtcNow.AddSeconds(i), [sample], true, 0, "1"));
        }
        Require(io.Current.Writes == CounterTrend.Repeated && io.Current.Question == WorkQuestion.CheckActivity, "worker pipe activity");
        Console.WriteLine("Live: repeated worker pipe writes are activity, not a task identification");
        Frame(RuntimeState.Absent, "1", 0);
        await main.Send("show");
        Frame(RuntimeState.Visible, "1", 0, main.Sample(Role.Main), tray.Sample(Role.Tray));
        Require(await main.Send("login-on") == "0:0:1", "virtual login");
        await main.Send("hide");
        Frame(RuntimeState.MainHidden, "1", 1, main.Sample(Role.Main), tray.Sample(Role.Tray));
        Require(await main.Send("login-off") == "0:0:0", "virtual rollback");
        Frame(RuntimeState.MainHidden, "1", 0, main.Sample(Role.Main));
        Require(series.Behavior.Facts.LoginChanges == 2, "login evidence");
        await main.End("delayed");
        Frame(RuntimeState.Tray, "1", 0, tray.Sample(Role.Tray));
        Require(series.Run.Phase == RunPhase.InTray, "tray survives");
        await tray.End();
        for (int i = 1; i <= 3; i++)
        {
            string expected = $"{1024 * i}:{512 * i * (i + 1)}:0";
            Require(await helper.Send("transfer") == expected && await helper.Send("sync") == expected, "transfer contents");
            Frame(RuntimeState.Background, "1", 0, helper.Sample(Role.Background));
        }
        Require(series.Run.Phase == RunPhase.BackgroundOnly && !series.Run.Finished, "preserve task");
        var audio = (await helper.Send("media")).Split(':');
        Require(audio[0] == "1024" && int.Parse(audio[1]) > 100000, "media work");
        var shared = helper.Sample(Role.Background);
        var point = new StudyPoint(DateTimeOffset.UnixEpoch, [shared], true, 0, "1");
        Require(RolePlate.From([point, point]).Processes == 1, "shared instance");
        using var replacement = await LabProcess.Open();
        await replacement.Send("show");
        Frame(RuntimeState.Visible, "1", 0, replacement.Sample(Role.Main), shared);
        Require(series.Run.Clue == StartClue.Reopened, "reopen");
        using var pin = BTM.App.ObservedExit.TryPin(replacement.Sample(Role.Main), [Environment.ProcessPath!], _ => { });
        Require(pin != null && pin.ReturnedZero() == null, "live instance has no exit status");
        await replacement.End("abnormal");
        Require(pin!.ReturnedZero() == false, "pinned nonzero result");
        Frame(RuntimeState.Background, "2", 0, helper.Sample(Role.Background));
        Require(series.Run.Phase == RunPhase.Interrupted, "version boundary");
        await helper.End();
        Frame(RuntimeState.Absent, "2", 0); Frame(RuntimeState.Absent, "2", 0);
        Require(!series.Run.Finished, "old exit not inherited");
        Console.WriteLine("Live: private windows, virtual login, delayed exit, tray role, transfer, sync, media, shared, reopen, nonzero exit and upgrade passed");
        return 0;
    }
}
