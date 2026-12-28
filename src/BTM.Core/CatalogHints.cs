namespace BTM.Core;

// A cheap hint is deliberately not a DeskPin, an absence proof or a cache of trust.
public sealed record CatalogHint(string Id, int Named, int Unlisted, int Unresolved)
{
    public bool ActionAuthorized => false;
    public string Describe() => $"预览 · 路径匹配 {Named}，目录内未知 {Unlisted}，同名待核 {Unresolved}";
}

public sealed class CatalogHints
{
    private static readonly StringComparer Eq = StringComparer.OrdinalIgnoreCase;
    private readonly Dictionary<string, string> directories = new(Eq);
    private readonly HashSet<string> files = new(Eq);
    private readonly Dictionary<string, HashSet<string>> names = new(Eq);
    private readonly Dictionary<string, CatalogHint> rows = new();

    public CatalogHints(IEnumerable<OfflineProfile> profiles)
    {
        foreach (var p in profiles)
        {
            rows.Add(p.Id, new(p.Id, 0, 0, 0));
            directories.Add(p.Folder, p.Id);
            foreach (var image in p.Images)
            {
                files.Add(p.Folder + "\\" + image.File);
                string leaf = image.File.Split('\\')[^1];
                if (!names.TryGetValue(leaf, out var set)) names.Add(leaf, set = []);
                set.Add(p.Id);
            }
        }
    }
    public void Add(string? absolutePath, string? leaf)
    {
        if (absolutePath is not { Length: >= 4 } || !char.IsAsciiLetter(absolutePath[0]) || absolutePath[1..3] != ":\\" ||
            absolutePath.Contains('/') || absolutePath[3..].Split('\\').Any(part => part is "." or ".." or ""))
        {
            if (leaf != null && names.TryGetValue(leaf, out var matches))
                foreach (var id in matches) rows[id] = rows[id] with { Unresolved = rows[id].Unresolved + 1 };
            return;
        }
        var relative = absolutePath[3..];
        for (int pos = relative.IndexOf('\\'); pos >= 0; pos = relative.IndexOf('\\', pos + 1))
        {
            if (!directories.TryGetValue(relative[..pos], out var id)) continue;
            var row = rows[id];
            rows[id] = files.Contains(relative) ? row with { Named = row.Named + 1 } : row with { Unlisted = row.Unlisted + 1 };
            return;
        }
    }
    public CatalogHint this[string id] => rows[id];
}
