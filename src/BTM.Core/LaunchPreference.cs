using System.Security.Cryptography;
using System.Text.Json;

namespace BTM.Core;

// A UI preference, not authority to launch a different target or to close any process.
// The caller must still perform the ordinary live preflight before AND after the decision.
public static class LaunchPreference
{
    public static string? Scope(string? appId, string installation, string version, Guid build,
        DateTimeOffset? managedSince, bool authorizedHost, bool queued, bool reopening, int release, int keep)
    {
        if (!authorizedHost || !LaunchRequest.IsAppId(appId) || string.IsNullOrWhiteSpace(installation) ||
            !Version.TryParse(version, out _) || build == Guid.Empty || managedSince is null || managedSince.Value == default ||
            queued || reopening || release != 0 || keep != 0) return null;
        var core = typeof(LaunchPreference).Module.ModuleVersionId;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { policy = 1, appId, installation, version, build, core, since = managedSince.Value.UtcTicks });
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    // A separate opt-in for the exact still-running set, never just a file name or
    // PID. Only a one-way digest is stored. It cannot reconstruct an exclusion list.
    public static string? PreservedScope(string? appId, string installation, string version, Guid build,
        DateTimeOffset? managedSince, bool authorizedHost, bool queued, bool reopening, int release,
        SessionRule rules, PreservedInstance[] kept)
    {
        if (!rules.AllowPreservedStart || rules.ObserveLockPair || rules.ExtendedLockWait ||
            kept.Length != rules.Residuals.Length || !PreservedStart.MatchesPreview(kept, kept)) return null;
        var scope = Scope(appId, installation, version, build, managedSince, authorizedHost, queued, reopening, release, 0);
        if (scope == null || managedSince == null || kept.Any(p => p.CreatedUtcTicks <= managedSince.Value.UtcTicks ||
            string.IsNullOrWhiteSpace(p.Instance.Path))) return null;
        var instances = kept.OrderBy(p => p.Instance.Pid).Select(p => new { p.Instance.Path, p.Instance.Pid, p.CreatedUtcTicks });
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { purpose = "preserved-launch-v1", scope, instances })));
    }

    // Called only after the normal exit review and live identity checks. Never grants consent.
    public static bool MayRememberKeep(int cycle, int mainCode, int trayCode, int preserved,
        Instance[] pending, Instance[] pinned) => cycle == 1 && mainCode == 0 && trayCode == 0 && preserved == 0 &&
        pending.Length > 0 && pending.Length == pinned.Length && pending.All(p => p.Role == Role.Background) &&
        pending.Select(p => p.Pid).Distinct().Count() == pending.Length && pending.ToHashSet().SetEquals(pinned);

    // A separate domain: a keep digest cannot be replayed as a launch preference.
    public static string? KeepScope(string? ordinary, int ticket, IEnumerable<string> paths)
    {
        if (ticket != 1 || ordinary is not { Length: 64 } || !ordinary.All(Uri.IsHexDigit)) return null;
        var files = paths.Order(StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length == 0 || files.Any(string.IsNullOrWhiteSpace) ||
            files.Distinct(StringComparer.OrdinalIgnoreCase).Count() != files.Length) return null;
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { purpose = "keep-only-v1", ordinary, files })));
    }

    public static string? QuietScope(string? launchScope) => launchScope is { Length: 64 } && launchScope.All(Uri.IsHexDigit)
        ? Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { purpose = "launch-and-leave-v1", launchScope }))) : null;

    // A preselection can only narrow the default checkboxes. Never skip confirmation.
    public static string? Selection(string? scope, string[] paths, int mask)
    {
        if (scope is not { Length: 64 } || !scope.All(Uri.IsHexDigit) || paths.Length is < 2 or > 8 ||
            paths.Any(string.IsNullOrWhiteSpace) || paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Length ||
            mask <= 0 || mask >= 1 << paths.Length) return null;
        var files = paths.Where((_, i) => (mask & (1 << i)) != 0).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { purpose = "exit-checkboxes-v1", scope, files })));
    }

    public static bool Matches(string? scope, string? stored) => scope is { Length: 64 } && scope == stored;
}
