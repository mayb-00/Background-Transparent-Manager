using System.Text.RegularExpressions;

namespace BTM.Core;

public enum PurposeHint { Update, Diagnostics, Installation, Transfer, Media, Notifications, Rendering }
public static class ComponentContext
{
    // Read only bounded resource strings from a verified executable. Do not use caller-supplied labels.
    public static PurposeHint[] Hints(string? originalName, string? description)
    {
        var hints = new HashSet<PurposeHint>();
        foreach (string? raw in new[] { originalName, description })
        {
            if (raw is not { Length: > 0 and <= 256 }) continue;
            string text = Regex.Replace(raw, "([a-z])([A-Z])", "$1 $2").ToLowerInvariant();
            var words = Regex.Split(text, "[^a-z]+").ToHashSet(StringComparer.Ordinal);
            if (words.Overlaps(["update", "updater", "upgrade", "maintenance"]) || text.Contains("更新")) hints.Add(PurposeHint.Update);
            if (words.Overlaps(["crash", "crashpad", "crashreporter", "diagnostics", "minidump"]) || text.Contains("崩溃")) hints.Add(PurposeHint.Diagnostics);
            if (words.Overlaps(["setup", "installer", "uninstall", "uninstaller"]) || text.Contains("安装") || text.Contains("卸载")) hints.Add(PurposeHint.Installation);
            if (words.Overlaps(["sync", "synchronization", "downloader", "download", "upload"]) || text.Contains("同步") || text.Contains("下载")) hints.Add(PurposeHint.Transfer);
            if (words.Overlaps(["audio", "video", "playback", "media"]) || text.Contains("播放")) hints.Add(PurposeHint.Media);
            if (words.Overlaps(["notification", "notifications", "notifier"]) || text.Contains("通知")) hints.Add(PurposeHint.Notifications);
            if (words.Overlaps(["renderer", "rendering", "gpu"]) || text.Contains("渲染")) hints.Add(PurposeHint.Rendering);
        }
        return [.. hints.Order()];
    }

    // Ordinals in the source card. Shared declarations alone do not prove concurrent use.
    public static int[] CommonInstances(StudyRule card, StudyPoint a, StudyRule other, StudyPoint b)
    {
        if (card.Key == other.Key || !a.Complete || !b.Complete || a.Version != card.Version || b.Version != other.Version ||
            a.Version == "未知" || b.Version == "未知" || Math.Abs((a.At - b.At).TotalSeconds) > 5 ||
            a.Processes.DistinctBy(p => p.Id).Count() != a.Processes.Length || b.Processes.DistinctBy(p => p.Id).Count() != b.Processes.Length) return [];
        var peer = b.Processes.ToDictionary(p => p.Id);
        var result = new HashSet<int>();
        foreach (var p in a.Processes)
        {
            if (p.Id <= 0 || p.Created <= 0 || !peer.TryGetValue(p.Id, out var q) || p.Created != q.Created) continue;
            var left = card.Components.Where(c => c.Role == p.Role && c.Label == p.Label).ToArray();
            var right = other.Components.Where(c => c.Role == q.Role && c.Label == q.Label).ToArray();
            if (left.Length == 1 && right.Length == 1 && string.Equals(card.Folder + "\\" + left[0].File,
                other.Folder + "\\" + right[0].File, StringComparison.OrdinalIgnoreCase))
                result.Add(Array.IndexOf(card.Components, left[0]) + 1);
        }
        return [.. result.Order()];
    }
}

// Non-executable review of version drift. Compare by path, never by array position.
public sealed record CardDelta(bool IdentityChanged, bool VersionChanged, int Added, int Removed, int RoleChanges,
    int Relabeled, int AddedServices, int RemovedServices, bool RestartEvidence)
{
    public static CardDelta Compare(StudyRule before, StudyRule after)
    {
        before.Validate(); after.Validate();
        bool identity = before.Key != after.Key || before.Publisher != after.Publisher;
        var a = before.Components.ToDictionary(c => c.File, StringComparer.OrdinalIgnoreCase);
        var b = after.Components.ToDictionary(c => c.File, StringComparer.OrdinalIgnoreCase);
        var common = identity ? [] : a.Keys.Where(b.ContainsKey).ToArray();
        return new(identity, before.Version != after.Version, b.Count - common.Length, a.Count - common.Length,
            common.Count(k => a[k].Role != b[k].Role), common.Count(k => a[k].Label != b[k].Label),
            after.Services.Except(before.Services, StringComparer.OrdinalIgnoreCase).Count(),
            before.Services.Except(after.Services, StringComparer.OrdinalIgnoreCase).Count(),
            !before.Encode().SequenceEqual(after.Encode()));
    }
}
