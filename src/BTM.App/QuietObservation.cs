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

    internal static int Report(string id, string seconds, bool follow = false, bool window = false)
    {
        if (!int.TryParse(seconds, out int duration) || duration is < 5 or > 300) return 2;
        using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        var run = Guid.NewGuid().ToString("N");
        string stage = "setup";
        try
        {
            var profile = CatalogRuntime.Load().Profiles.Single(p => p.Id == id);
            var result = Wait(profile, duration, CancellationToken.None, null, (count, login) =>
                output.WriteLine(JsonSerializer.Serialize(new { id, run, state = "armed", count, login, actionAuthorized = false })), follow, value => stage = value, window);
            output.WriteLine(JsonSerializer.Serialize(new { id, run, state = result.State, wake = result.Wake, elapsedMs = result.Elapsed, samples = result.Samples,
                login = result.Login, count = result.Count, actionAuthorized = false }));
            return result.State == "incomplete" ? 1 : 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            output.WriteLine(JsonSerializer.Serialize(new { run, stage, state = "incomplete", actionAuthorized = false }));
            return 1;
        }
    }

    internal sealed record Point(long Ms, int Count);
    internal sealed record Result(string State, string Wake, long Elapsed, string Login, int Count, List<Point> Samples);

    internal static Result Wait(OfflineProfile profile, int duration, CancellationToken token, DeskRow? expected,
        Action<int, string> armed, bool follow = false, Action<string>? phase = null, bool window = false, DeskPin? hidden = null, string? expectedLogin = null)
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
            if (expectedLogin != null && expectedLogin != before.Signal.ToString()) throw new InvalidDataException();
            var original = window ? row.Window ?? throw new InvalidDataException() : hidden;
            if (original != null && WindowInterval.Visible(original) != window) throw new InvalidDataException();
            armed(exits.Count, before.Signal.ToString());
            WaitHandle[] sources = [signal, .. exits, token.WaitHandle];
            phase?.Invoke("waiting");
            int index;
            long limit = clock.ElapsedMilliseconds + duration * 1000;
            do
            {
                int left = (int)Math.Max(0, limit - clock.ElapsedMilliseconds);
                index = WaitHandle.WaitAny(sources, original == null ? left : Math.Min(1000, left));
                if (index != WaitHandle.WaitTimeout || original == null || clock.ElapsedMilliseconds >= limit) break;
                if (WindowInterval.Visible(original) == window) continue;
                index = WaitHandle.WaitAny(sources, 0);
                if (index == WaitHandle.WaitTimeout) index = -1;
                break;
            } while (true);
            token.ThrowIfCancellationRequested();
            if (follow && index == 0 && exits.Any(h => h.WaitOne(0)))
                throw new InvalidDataException(); // overlapping notifications: protect, never assign cause
            string wake = index switch { -1 => "window-change", 0 => "run-key", WaitHandle.WaitTimeout => "deadline", _ => "member-exit" };
            // Teardown often spans several original processes. Wait only on held handles,
            // with one shared grace budget. Never follow a replacement process.
            if (wake == "member-exit")
            {
                long until = clock.ElapsedMilliseconds + (follow ? 6500 : 2500);
                foreach (var handle in exits)
                    if (WaitHandle.WaitAny([token.WaitHandle, handle], (int)Math.Max(0, until - clock.ElapsedMilliseconds)) != 1) break;
                // Delay the first observation, never retry a failed identity check.
                if (follow && exits.All(h => h.WaitOne(0)) && token.WaitHandle.WaitOne(650))
                    throw new OperationCanceledException(token);
            }
            token.ThrowIfCancellationRequested();
            phase?.Invoke(exits.All(h => h.WaitOne(0)) ? "first-empty-check" : "first-live-check");
            var after = CatalogRuntime.Refresh(row);
            token.ThrowIfCancellationRequested();
            var samples = new List<Point> { new(clock.ElapsedMilliseconds, after.Pins.Length) };
            var state = QuietReview.Compare(row.Pins, after.Pins);
            if (wake == "window-change")
            {
                state = "retain-changed";
                if (window && WindowDeparture.Matches(row.Pins, after.Pins) && WindowInterval.RemainsHidden(original!, sources))
                {
                    var first = after;
                    after = CatalogRuntime.Refresh(row);
                    samples.Add(new(clock.ElapsedMilliseconds, after.Pins.Length));
                    state = WindowDeparture.Review(row.Pins, first.Pins, after.Pins, samples[1].Ms - samples[0].Ms,
                        WaitHandle.WaitAny(sources, 0) != WaitHandle.WaitTimeout || WindowInterval.Visible(original!));
                }
            }
            if (follow && wake == "member-exit")
            {
                var review = new ExitFollowup(row.Pins);
                var decision = review.Observe(samples[0].Ms, after.Pins);
                while (decision.Next == "sample")
                {
                    if (token.WaitHandle.WaitOne(5100)) throw new OperationCanceledException(token);
                    phase?.Invoke("delayed-check");
                    after = CatalogRuntime.Refresh(row);
                    token.ThrowIfCancellationRequested();
                    samples.Add(new(clock.ElapsedMilliseconds, after.Pins.Length));
                    decision = review.Observe(samples[^1].Ms, after.Pins);
                }
                state = decision.State;
            }
            phase?.Invoke("login-check");
            var login = CatalogDesk.LoginHint(after);
            if (login.Signal == LoginSignal.Unknown) throw new IOException();
            if (wake == "window-change" && (exits.Any(h => h.WaitOne(0)) || WindowInterval.Visible(original!)))
                state = "retain-changed";
            if ((wake == "window-change" || follow && wake == "member-exit") && (signal.WaitOne(0) || login != before))
                state = "retain-changed";
            token.ThrowIfCancellationRequested();
            return new(state, wake, clock.ElapsedMilliseconds, login.Signal.ToString(), after.Pins.Length, samples);
        }
        finally { foreach (var handle in exits) handle.Dispose(); }
    }
}
