using System.Diagnostics;
using System.Text.Json;
using BTM.Core;

namespace BTM.App;

internal static partial class CatalogRuntime
{
    internal static int Departure(string id)
    {
        using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        var held = new Dictionary<int, Process>();
        long start = Environment.TickCount64;
        string phase = "initial";
        long scanStarted = 0;
        void Emit(string state) => output.WriteLine(JsonSerializer.Serialize(new
        {
            State = state, Phase = phase, ScanStartMs = scanStarted, Ms = Environment.TickCount64 - start,
            UserExitConfirmed = false, ActionAuthorized = false
        }));
        try
        {
            var profile = Load().Profiles.Single(p => p.Id == id);
            var row = Inspect(profile);
            if (!row.Current || row.Root == null || row.Window is not { } main || row.Pins.Length is < 2 or > 60 ||
                profile.Residual == "") throw new InvalidDataException();
            phase = "hold";
            var guard = row.Pins.Single(p => p.File == profile.Residual);
            foreach (var pin in row.Pins)
            {
                var process = Process.GetProcessById(pin.Id);
                held.Add(pin.Id, process);
                _ = process.SafeHandle;
                if (process.HasExited || process.StartTime.ToUniversalTime().Ticks != pin.Created ||
                    !HasOnlyExpectedWindows(pin.Id, (nint)pin.Window)) throw new InvalidOperationException();
            }
            phase = "lineage";
            var witness = new DepartureWitness(profile, row.Pins, ObservedParent.Read(held[guard.Id]));
            if (!Refresh(row).Pins.ToHashSet().SetEquals(row.Pins) || held.Values.Any(p => p.HasExited))
                throw new InvalidOperationException();
            Emit("armed");
            Process root = held[main.Id];
            bool hidden = false;
            while (!witness.Finished)
            {
                phase = "wait";
                if (!root.HasExited)
                {
                    if (!root.WaitForExit(500) && Environment.TickCount64 - start < 90000)
                    {
                        var window = (nint)main.Window;
                        if (IsWindowVisible(window))
                        {
                            if (hidden || GetWindowThreadProcessId(window, out int idNow) != main.WindowThread ||
                                idNow != main.Id || !HasOnlyExpectedWindows(main.Id, window)) throw new InvalidOperationException();
                        }
                        else
                        {
                            if (!HasOnlyExpectedWindows(main.Id, 0)) throw new InvalidOperationException();
                            if (!hidden) Emit("Hidden");
                            hidden = true;
                        }
                        continue;
                    }
                    if (root.HasExited) Thread.Sleep(1200);
                }
                else Thread.Sleep(1200);
                scanStarted = Environment.TickCount64 - start;
                if (scanStarted >= 90000) { Emit("Expired"); return 1; }
                phase = "scan";
                var sample = Refresh(row);
                phase = "membership";
                foreach (var pair in held)
                {
                    var pin = sample.Pins.SingleOrDefault(p => p.Id == pair.Key);
                    if (pair.Value.HasExited != (pin == null) || pin != null && !HasOnlyExpectedWindows(pin.Id, (nint)pin.Window))
                        throw new InvalidOperationException();
                }
                phase = "outcome";
                int? code = root.HasExited ? root.ExitCode : null;
                var stage = witness.Observe(Environment.TickCount64 - start, sample.Pins, code);
                Emit(stage.ToString());
            }
            return witness.Stage is DepartureStage.Candidate or DepartureStage.Empty ? 0 : 1;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Emit("Retain"); return 1; }
        finally { foreach (var process in held.Values) process.Dispose(); }
    }
}
