using BTM.Core;
using System.Diagnostics;
using System.Text.Json;

namespace BTM.App;

internal static class CatalogArrivals
{
    internal static int Report(string duration, string[] ids)
    {
        if (!int.TryParse(duration, out int seconds) || seconds is < 5 or > 300 ||
            ids.Length is < 2 or > 13 || ids.Distinct().Count() != ids.Length) return 2;
        using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        var clock = Stopwatch.StartNew();
        var window = new ScanWindow();
        ScanWindow.Summary? timing = null;
        var run = Guid.NewGuid().ToString("N");
        bool partial = false;
        void Emit(string? id, string state, int? count = null) => output.WriteLine(JsonSerializer.Serialize(new
        {
            run, id, state, count, scans = window.Count, ms = clock.ElapsedMilliseconds, cause = "unknown", actionAuthorized = false, timing
        }));
        try
        {
            var catalog = CatalogRuntime.Load().Profiles.ToDictionary(p => p.Id);
            if (!ids.All(catalog.ContainsKey)) return 2;
            var waiting = new Dictionary<string, DeskRow>();
            foreach (var id in ids)
            {
                DeskRow row;
                try { row = CatalogRuntime.Inspect(catalog[id]); }
                catch (Exception e) when (e is not OutOfMemoryException) { Emit(id, "incomplete"); partial = true; continue; }
                if (!row.Current || row.Root == null) { Emit(id, "incomplete"); partial = true; }
                else if (row.Pins.Length != 0) Emit(id, "preexisting", row.Pins.Length);
                else waiting.Add(id, row);
            }
            if (waiting.Count == 0) { Emit(null, "no-targets"); return 1; }
            var batch = new ArrivalBatch(waiting.Select(x => (x.Key, Path.GetFileName(x.Value.Profile.Images[0].File))).ToArray());
            Emit(null, "armed", waiting.Count);
            var active = Stopwatch.StartNew();
            using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            var token = budget.Token;
            DeskPin[]? Inspect(string id)
            {
                try { return CatalogRuntime.Refresh(waiting[id]).Pins; }
                catch (Exception e) when (e is not OutOfMemoryException) { return null; }
            }
            var pending = new HashSet<string>();
            var late = new Dictionary<string, ArrivalBatch.Late>();
            try
            {
                while (waiting.Count > 0 && !token.IsCancellationRequested)
                {
                    batch.ReopenDue(clock.ElapsedMilliseconds);
                    var hints = StudyDiscovery.ArrivalHints(batch, token);
                    window.Sample(active.ElapsedMilliseconds);
                    pending.UnionWith(hints);
                    foreach (var (id, follow) in late.ToArray())
                    {
                        token.ThrowIfCancellationRequested();
                        var pins = Inspect(id);
                        token.ThrowIfCancellationRequested();
                        string state = follow.Observe(pins, clock.ElapsedMilliseconds);
                        Emit(id, state, pins?.Length);
                        if (state == "late-check") continue;
                        late.Remove(id);
                        waiting.Remove(id);
                        pending.Remove(id);
                    }
                    if (hints.Length != 0)
                    {
                        var first = new Dictionary<string, (DeskPin[]? Pins, long At)>();
                        foreach (var id in hints)
                        {
                            token.ThrowIfCancellationRequested();
                            first[id] = (Inspect(id), clock.ElapsedMilliseconds);
                        }
                        if (token.WaitHandle.WaitOne(2200)) break;
                        foreach (var id in hints)
                        {
                            token.ThrowIfCancellationRequested();
                            var second = Inspect(id);
                            token.ThrowIfCancellationRequested();
                            var state = ArrivalBatch.Decide(first[id].Pins, second, catalog[id].Images[0].File,
                                clock.ElapsedMilliseconds - first[id].At);
                            if (state == "unconfirmed-hint" && first[id].Pins is { Length: 0 } && second is { Length: 0 } &&
                                batch.RetryEmptyHint(id, clock.ElapsedMilliseconds))
                            {
                                Emit(id, "hint-deferred", 0);
                                continue;
                            }
                            if (state != "stable-arrival") partial = true;
                            Emit(id, state, second?.Length);
                            var main = catalog[id].Images[0].File;
                            if (state == "retain-changed" && second is { Length: > 0 and <= 60 } && second.Any(p => p.File == main))
                            {
                                late[id] = new(second, main, clock.ElapsedMilliseconds);
                                continue;
                            }
                            waiting.Remove(id);
                            pending.Remove(id);
                        }
                    }
                    if (waiting.Count > 0 && token.WaitHandle.WaitOne(5000)) break;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            var summary = window.Measure(seconds * 1000L, active.ElapsedMilliseconds);
            foreach (var id in waiting.Keys) Emit(id, pending.Contains(id) ? "hint-expired" : "deadline");
            timing = summary;
            partial |= pending.Count > 0;
            Emit(null, waiting.Count == 0 ? "finished" : "expired");
            return partial ? 1 : 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Emit(null, "incomplete"); return 1; }
    }
}
