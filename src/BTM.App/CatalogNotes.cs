using BTM.Core;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BTM.App;

// Optional build-time editorial notes. No data from this type enters an action or a policy.
internal static class CatalogNotes
{
    private sealed record Hint(string Route, string Label, string Source);
    private sealed record Note(string Binding, string Source, string Finding, string Limit, Hint[]? Hints = null);

    private static bool ValidHints(Hint[]? hints) => hints == null ||
        (hints.Length is > 0 and <= 16 && hints.All(h => h != null && Line(h.Route) && Line(h.Label) &&
        h.Source is "layout" or "observed") && hints.DistinctBy(h => (h.Route, h.Label)).Count() == hints.Length);

    private static bool Line(string value) => value is { Length: > 0 and <= 100 } &&
        !string.IsNullOrWhiteSpace(value) && !value.Any(c => char.IsControl(c) ||
            char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Format or
                System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator);

    private static Note? Find(OfflineProfile profile)
    {
        try
        {
            using var stream = typeof(CatalogNotes).Assembly.GetManifestResourceStream("BTM.Behavior.notes");
            if (stream == null || stream.Length > 65536 || !profile.Current) return null;
            var notes = JsonSerializer.Deserialize<Note[]>(stream, new JsonSerializerOptions
            {
                RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false
            });
            if (notes is not { Length: > 0 and <= 64 } || notes.Any(n => n == null ||
                n.Binding is not { Length: 64 } || !n.Binding.All(char.IsAsciiHexDigitUpper) ||
                n.Source is not ("resource" or "observation") || !Line(n.Finding) || !Line(n.Limit) || !ValidHints(n.Hints)) ||
                notes.DistinctBy(n => n.Binding).Count() != notes.Length) return null;
            var binding = CatalogKeep.Binding(profile);
            return notes.SingleOrDefault(n => n.Binding == binding);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    // Binding is checked against embedded metadata only; installation checks are opt-in.
    internal static bool HasRecord(OfflineProfile profile) => Find(profile) != null;

    internal static bool HasHints(OfflineProfile profile) => Find(profile)?.Hints != null;

    internal static string Settings(OfflineProfile profile)
    {
        var hints = Find(profile)?.Hints;
        if (hints == null || CatalogDrift.Inspect(profile, out _).State != "files-match")
            return "未能核对当前安装与档案，暂不显示设置位置。";
        return "在原应用的设置里查找 · 仅指路\n未读取开关，也不会代为更改。\n\n" +
            string.Join("\n\n", hints.Select(h => $"{h.Label}\n{h.Route} · " +
                (h.Source == "layout" ? "来自安装资源，界面可能不同" : "曾在界面看到，不代表当前状态"))) +
            "\n\n只调整与你的需求对应的选项。先记下原值，需要恢复时选回原值，保存并重开设置核对。";
    }

    internal static string Describe(OfflineProfile profile)
    {
        try
        {
            var note = Find(profile);
            if (note == null || CatalogDrift.Inspect(profile, out _).State != "files-match") return "";
            var source = note.Source == "resource" ? "安装资源线索 · 未核实当前界面" : "历史实测 · 不是当前状态";
            return $"\n\n{source}\n{note.Finding}\n尚未确认：{note.Limit}";
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return ""; }
    }
}
