using BTM.Core;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BTM.App;

// Optional build-time editorial notes. No data from this type enters an action or a policy.
internal static class CatalogNotes
{
    private sealed record Note(string Binding, string Source, string Finding, string Limit);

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
                n.Source is not ("resource" or "observation") || !Line(n.Finding) || !Line(n.Limit)) ||
                notes.DistinctBy(n => n.Binding).Count() != notes.Length) return null;
            var binding = CatalogKeep.Binding(profile);
            return notes.SingleOrDefault(n => n.Binding == binding);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    // Binding is checked against embedded metadata only; installation checks are opt-in.
    internal static bool HasRecord(OfflineProfile profile) => Find(profile) != null;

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
