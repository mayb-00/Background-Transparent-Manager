using System.Diagnostics;
using System.Runtime.Versioning;
using BTM.Core;

namespace BTM.App;

[SupportedOSPlatform("windows")]
internal static class PlayerAudio
{
    private const string Unknown = "无法核实本地播放器的音频会话，保留实例。";
    private static int running;

    internal static async Task<string> Inspect(OfflineProfile profile)
    {
        if (profile.Id is not ("iqiyi" or "qqlive") || Interlocked.Exchange(ref running, 1) != 0) return Unknown;
        try
        {
            return await Task.Run(() =>
            {
                try { return Read(profile); }
                catch (Exception e) when (e is not OutOfMemoryException) { return Unknown; }
                finally { Volatile.Write(ref running, 0); }
            }).WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException) { return Unknown; }
    }

    private static string Read(OfflineProfile profile)
    {
        var path = LifeObservers.Read([profile])[profile.Id];
        if (path == null) return Unknown;
        var candidates = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path));
        try
        {
            if (candidates.Length is not 1) return Unknown;
            var p = candidates[0];
            var started = p.StartTime;
            using var self = Process.GetCurrentProcess();
            bool Matches() => !p.HasExited && p.SessionId == self.SessionId && CatalogRuntime.SameOwner(p) &&
                StringComparer.OrdinalIgnoreCase.Equals(path, CatalogRuntime.Image(p));
            if (!Matches()) return Unknown;
            var fact = AudioActivity.Probe([p.Id]);
            using var now = Process.GetProcessById(p.Id);
            if (started != now.StartTime || !Matches()) return Unknown;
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
