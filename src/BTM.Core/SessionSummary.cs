using System.Globalization;

namespace BTM.Core;

// Display only. Do not expose lines, exceptions, paths or identifiers to the dashboard.
// A confirmation is deliberately not a completion receipt.
public enum SessionResult
{
    Incomplete, Verified, Remaining, Excluded, Kept, AutoKept, Unconfirmed,
    Interrupted, Conflict, TimedOut, Stopped, Reopened, Paused
}

public sealed record SessionSummary(DateTimeOffset Started, DateTimeOffset Last, SessionResult Result,
    int Rounds, bool Resumed, int? Cleaned = null, int? Remaining = null)
{
    public static SessionSummary? Parse(string text, string appId)
    {
        if (!LaunchRequest.IsAppId(appId) || text.Length is 0 or > 131072) return null;
        using var reader = new StringReader(text);
        if (!Read(reader.ReadLine(), out var start, out var request) ||
            request is not ("session-request" or "session-request after-verified-cleanup") ||
            !Read(reader.ReadLine(), out var last, out var marker) || marker != "session-app " + appId || last < start)
            return null;
        int rounds = 0;
        bool resumed = false, invalid = false, started = false, paired = false, confirmed = false, conflict = false;
        int? cleaned = null, remaining = null;
        var state = SessionResult.Incomplete;
        while (reader.ReadLine() is { } line)
        {
            if (!Read(line, out var time, out var step) || time < last) { invalid = true; break; }
            last = time;
            if (step.StartsWith("session-app ", StringComparison.Ordinal) || step.StartsWith("session-request", StringComparison.Ordinal)) return null;
            if (state is SessionResult.Verified or SessionResult.Remaining) { invalid = true; continue; }
            if (step.StartsWith("round-start ", StringComparison.Ordinal))
            {
                if (step != FormattableString.Invariant($"round-start {++rounds}") || state != SessionResult.Incomplete) invalid = true;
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
            if (step.StartsWith("verified ", StringComparison.Ordinal))
            {
                var parts = step.Split(' ');
                if (!paired || conflict || parts.Length != 3 || !Count(parts[1], "cleaned=", out var c) ||
                    !Count(parts[2], "remaining=", out var r) || (c > 0 && !confirmed)) { invalid = true; continue; }
                cleaned = c;
                remaining = r;
                state = r == 0 ? SessionResult.Verified : SessionResult.Remaining;
            }
            else if (Count(step, "preserved-only remaining=", out var excluded) && excluded > 0 && paired)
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
        return new(start, last, conflict ? SessionResult.Conflict : state, rounds, resumed, cleaned, remaining);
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
