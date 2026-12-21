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

    public static bool Matches(string? scope, string? stored) => scope is { Length: 64 } && scope == stored;
}
