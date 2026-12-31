using System.Diagnostics;
using System.Runtime.Versioning;
using BTM.Core;

namespace BTM.App;

[SupportedOSPlatform("windows")]
internal static class PlayerAudio
{
    private const string Unknown = "无法核实本地播放器的音频会话，保留实例。";
    internal static string Inspect(OfflineProfile profile)
    {
        if (profile.Id is not ("iqiyi" or "qqlive")) return Unknown;
        try { return Read(profile); }
        catch (Exception e) when (e is not OutOfMemoryException) { return Unknown; }
    }

    private static string Read(OfflineProfile profile)
    {
        var path = LifeObservers.Read([profile])[profile.Id];
        if (path == null) return Unknown;
        var candidates = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path));
        try
        {
            // A stale, inaccessible namesake may still be enumerated. Only check
            // the one instance with a visible window; do not clear the group.
            var ids = candidates.Select(c => c.Id).ToHashSet();
            var owners = LifePulse.VisiblePlayerOwners(profile.Id, ids);
            if (owners.Count == 0 && candidates.Length == 1)
            {
                var only = candidates[0];
                using var current = Process.GetCurrentProcess();
                if (only.SessionId == current.SessionId && CatalogRuntime.SameOwner(only) &&
                    StringComparer.OrdinalIgnoreCase.Equals(path, CatalogRuntime.Image(only)) &&
                    LifePulse.VisiblePlayerOwners(profile.Id, ids).Count == 0 && !only.HasExited)
                    return "播放器进程仍在，未见匹配的播放窗口。可能已收进托盘或使用小窗，未核实音频，请保留实例。";
            }
            var p = candidates.Single(candidate => owners.Contains(candidate.Id));
            var started = p.StartTime;
            using var self = Process.GetCurrentProcess();
            bool Matches() => !p.HasExited && p.SessionId == self.SessionId && CatalogRuntime.SameOwner(p) &&
                StringComparer.OrdinalIgnoreCase.Equals(path, CatalogRuntime.Image(p));
            if (!Matches()) return Unknown;
            var fact = AudioActivity.Probe([p.Id]);
            using var now = Process.GetProcessById(p.Id);
            if (started != now.StartTime || !LifePulse.VisiblePlayerOwners(profile.Id, ids).SetEquals([p.Id]) || !Matches()) return Unknown;
            return fact.Audio switch
            {
                AudioFact.Render or AudioFact.Both => "本地播放器有活动的音频输出会话，保留实例。这不能证明画面在播放。",
                AudioFact.Capture => "本地播放器有活动的音频输入会话，保留实例。",
                AudioFact.NoActiveSessionSeen => "本次未见活动音频会话。静音、暂停或没有声音都不代表任务结束，保留实例。",
                _ => Unknown
            };
        }
        finally { foreach (var p in candidates) p.Dispose(); }
    }
}
