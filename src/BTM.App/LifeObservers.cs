using System.Text.Json;
using System.Text.Json.Serialization;
using BTM.Core;

namespace BTM.App;

// These are observation-only vetoes. Never append them to the execution catalog.
internal static class LifeObservers
{
    private sealed record Row(string Id, string Anchor, string File, string Digest);

    internal static Dictionary<string, string?> Read(OfflineProfile[] profiles)
    {
        var result = profiles.Where(p => p.Id is "iqiyi" or "qqlive").ToDictionary(p => p.Id, _ => (string?)null);
        foreach (var p in profiles.Where(p => result.ContainsKey(p.Id)))
        {
            try { result[p.Id] = ReadOne(p); }
            catch (Exception e) when (e is not OutOfMemoryException) { result[p.Id] = null; }
        }
        return result;
    }

    private static string? ReadOne(OfflineProfile p)
    {
        using var stream = typeof(LifeObservers).Assembly.GetManifestResourceStream("BTM.Life.observers");
        if (stream == null) return null;
        if (stream.Length > 8192) throw new InvalidDataException();
        var rows = JsonSerializer.Deserialize<Row[]>(stream, new JsonSerializerOptions
        {
            RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false
        });
        if (rows is not { Length: > 0 and <= 8 }) throw new InvalidDataException();
        var row = rows.Single(x => x.Id == p.Id);
        if (row.Anchor != p.Images[0].Digest) return null;
        {
            if (row.File.Split('\\') is not [var version, var name] || !Version.TryParse(version, out var parsed) ||
                parsed.ToString() != version || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                !name[..^4].All(char.IsAsciiLetterOrDigit) || name.Length <= 4 || row.Digest.Length != 64 ||
                !row.Digest.All(Uri.IsHexDigit) || !p.Images.Any(i => i.File.StartsWith(version + "\\", StringComparison.Ordinal)))
                throw new InvalidDataException();
            var root = CatalogDrift.ObservationRoot(p);
            if (root == null) return null;
            var stamp = new ImageStamp(row.File, p.Images[0].Signer, row.Digest);
            var probe = p with { Images = [p.Images[0], stamp] };
            if (ImageReview.Inspect(root, probe, 1, WindowsApi.SignedBy).State == "matched")
                return Path.Combine(root, row.File);
        }
        return null;
    }
}
