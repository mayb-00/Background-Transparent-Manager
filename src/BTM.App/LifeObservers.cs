using System.Text.Json;
using System.Text.Json.Serialization;
using BTM.Core;

namespace BTM.App;

// These are observation-only vetoes. Never append them to the execution catalog.
internal static class LifeObservers
{
    private sealed record Row(string Id, string Anchor, string File, string Digest);

    internal static Dictionary<string, string> Read(OfflineProfile[] profiles)
    {
        using var stream = typeof(LifeObservers).Assembly.GetManifestResourceStream("BTM.Life.observers");
        if (stream == null) return [];
        if (stream.Length > 8192) throw new InvalidDataException();
        var rows = JsonSerializer.Deserialize<Row[]>(stream, new JsonSerializerOptions
        {
            RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false
        });
        if (rows is not { Length: > 0 and <= 8 }) throw new InvalidDataException();
        var result = new Dictionary<string, string>();
        foreach (var row in rows)
        {
            var p = profiles.Single(x => x.Id == row.Id && x.Images[0].Digest == row.Anchor);
            if (row.File.Split('\\') is not [var version, var name] || !Version.TryParse(version, out var parsed) ||
                parsed.ToString() != version || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                !name[..^4].All(char.IsAsciiLetterOrDigit) || name.Length <= 4 || row.Digest.Length != 64 ||
                !row.Digest.All(Uri.IsHexDigit) || !p.Images.Any(i => i.File.StartsWith(version + "\\", StringComparison.Ordinal)))
                throw new InvalidDataException();
            var root = CatalogDrift.ObservationRoot(p);
            if (root == null) continue;
            var stamp = new ImageStamp(row.File, p.Images[0].Signer, row.Digest);
            var probe = p with { Images = [p.Images[0], stamp] };
            if (ImageReview.Inspect(root, probe, 1, WindowsApi.SignedBy).State == "matched")
                result.Add(row.Id, Path.Combine(root, row.File));
        }
        return result;
    }
}
