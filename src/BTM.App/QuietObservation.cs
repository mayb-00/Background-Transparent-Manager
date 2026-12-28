using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using BTM.Core;

namespace BTM.App;

// A single bounded subscription, not an autorun agent. No process/control write access.
internal static class QuietObservation
{
    [DllImport("advapi32.dll")]
    private static extern int RegNotifyChangeKeyValue(SafeRegistryHandle key, bool subtree, uint filter,
        SafeWaitHandle signal, bool async);
    [DllImport("kernel32.dll")]
    private static extern SafeWaitHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")]
    private static extern bool GetProcessTimes(SafeWaitHandle process, out long creation, out long exit, out long kernel, out long user);

    private sealed class ExitSignal : WaitHandle
    {
        public ExitSignal(DeskPin pin)
        {
            SafeWaitHandle = OpenProcess(0x101000, false, pin.Id); // synchronize + query limited information
            if (SafeWaitHandle.IsInvalid || !GetProcessTimes(SafeWaitHandle, out long born, out _, out _, out _) ||
                DateTime.FromFileTimeUtc(born).Ticks != pin.Created || WaitOne(0))
            {
                Dispose();
                throw new InvalidDataException();
            }
        }
    }

    internal static int Report(string id, string seconds)
    {
        if (!int.TryParse(seconds, out int duration) || duration is < 5 or > 300) return 2;
        using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        try
        {
            var profile = CatalogRuntime.Load().Profiles.Single(p => p.Id == id);
            var result = Wait(profile, duration, CancellationToken.None, null, (count, login) =>
                output.WriteLine(JsonSerializer.Serialize(new { state = "armed", count, login, actionAuthorized = false })));
            output.WriteLine(JsonSerializer.Serialize(new { state = result.State, wake = result.Wake, elapsedMs = result.Elapsed,
                login = result.Login, count = result.Count, actionAuthorized = false }));
            return result.State == "incomplete" ? 1 : 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            output.WriteLine("{\"state\":\"incomplete\",\"actionAuthorized\":false}");
            return 1;
        }
    }

    internal sealed record Result(string State, string Wake, long Elapsed, string Login, int Count);

    internal static Result Wait(OfflineProfile profile, int duration, CancellationToken token, DeskRow? expected,
        Action<int, string> armed)
    {
        var clock = Stopwatch.StartNew();
        var exits = new List<ExitSignal>();
        try
        {
            token.ThrowIfCancellationRequested();
            using var signal = new ManualResetEvent(false);
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run") ?? throw new IOException();
            if (RegNotifyChangeKeyValue(key.Handle, false, 4, signal.SafeWaitHandle, true) != 0) throw new IOException();
            var row = CatalogRuntime.Inspect(profile);
            if (!row.Current || row.Pins.Length is 0 or > 60) throw new InvalidDataException();
            if (expected != null && (expected.Profile != profile || !expected.Current || expected.Root != row.Root ||
                QuietReview.Compare(expected.Pins, row.Pins) != "same-sample")) throw new InvalidDataException();
            foreach (var pin in row.Pins) exits.Add(new(pin));
            var before = CatalogDesk.LoginHint(row);
            if (before.Signal == LoginSignal.Unknown || signal.WaitOne(0)) throw new IOException();
            armed(exits.Count, before.Signal.ToString());
            WaitHandle[] sources = [signal, .. exits, token.WaitHandle];
            int index = WaitHandle.WaitAny(sources, duration * 1000);
            token.ThrowIfCancellationRequested();
            string wake = index switch { 0 => "run-key", WaitHandle.WaitTimeout => "deadline", _ => "member-exit" };
            // Teardown often spans several original processes. Wait only on held handles,
            // with one shared grace budget. Never follow a replacement process.
            if (wake == "member-exit")
            {
                long until = clock.ElapsedMilliseconds + 2500;
                foreach (var handle in exits)
                    if (WaitHandle.WaitAny([token.WaitHandle, handle], (int)Math.Max(0, until - clock.ElapsedMilliseconds)) != 1) break;
            }
            token.ThrowIfCancellationRequested();
            var after = CatalogRuntime.Refresh(row);
            token.ThrowIfCancellationRequested();
            var login = CatalogDesk.LoginHint(after);
            if (login.Signal == LoginSignal.Unknown) throw new IOException();
            var state = QuietReview.Compare(row.Pins, after.Pins);
            return new(state, wake, clock.ElapsedMilliseconds, login.Signal.ToString(), after.Pins.Length);
        }
        finally { foreach (var handle in exits) handle.Dispose(); }
    }
}
