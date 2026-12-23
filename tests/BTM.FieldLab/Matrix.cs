using System.Diagnostics;
using BTM.Core;

internal static class Matrix
{
    private static readonly ObservedProcess Main = new(10, 100, 0, Role.Main, "播放器", 1024, 0, true);
    private static readonly ObservedProcess Task = new(20, 200, 10, Role.Background, "缓存组件", 256, 0, false);
    private static readonly ObservedProcess Tray = Task with { Id = 30, Role = Role.Tray };
    private static StudyPoint Point(int t, int code) => new(DateTimeOffset.UnixEpoch.AddSeconds(t), code switch
    {
        1 => [Task], 2 => [Tray], 3 => [Main], 4 => [Task with { Created = 201 }],
        5 => [Main with { Visible = false }], _ => []
    }, code != 6, 0, code == 7 ? "2.0" : "1.0");

    // Independent truth table: two post-main snapshots. Never derive expectations from StudyPoint.State.
    internal static int Verify()
    {
        ProtocolMatrix.Verify();
        WorkMatrix.Verify();
        int n = 0, clear = 0, background = 0, mismatch = 0;
        var failures = new Dictionary<string, int>();
        foreach (int initial in new[] { 0, 1, 3, 5 })
        foreach (int first in Enumerable.Range(0, 8))
        foreach (int last in Enumerable.Range(0, 8))
        foreach (int gap in new[] { -1, 0, 1, 4, 5, 6, 20, 21 })
        {
            bool stable = initial is 3 or 5 && gap is >= 5 and <= 20;
            bool empty = stable && first == 0 && last == 0;
            bool persisted = stable && first is 1 or 4 && first == last;
            var series = new StudySeries { ExpectedVersion = "1.0" };
            series.Add(Point(0, initial)); series.Add(Point(5, first)); series.Add(Point(5 + gap, last));
            bool actualClear = series.Run.Phase == RunPhase.Empty;
            bool actualTask = series.Run.Phase == RunPhase.BackgroundOnly;
            bool enteredUse = initial is 3 or 5 || first is 3 or 5;
            RunPhase expected = gap is <= 0 or > 20 || last is 6 or 7 ? RunPhase.Interrupted :
                last is 3 or 5 ? RunPhase.InUse : last == 2 ? RunPhase.InTray :
                first is 6 or 7 || !enteredUse ? RunPhase.Waiting : empty ? RunPhase.Empty :
                persisted ? RunPhase.BackgroundOnly : RunPhase.Settling;
            if (series.Run.Phase != expected || empty != actualClear || persisted != actualTask ||
                ObservationPlan.EndSingleFollow(UsageGoal.Observe, series.Run.Phase) != empty ||
                ObservationPlan.EndSingleFollow(UsageGoal.PreferQuiet, series.Run.Phase) != (empty || persisted) ||
                ObservationPlan.EndSingleFollow(UsageGoal.FinishTasks, series.Run.Phase))
            {
                mismatch++;
                string kind = $"{first}/{last}/{expected}/{series.Run.Phase}";
                failures[kind] = failures.GetValueOrDefault(kind) + 1;
            }
            n++; if (empty) clear++; if (persisted) background++;
        }
        Console.WriteLine($"Matrix: cases={n} clear={clear} background={background} mismatch={mismatch}");
        foreach (var error in failures.Take(20)) Console.WriteLine(error);
        if (mismatch != 0 || clear != 6 || background != 12) return 1;
        CheckComponents();
        return Profiles();
    }
    private static void CheckComponents()
    {
        var card = StudyExample.Cards()[0];
        int cases = 0, survivors = 0;
        foreach (int parent in new[] { 0, Main.Id, 999 })
        foreach (int before in Enumerable.Range(0, 4))
        foreach (int after in Enumerable.Range(0, 4))
        foreach (int end in Enumerable.Range(0, 4))
        foreach (int delay in new[] { 1, 4, 5, 10, 20 })
        {
            // Bits select two independent worker identities, not the engine's interpretation of a role.
            StudyPoint Sample(int t, bool main, int mask)
            {
                var items = new List<ObservedProcess>();
                if (main) items.Add(Main);
                for (int bit = 0; bit < 2; bit++)
                    if ((mask & 1 << bit) != 0) items.Add(Task with { Id = Task.Id + bit, Parent = parent });
                return Point(t, 0) with { Processes = [.. items] };
            }
            var trace = new LifecycleTrace(card);
            trace.Add(Sample(0, true, before)); trace.Add(Sample(5, false, after));
            var tail = Sample(5 + delay, false, end);
            trace.Add(tail);
            var graph = trace.Inspect(card, [], tail)!;
            bool stays = (before & after & end) != 0 && delay >= 5;
            bool linked = parent == Main.Id && before != 0;
            if (graph.Nodes[1].Behavior.Contains(ComponentBehavior.Outlasted) != stays ||
                graph.Edges.Length != (linked ? 1 : 0) || graph.Edges.Any(e => e.Frames != 1 || e.DistinctStarts != 0))
                throw new InvalidDataException("component identity or parent mismatch");
            cases++; if (stays) survivors++;
        }
        Console.WriteLine($"Component matrix: cases={cases} survivors={survivors} mismatch=0");
    }
    private static int Profiles()
    {
        // Fictional fixtures with independent expected outcomes, not certifications of named applications.
        var core = StudyExample.Cards()[0];
        var profiles = new (string Name, int[] Script, Coverage Level, Pattern Flag, ReviewStep Step)[]
        {
            ("ordinary", [0, 3, 0, 0], Coverage.L3, Pattern.Cleared, ReviewStep.RepeatCycle),
            ("hidden", [0, 3, 5], Coverage.L2, Pattern.Hidden, ReviewStep.PreserveTasks),
            ("tray", [0, 3, 2, 2], Coverage.L2, Pattern.Tray, ReviewStep.PreserveTasks),
            ("sync", [0, 3, 1, 1, 0, 0], Coverage.L3, Pattern.Persistent, ReviewStep.PreserveTasks),
            ("preexisting", [1, 3, 1, 1], Coverage.L2, Pattern.Preexisting, ReviewStep.PreserveTasks),
            ("restart", [0, 3, 0, 3], Coverage.L2, Pattern.Replacement, ReviewStep.CheckActivation),
            ("reappeared", [0, 3, 0, 0, 1], Coverage.L3, Pattern.Returned, ReviewStep.CheckActivation),
            ("shared", [0, 3, 0, 0], Coverage.L3, Pattern.Shared, ReviewStep.ReviewSharing)
        };
        foreach (var p in profiles)
        {
            var card = core with { Components = [.. core.Components, new("tray.exe", Role.Tray, Tray.Label)] };
            var trace = new LifecycleTrace(card);
            var points = p.Script.Select((x, i) => Point(i * 5, x)).ToArray();
            foreach (var point in points) trace.Add(point);
            var result = Adaptation.Assess(card, p.Name == "shared" ? StudyExample.Cards() : [], points[^1], trace);
            if (result.Level != p.Level || !result.Patterns.Contains(p.Flag) || !result.Steps.Contains(p.Step))
                throw new InvalidDataException(p.Name);
        }
        Console.WriteLine($"Adaptation: {profiles.Length} scripted evidence and review plans passed");
        return 0;
    }
    internal static int Benchmark()
    {
        var sessions = Enumerable.Range(0, 16).Select(i =>
        {
            var card = new StudyRule(1, "Fixture", $"Lab{i}", "Fixture", "1", [new("demo.exe", Role.Main, "app")], []);
            return (card, series: new StudySeries { ExpectedVersion = "1" }, trace: new LifecycleTrace(card));
        }).ToArray();
        var clock = Stopwatch.StartNew();
        for (int frame = 0; frame <= 360; frame++)
        foreach (var (_, series, trace) in sessions)
        {
            var point = new StudyPoint(DateTimeOffset.UnixEpoch.AddSeconds(5 * frame), frame % 4 == 1 ?
                [new(1, frame, 0, Role.Main, "app", 0, 0, true)] : [], true, 0, "1");
            series.Add(point);
            trace.Add(point);
            series.Note(point.At, "fixture");
        }
        foreach (var (card, series, trace) in sessions)
        {
            if (series.Samples.Count != 45 || series.Events.Count != 200 || trace.CompletedCycles != 90 ||
                StudyProtocol.Review(card, [], series.Last, trace).Cycles != 90) return 1;
        }
        Console.WriteLine($"Synthetic 16 cards x 361 frames: 90 cycles each, retained 45 samples / 200 events, elapsed_ms={clock.Elapsed.TotalMilliseconds:F1}");
        var cards = StudyExample.Shelf();
        foreach (int size in new[] { 1, 8, 32, 128 })
        {
            var point = Point(0, 0) with { Processes = [Main, .. Enumerable.Range(1, size - 1).Select(i => Task with { Id = i + 20 })] };
            var times = new double[256];
            for (int i = 0; i < 16; i++)
            {
                ApplicationStudy.Describe(cards[0], cards, point);
                Adaptation.Assess(cards[0], cards, point);
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < times.Length; i++)
            {
                long begin = Stopwatch.GetTimestamp();
                var dossier = ApplicationStudy.Describe(cards[0], cards, point);
                var plan = Adaptation.Assess(cards[0], cards, point);
                if (dossier.Links.Sum(l => l.Instances) != size || plan.Components.Sum(c => c.Instances) != size) return 1;
                times[i] = Stopwatch.GetElapsedTime(begin).TotalMicroseconds;
            }
            long allocated = (GC.GetAllocatedBytesForCurrentThread() - bytes) / times.Length;
            Array.Sort(times);
            Console.WriteLine($"Dossier n={size} p50_us={times[127]:F1} p95_us={times[243]:F1} managed_B={allocated}");
            var trace = new LifecycleTrace(cards[0]);
            var frames = Enumerable.Range(0, 272).Select(i => point with { At = point.At.AddSeconds(5 * i) }).ToArray();
            for (int i = 0; i < 16; i++) trace.Add(frames[i]);
            bytes = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < times.Length; i++)
            {
                long begin = Stopwatch.GetTimestamp();
                trace.Add(frames[i + 16]);
                times[i] = Stopwatch.GetElapsedTime(begin).TotalMicroseconds;
            }
            allocated = (GC.GetAllocatedBytesForCurrentThread() - bytes) / times.Length;
            if (trace.Inspect(cards[0], cards, frames[^1])?.Frames != 272) return 1;
            Array.Sort(times);
            Console.WriteLine($"Timeline n={size} p50_us={times[127]:F1} p95_us={times[243]:F1} managed_B={allocated}");
        }
        return 0;
    }
}
