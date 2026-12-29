using BTM.Core;
using System.Diagnostics;
using System.Text.Json;

namespace BTM.App;

internal static class CatalogPolicy
{
    internal sealed record Update(string State, string Reason, int Completed, long Ms, int? Count)
    {
        public bool ActionAuthorized => false;
        internal string FinalSummary() => State == "cancelled"
            ? $"已撤销连续复查。已复核 {Completed} 轮。"
            : Describe();
        internal string Describe() => $"已复核 {Completed} 轮 · " + (State switch
        {
            "waiting" => "等待应用出现，不启动应用。",
            "stabilizing" => "正在核对稳定实例。",
            "observing" => $"只读静候原组 {Count} 项，不结束进程。",
            "background" => $"原主窗已隐藏，原组 {Count} 项仍在。任务未知，继续只读观察。",
            "cancelled" => "已撤销本次观察。",
            "expired" => "本次观察已到期。",
            "retained" when Reason is "remaining" or "reappeared" => ObservationHistory.Result(Reason, Count),
            _ => "身份、实例或采样不确定，已停止并保留。"
        });
    }

    internal static Update Run(DeskRow initial, int seconds, CancellationToken token, Action<Update> report)
    {
        if (seconds is < 5 or > 1800 || !initial.Current || initial.Root == null || initial.Pins.Length != 0)
            throw new InvalidDataException();
        var policy = new ObservationPolicy();
        var clock = Stopwatch.StartNew();
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, budget.Token);
        var stop = linked.Token;
        Update Snapshot(string state, string reason, int? count = null) => new(state, reason, policy.Completed, clock.ElapsedMilliseconds, count);
        void Delay(int ms) { if (stop.WaitHandle.WaitOne(ms)) stop.ThrowIfCancellationRequested(); }
        try
        {
            var profile = initial.Profile;
            stop.ThrowIfCancellationRequested();
            var intake = IntakeReview.Inspect(initial.Pins, CatalogRuntime.Refresh(initial).Pins, false, new(AudioFact.Unknown));
            if (!intake.CanStartPolicy) return Snapshot("retained", "baseline-changed");
            var names = profile.Images.Select(i => Path.GetFileName(i.File)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            report(Snapshot("waiting", "baseline", 0));
            while (true)
            {
                stop.ThrowIfCancellationRequested();
                if (!StudyDiscovery.WakeHint(names, stop)) { Delay(5000); continue; }
                DeskRow row;
                do
                {
                    row = CatalogRuntime.Refresh(initial);
                    stop.ThrowIfCancellationRequested();
                    var stage = policy.Consider(clock.ElapsedMilliseconds, row.Pins);
                    if (stage == "observing") break;
                    if (stage != "stabilizing") return Snapshot(stage, "unstable");
                    report(Snapshot(stage, "hint", row.Pins.Length));
                    Delay(2200);
                } while (true);
                DeskPin? hidden = null;
                string? login = null;
                while (true)
                {
                    var result = QuietObservation.Wait(profile, 300, stop, row,
                        (count, _) => report(Snapshot(hidden == null ? "observing" : "background", "pinned", count)),
                        follow: true, window: row.Window != null, hidden: hidden, expectedLogin: login);
                    stop.ThrowIfCancellationRequested();
                    if (result is { Wake: "window-change", State: "window-gone-group-present" } && row.Window is { } original)
                    {
                        var nextRow = CatalogRuntime.Refresh(row);
                        if (!WindowDeparture.Matches(row.Pins, nextRow.Pins)) return Snapshot("retained", "gap-changed");
                        hidden = original;
                        login = result.Login;
                        row = nextRow;
                        continue;
                    }
                    var next = policy.Outcome(clock.ElapsedMilliseconds, result.Wake, result.State);
                    if (next == "observing") continue;
                    if (next != "waiting") return Snapshot(next, result.State, result.Count);
                    report(Snapshot(next, result.State, result.Count));
                    Delay(5000);
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            policy.Cancel();
            return Snapshot(token.IsCancellationRequested ? "cancelled" : "expired", "stop");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return Snapshot("retained", "incomplete"); }
    }

    internal static int Report(string id, string duration)
    {
        using var writer = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        void Emit(Update update) => writer.WriteLine(JsonSerializer.Serialize(update));
        if (!int.TryParse(duration, out int seconds) || seconds is < 5 or > 1800) return 2;
        try
        {
            var profile = CatalogRuntime.Load().Profiles.Single(p => p.Id == id);
            var result = Run(CatalogRuntime.Inspect(profile), seconds, CancellationToken.None, Emit);
            Emit(result);
            return result.State == "expired" ? 0 : 1;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Emit(new("retained", "baseline-required", 0, 0, null));
            return 1;
        }
    }
}
