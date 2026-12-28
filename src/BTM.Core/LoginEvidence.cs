namespace BTM.Core;

// Evidence of a current-user Run registration, never authority to edit its command.
public enum LoginSignal { Unknown, NotMatched, Direct, WithArguments, PreferenceOverlay, Multiple }
public sealed record LoginEvidence(LoginSignal Signal, int Matches)
{
    public bool ActionAuthorized => false;
    public string Summary => Signal switch
    {
        LoginSignal.Direct => "发现登录登记，优先查应用设置",
        LoginSignal.WithArguments => "带参数登录登记，仅建议从应用内设置调整",
        LoginSignal.PreferenceOverlay => "登录登记另有系统偏好，请核对",
        LoginSignal.Multiple => "多条登录登记，需分别核对",
        LoginSignal.NotMatched => "未匹配直接登录项，其他来源未排除",
        _ => "登录登记待核"
    };

    public static LoginEvidence Inspect(IEnumerable<string> reviewedFiles, IEnumerable<(string Line, bool Overlay)> values)
    {
        var files = reviewedFiles.ToHashSet(StringComparer.OrdinalIgnoreCase);
        int count = 0;
        var signal = LoginSignal.NotMatched;
        foreach (var (line, overlay) in values)
        {
            if (string.IsNullOrEmpty(line) || line.Any(char.IsControl) || line.Contains('%')) continue;
            bool quoted = line[0] == '"';
            int end = quoted ? line.IndexOf('"', 1) : line.IndexOf(' ');
            if (end < 0 && quoted) continue;
            if (end < 0) end = line.Length;
            string path = line[(quoted ? 1 : 0)..end];
            if (!files.Contains(path)) continue;
            string tail = line[(quoted ? end + 1 : end)..];
            if (tail.Length > 0 && !tail.StartsWith(' ')) continue;
            count++;
            signal = overlay ? LoginSignal.PreferenceOverlay : tail.Length > 0 ? LoginSignal.WithArguments : LoginSignal.Direct;
        }
        return new(count > 1 ? LoginSignal.Multiple : signal, count);
    }
}

// Validate a guided native setting round trip, not a command replay or a Run writer.
public sealed record PreferenceSample(string Identity, string? Registration, bool? Enabled, bool? Overlay, long Ms, bool Complete);
public enum PreferenceResult { Unconfirmed, Restricted, Restored, Conflict }
public static class PreferenceTrial
{
    public static PreferenceResult Review(PreferenceSample before, PreferenceSample changed, PreferenceSample confirmed,
        PreferenceSample? restored = null, PreferenceSample? verified = null)
    {
        static bool Digest(string? s) => s is { Length: 64 } && s.All(Uri.IsHexDigit);
        if (!before.Complete || !Digest(before.Identity) || !Digest(before.Registration) || before.Enabled != true || before.Overlay != false || before.Ms < 0)
            return PreferenceResult.Unconfirmed;
        if (restored == null && verified != null) return PreferenceResult.Unconfirmed;
        long previous = before.Ms;
        foreach (var point in new[] { changed, confirmed, restored, verified })
        {
            if (point == null) break;
            if (point.Identity != before.Identity || point.Overlay == true) return PreferenceResult.Conflict;
            if (!point.Complete || point.Ms <= previous || point.Enabled == null || point.Overlay == null) return PreferenceResult.Unconfirmed;
            previous = point.Ms;
        }
        if (changed.Enabled != false || changed.Registration != null || confirmed.Enabled != false || confirmed.Registration != null)
            return PreferenceResult.Conflict;
        if (confirmed.Ms - changed.Ms < 5000) return PreferenceResult.Unconfirmed;
        if (restored == null) return PreferenceResult.Restricted;
        if (verified == null || verified.Ms - restored.Ms < 5000) return PreferenceResult.Unconfirmed;
        return restored.Enabled == true && verified.Enabled == true && restored.Registration == before.Registration &&
            verified.Registration == before.Registration ? PreferenceResult.Restored : PreferenceResult.Conflict;
    }
}
