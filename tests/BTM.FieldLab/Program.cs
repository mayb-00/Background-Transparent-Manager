using System.Diagnostics;
using BTM.Core;

if (args is ["--exit-rehearsal"]) return ExitRehearsalTrial.Run();
if (args is ["--exit-rehearsal-worker"]) return ExitRehearsalTrial.Worker();

// Live, self-owned child processes; role, visibility and sampling time are synthetic.
// No desktop interaction, process enumeration, system settings or forced shutdown.
if (args is ["--login-trial"]) { await LoginTrial.Run(); return 0; }
if (args is ["--fixture"]) return Fixture.Run();
if (args is ["--verify-fixture-bytes"]) return SettingTrial.VerifyPipe();
if (args is ["--setting-cycles"]) { await SettingTrial.Run(); return 0; }
if (args is ["--benchmark"]) return Matrix.Benchmark();
if (args is ["--matrix"]) return Matrix.Verify();
if (args is ["--live"]) return await LiveSuite.Run();
if (args is ["--batch-cycles"]) { await BatchTrial.Run(20); return 0; }
if (args is ["--worker"])
{
    Console.WriteLine("ready");
    await Task.WhenAny(Task.Run(Console.ReadLine), Task.Delay(30000));
    return 0;
}
if (args.Length != 0) return 2;
var children = new Dictionary<char, Process>();
var cases = new (string Name, string[] Frames, RunPhase Expected, StartClue Clue)[]
{
    ("editor", ["", "A", "", ""], RunPhase.Empty, StartClue.Appeared),
    ("browser", ["ABCD", "BC", "C", "", ""], RunPhase.Empty, StartClue.AlreadyPresent),
    ("messenger", ["AT", "T", "T"], RunPhase.InTray, StartClue.AlreadyPresent),
    ("late-helper", ["A", "AX", "X", "X"], RunPhase.BackgroundOnly, StartClue.AlreadyPresent),
    ("preexisting", ["X", "AX", "X", "X"], RunPhase.BackgroundOnly, StartClue.Appeared),
    ("transfer", ["AX", "X", "X", "", ""], RunPhase.Empty, StartClue.AlreadyPresent),
    ("service-replaced", ["AX", "X", "Y"], RunPhase.Settling, StartClue.AlreadyPresent),
    ("main-replaced", ["A", "B"], RunPhase.InUse, StartClue.Replacement),
    ("rapid-reopen", ["A", "", "B"], RunPhase.InUse, StartClue.Reopened),
    ("sampling-gap", ["A", "?", "", ""], RunPhase.Waiting, StartClue.Unknown),
    ("upgrade", ["A", "!", "!"], RunPhase.Waiting, StartClue.Unknown),
    ("hidden-main", ["H", "H"], RunPhase.InUse, StartClue.AlreadyPresent)
};
foreach (var scenario in cases)
{
    var series = new StudySeries();
    var at = DateTimeOffset.UnixEpoch;
    try
    {
        foreach (var frame in scenario.Frames)
        {
            foreach (var id in children.Keys.Except(frame).ToArray()) Stop(id);
            foreach (var id in frame.Where(char.IsAsciiLetter).Except(children.Keys).ToArray())
            {
                var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
                {
                    ArgumentList = { "--worker" }, UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true
                }) ?? throw new InvalidOperationException();
                children.Add(id, child);
                if (await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)) != "ready") throw new IOException();
            }
            var processes = children.Select(pair =>
            {
                var (id, child) = pair;
                if (child.HasExited) throw new IOException();
                var role = id switch { 'X' or 'Y' => Role.Background, 'T' => Role.Tray, _ => Role.Main };
                return new ObservedProcess(child.Id, child.StartTime.ToUniversalTime().Ticks, 0, role, id.ToString(),
                    child.PrivateMemorySize64, child.TotalProcessorTime.Ticks, role == Role.Main && id != 'H');
            }).ToArray();
            series.Add(new(at, processes, frame != "?", 0, frame == "!" ? "2" : "1"));
            at = at.AddSeconds(5);
        }
        if (series.Run.Phase != scenario.Expected || series.Run.Clue != scenario.Clue) throw new InvalidDataException(scenario.Name);
        Console.WriteLine($"{scenario.Name}: {scenario.Expected} / {scenario.Clue}");
    }
    finally { foreach (var id in children.Keys.ToArray()) Stop(id); }
}
if (Matrix.Verify() != 0) return 1;
return await LiveSuite.Run();

void Stop(char id)
{
    using var process = children[id];
    children.Remove(id);
    process.StandardInput.Close();
    if (!process.WaitForExit(10000) || process.ExitCode != 0) throw new IOException();
}
