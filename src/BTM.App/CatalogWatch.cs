using BTM.Core;
using System.Text.Json;

namespace BTM.App;

internal static class CatalogWatch
{
    // One interactive observation. Do not infer cause or dispatch an action, even after verification.
    internal static int Report(string id, string seconds)
    {
        using var writer = new StreamWriter(Console.OpenStandardOutput());
        if (!int.TryParse(seconds, out int duration) || duration is < 5 or > 300) return 2;
        int samples = 0;
        long start = Environment.TickCount64;
        int Done(string state, int code, int? count = null)
        {
            writer.WriteLine(JsonSerializer.Serialize(new { state, samples, elapsedMs = Environment.TickCount64 - start,
                count, cause = "unknown", actionAuthorized = false }));
            return code;
        }
        try
        {
            var profile = CatalogRuntime.Load().Profiles.Single(p => p.Id == id);
            var before = CatalogRuntime.Inspect(profile);
            if (!before.Current || before.Pins.Length != 0) return Done("baseline-required", 1);
            long until = Environment.TickCount64 + duration * 1000L;
            bool triggered = false;
            while (Environment.TickCount64 < until)
            {
                var hint = CatalogRuntime.HintScan([profile])[id];
                samples++;
                triggered = hint.Named > 0 || hint.Unlisted > 0 || hint.Unresolved > 0;
                if (triggered) break;
                Thread.Sleep(1000);
            }
            var after = CatalogRuntime.Refresh(before);
            if (after.Pins.Length > 0) return Done("appeared", 0, after.Pins.Length);
            return Done(triggered ? "unconfirmed-hint" : "no-confirmed-arrival", 0);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return Done("incomplete", 1); }
    }
}
