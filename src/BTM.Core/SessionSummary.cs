using System.Globalization;

namespace BTM.Core;

// Display only. Do not expose lines, exceptions, paths or identifiers to the dashboard.
// A confirmation is deliberately not a completion receipt.
public enum SessionResult
{
    Incomplete, Verified, Remaining, Excluded, Kept, AutoKept, Unconfirmed,
    Interrupted, Conflict, TimedOut, Stopped, Reopened, Paused
}

public enum RememberedLaunch { NoneRecorded, Ordinary, Preserved }

public sealed record SessionSummary(DateTimeOffset Started, DateTimeOffset Last, SessionResult Result,
    int Rounds, bool Resumed, int? Cleaned = null, int? Remaining = null)
{
    public RememberedLaunch Preference { get; private init; }
    public int CloseRequests { get; private init; }
    public int ForceRequests { get; private init; }
    public bool Declared { get; private init; }
    public bool Suspended { get; private init; }
    public string? Origin { get; private init; }
    public int? Subset { get; private init; }
    public Departure? Evidence { get; private init; }

    public static SessionSummary? Parse(string text, string appId)
    {
        if (!LaunchRequest.IsAppId(appId) || text.Length is 0 or > 131072) return null;
        using var reader = new StringReader(text);
        if (!Read(reader.ReadLine(), out var start, out var request) ||
            request is not ("session-request" or "session-request after-verified-cleanup") ||
            !Read(reader.ReadLine(), out var last, out var marker) || marker != "session-app " + appId || last < start)
            return null;
        int rounds = 0, close = 0, force = 0;
        bool preserved = false, declared = false, suspended = false;
        string? origin = null;
        Departure? evidence = null;
        int? subset = null;
        var preference = RememberedLaunch.NoneRecorded;
        bool resumed = false, invalid = false, started = false, paired = false, confirmed = false, conflict = false;
        int? cleaned = null, remaining = null;
        var state = SessionResult.Incomplete;
        while (reader.ReadLine() is { } line)
        {
            if (!Read(line, out var time, out var step) || time < last) { invalid = true; break; }
            last = time;
            if (step.StartsWith("session-app ", StringComparison.Ordinal) || step.StartsWith("session-request", StringComparison.Ordinal)) return null;
            if (state is SessionResult.Verified or SessionResult.Remaining) { invalid = true; continue; }
            if (step.StartsWith("launch-origin ", StringComparison.Ordinal))
            {
                invalid |= rounds != 0 || origin != null;
                origin = step switch { "launch-origin desktop" => "个人桌面", "launch-origin start" => "开始菜单",
                    "launch-origin taskbar" => "任务栏链接", "launch-origin link" => "其他快捷方式", _ => "未确定" };
                continue;
            }
            if (step is "exit-reason Abnormal" or "exit-reason Unknown" or "stop-evidence update" or "stop-evidence active-again")
            {
                invalid |= !paired || evidence != null;
                evidence = step switch { "exit-reason Abnormal" => Departure.Abnormal, "stop-evidence update" => Departure.Updating,
                    "stop-evidence active-again" => Departure.Restart, _ => Departure.Unknown };
                continue;
            }
            if (step == "exit-declared one-shot") { invalid |= !paired || declared || confirmed || rounds != 1; declared = true; continue; }
            if (Count(step, "exit-subset count=", out int count))
            {
                invalid |= !confirmed || subset != null || count is < 1 or > 8;
                subset = count;
                continue;
            }
            if (Count(step, "preserved-start excluded=", out int kept))
            {
                invalid |= rounds != 0 || preserved || kept is < 1 or > 8 || preference != RememberedLaunch.NoneRecorded;
                preserved = true;
                continue;
            }
            if (step.StartsWith("launch-preference ", StringComparison.Ordinal))
            {
                invalid |= rounds != 0 || preference != RememberedLaunch.NoneRecorded || request != "session-request" ||
                    step != (preserved ? "launch-preference preserved" : "launch-preference ordinary");
                preference = preserved ? RememberedLaunch.Preserved : RememberedLaunch.Ordinary;
                continue;
            }
            if (step.StartsWith("round-start ", StringComparison.Ordinal))
            {
                if (step != FormattableString.Invariant($"round-start {++rounds}") || state != SessionResult.Incomplete) invalid = true;
                invalid |= confirmed || conflict;
                started = paired = confirmed = conflict = false;
                continue;
            }
            if (step == "main-start") { invalid |= rounds == 0 || started; started = true; continue; }
            if (step.StartsWith("exit main=", StringComparison.Ordinal))
            {
                var pair = step.Split(' ');
                invalid |= !started || paired || pair.Length != 4 || !Number(pair[1], "main=") ||
                    !Number(pair[2], "tray=") || !Number(pair[3], "deltaMs=");
                paired = true;
                continue;
            }
            if (step == "exit-confirmed") { invalid |= !paired || confirmed; confirmed = true; continue; }
            if (step is "exit-prompt inventory-veto" or "cleanup-stopped-reopen") { conflict = true; continue; }
            if (step == "pause-source suspend") { suspended = true; continue; }
            if (step == "lock-resume continued") { resumed = true; continue; }
            if (step.StartsWith("observation-stop-request ", StringComparison.Ordinal))
            {
                if (state == SessionResult.TimedOut) continue;
                state = step is "observation-stop-request tray-menu" or "observation-stop-request main-window"
                    ? SessionResult.Stopped : SessionResult.Interrupted;
                cleaned = remaining = null;
                continue;
            }
            if (state != SessionResult.Incomplete) { invalid = true; continue; }
            if (step is "residual widget close-requested" or "residual helper close-requested" or
                "residual widget forced" or "residual helper forced")
            {
                invalid |= !confirmed || conflict;
                if (step.EndsWith(" forced", StringComparison.Ordinal)) force++; else close++;
                invalid |= force > 8 || close > 8;
                continue;
            }
            if (confirmed && step is "exit-preference keep" or "exit-feedback keep" or "exit-unconfirmed") invalid = true;
            if (step.StartsWith("verified ", StringComparison.Ordinal))
            {
                var parts = step.Split(' ');
                if (!paired || conflict || evidence != null || parts.Length != 3 || !Count(parts[1], "cleaned=", out var c) ||
                    !Count(parts[2], "remaining=", out var r) || c < force || (c > 0 && !confirmed)) { invalid = true; continue; }
                cleaned = c;
                remaining = r;
                state = r == 0 ? SessionResult.Verified : SessionResult.Remaining;
            }
            else if (Count(step, "exit-prompt remaining=", out var left) && left > 0 && paired && !confirmed)
            {
                remaining = left;
                state = SessionResult.Remaining;
            }
            else if (Count(step, "preserved-only remaining=", out var excluded) && excluded > 0 && paired && !confirmed)
            {
                remaining = excluded;
                state = SessionResult.Excluded;
            }
            else state = step switch
            {
                "exit-preference keep" when paired => SessionResult.AutoKept,
                "exit-feedback keep" when paired => SessionResult.Kept,
                "exit-unconfirmed" when paired => SessionResult.Unconfirmed,
                "lock-resume timeout" or "lock-resume query-timeout" => SessionResult.TimedOut,
                "cleanup-stopped-managed-reopen" or "continuous-reopen cancelled" => SessionResult.Reopened,
                "exit-timeout" => SessionResult.Paused,
                _ when step.StartsWith("paused ", StringComparison.Ordinal) => SessionResult.Paused,
                _ => SessionResult.Incomplete
            };
        }
        if (invalid || !text.EndsWith('\n')) return new(start, last, SessionResult.Incomplete, rounds, resumed);
        return new(start, last, conflict ? SessionResult.Conflict : state, rounds, resumed, cleaned, remaining)
        { Preference = preference, CloseRequests = close, ForceRequests = force, Declared = declared, Suspended = suspended, Evidence = evidence, Origin = origin, Subset = subset };
    }

    private static bool Read(string? line, out DateTimeOffset time, out string step)
    {
        time = default;
        step = "";
        if (line == null || line.IndexOf(' ') is not 33 || line.Length < 35) return false;
        step = line[34..];
        return DateTimeOffset.TryParseExact(line[..33], "o", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }

    private static bool Number(string part, string prefix) => part.StartsWith(prefix, StringComparison.Ordinal) &&
        long.TryParse(part.AsSpan(prefix.Length), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);

    private static bool Count(string part, string prefix, out int value)
    {
        value = 0;
        return part.StartsWith(prefix, StringComparison.Ordinal) && part.Length - prefix.Length is > 0 and <= 5 &&
            int.TryParse(part.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
