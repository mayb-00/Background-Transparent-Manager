using System.Diagnostics;
using System.Text;
using System.Text.Json;
using BTM.Core;

namespace BTM.App;

// One bounded observation of an externally launched app. No application activation or preference writes.
internal static class ArrivalCommand
{
    internal static int Run(string[] args)
    {
        using var stream = Console.OpenStandardOutput();
        if (stream == Stream.Null) return 2;
        using var output = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
        int Emit(string state, int code, TimeSpan? delay = null)
        {
            output.WriteLine(JsonSerializer.Serialize(new { state, source = "unverified", creationToSampleMs = (long?)delay?.TotalMilliseconds }));
            return code;
        }
        try
        {
            if (args is not ["--await-card", var file]) return Emit("usage", 2);
            var card = RulePicker.ReadCard(file);
            var track = new ActivationTrack(card.Version);
            var first = StudyInventory.Read(card);
            var clock = Stopwatch.StartNew();
            var initial = track.Observe(first, TimeSpan.Zero);
            if (initial != ActivationChange.Idle || first.State != RuntimeState.Absent)
                return Emit(initial == ActivationChange.Interrupted ? "unverified" : "not-idle", 1);
            Emit("ready", 0);
            TimeSpan due = TimeSpan.FromSeconds(5), limit = TimeSpan.FromSeconds(90);
            while (clock.Elapsed < limit)
            {
                Thread.Sleep(ArrivalHint.IntervalMs);
                var now = clock.Elapsed;
                if (now >= limit) break;
                if (now < due && (!track.Waiting(now) || track.Request(now, ArrivalHint.Present(card.Main), false) == WakeReason.None)) continue;
                var point = StudyInventory.Read(card);
                now = clock.Elapsed;
                if (now >= limit) break;
                var change = track.Observe(point, now);
                if (change == ActivationChange.Interrupted) return Emit("interrupted", 1);
                if (change == ActivationChange.Appeared && point.Processes.All(p => p.Created > first.At.UtcTicks && p.Source != ParentHint.Manager))
                    return Emit("observed", 0, track.SampleDelay);
                if (point.State != RuntimeState.Absent) return Emit("ambiguous", 1);
                due = now + TimeSpan.FromSeconds(5);
            }
            return Emit("timeout", 1);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            try { return Emit("unavailable", 1); } catch (IOException) { return 1; }
        }
    }
}
