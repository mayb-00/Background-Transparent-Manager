using System.Diagnostics;
using System.Security.Principal;
using System.Text.Json;
using BTM.Core;

namespace BTM.App;

internal static partial class CatalogRuntime
{
    // Reproduce the non-dispatch portion of the single-component checks. No ticket or action callback.
    internal static int ResidualCheck(string id)
    {
        using var output = new StreamWriter(Console.OpenStandardOutput());
        string stage = "catalog";
        var clock = Stopwatch.StartNew();
        int End(bool complete)
        {
            output.WriteLine(JsonSerializer.Serialize(new { Stage = stage, Complete = complete, ElapsedMs = clock.ElapsedMilliseconds,
                ActionAuthorized = false, IdleConfirmed = false, UserExitConfirmed = false }));
            return complete ? 0 : 1;
        }
        try
        {
            var profile = Load().Profiles.Single(p => p.Id == id);
            stage = "user";
            using var user = WindowsIdentity.GetCurrent();
            if (new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator)) return End(false);
            stage = "singleton";
            var row = Inspect(profile) with { Protection = CatalogKeep.Read(profile) };
            if (!row.CanFinish || row.Root == null) return End(false);
            stage = "keep";
            CatalogKeep.RequireUnchanged(row);
            stage = "lease";
            if (Mutex.TryOpenExisting(CatalogKeep.Lease, out var existing))
            {
                existing.Dispose();
                return End(false);
            }
            stage = "image";
            var pin = row.Pins.Single();
            var stamp = profile.Images.Single(s => s.File == pin.File);
            string path = Path.Combine(row.Root, pin.File);
            using var file = File.OpenRead(path);
            using var process = Process.GetProcessById(pin.Id);
            _ = process.SafeHandle;
            bool Same() => Pin(process, path, stamp, profile.Tree != null || profile.Pair != null) == pin;
            if (!Same()) return End(false);
            stage = "membership";
            if (!Refresh(row).Pins.SequenceEqual(row.Pins)) return End(false);
            stage = "shared";
            if (StudyLibrary.Load(true).Any(pair => pair.Rule.Components.Any(c =>
                Path.GetFileName(c.File).Equals(Path.GetFileName(pin.File), Eq)))) return End(false);
            stage = "service-or-child";
            CheckIndependent(process);
            stage = "audio-or-keep";
            AudioActivity.RequireNoActiveAudio(row);
            stage = "refresh";
            if (!Refresh(row).Pins.SequenceEqual(row.Pins)) return End(false);
            stage = "independence";
            CheckIndependent(process);
            stage = "window";
            if (!Same() || !HasOnlyExpectedWindows(pin.Id, 0)) return End(false);
            stage = "observed";
            return End(true);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return End(false); }
    }
}
