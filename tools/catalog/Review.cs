using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BTM.Core;

// Reviewed input, not a signature or an authority. Run on a trusted, isolated checkout.
internal sealed record Evidence(string Report, string Digest);
internal sealed record Entry(string Id, string Version, string Digest, string[] FieldRoutes, Evidence[] Evidence);
internal sealed record Register(int Schema, Entry[] Entries);
internal sealed record Result(string Id, string[] DeclaredFieldRoutes, int Pages, int Checks, bool MenuConfigured);

internal sealed class Review
{
    internal string Stage = "register";
    internal int Index;
    internal List<Result> Results { get; } = [];
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static void Require(bool ok)
    {
        if (!ok) throw new InvalidDataException();
    }
    private static string Regular(string path, bool directory = false)
    {
        var flags = File.GetAttributes(path);
        Require(!flags.HasFlag(FileAttributes.ReparsePoint) && flags.HasFlag(FileAttributes.Directory) == directory);
        return path;
    }
    private static byte[] Read(string path, int limit = 1048576)
    {
        using var stream = File.OpenRead(Regular(path));
        Require(stream.Length is > 0 && stream.Length <= limit);
        byte[] data = new byte[stream.Length];
        stream.ReadExactly(data);
        Require(stream.ReadByte() == -1);
        return data;
    }
    private static string Digest(byte[] bytes)
    {
        string text = Utf8.GetString(bytes).Replace("\r\n", "\n");
        Require(!string.IsNullOrWhiteSpace(text));
        return Convert.ToHexString(SHA256.HashData(Utf8.GetBytes(text)));
    }
    private static int CheckMap(byte[] data, OfflineProfile p)
    {
        using var doc = JsonDocument.Parse(data, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 24 });
        var map = doc.RootElement;
        var scope = map.GetProperty("scope");
        Require(map.GetProperty("schema").GetString() == "btm-ui-map-1" &&
            map.GetProperty("authority").GetString() == "observation-only" &&
            scope.GetProperty("version").GetString() == p.EvidenceVersion &&
            scope.GetProperty("product").GetString() == p.Name &&
            scope.GetProperty("publisher").GetString() == p.Images[0].Signer &&
            map.GetProperty("observations").GetProperty("reviewedFileVersion").GetString() == p.ReviewedVersion);
        var pages = map.GetProperty("pages");
        var reached = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        queue.Enqueue(map.GetProperty("entry").GetString()!);
        while (queue.TryDequeue(out var name))
        {
            Require(!string.IsNullOrWhiteSpace(name));
            if (!reached.Add(name)) continue;
            var page = pages.GetProperty(name);
            Require(!string.IsNullOrWhiteSpace(page.GetProperty("recognize").GetString()));
            foreach (var route in page.GetProperty("routes").EnumerateObject())
            {
                var step = route.Value;
                Require(!string.IsNullOrWhiteSpace(route.Name) && !string.IsNullOrWhiteSpace(step.GetProperty("locator").GetString()) &&
                    step.GetProperty("evidence").GetString() is "observed" or "revisited" or "roundtrip" &&
                    step.GetProperty("kind").GetString() is "open" or "hover" or "inspect" or "native-close" or "native-exit" or
                        "context-menu" or "confirm" or "reversible-choice");
                queue.Enqueue(step.GetProperty("expect").GetString()!);
            }
        }
        Require(reached.Count == pages.EnumerateObject().Count());
        if (p.ClosePreference is { Page.Length: > 0 } pref) Require(reached.Contains(pref.Page));
        return reached.Count;
    }
    internal byte[] Check(string root)
    {
        root = Path.GetFullPath(root);
        for (var dir = new DirectoryInfo(root); dir != null; dir = dir.Parent) Regular(dir.FullName, true);
        string studies = Regular(Path.Combine(root, "processes"), true);
        string profiles = Regular(Path.Combine(studies, "profiles"), true);
        string maps = Regular(Path.Combine(root, "ui-maps"), true);
        var register = JsonSerializer.Deserialize<Register>(Read(Path.Combine(studies, "review.json")), new JsonSerializerOptions
        {
            AllowDuplicateProperties = false, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 8
        })!;
        var entries = register.Entries;
        Require(register.Schema is 1 or 2 or 3 && entries.Length is > 0 and <= 64 && entries.All(e => e != null) &&
            entries.DistinctBy(e => e.Id).Count() == entries.Length);
        Stage = "inventory";
        var files = Directory.GetFiles(profiles).Where(path => Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal).ToArray();
        Require(files.Length == entries.Length);
        var cards = new List<OfflineProfile>();
        var usedMaps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in files)
        {
            Index++;
            Stage = "profile";
            var raw = Read(path, 262144);
            var prefix = register.Schema switch
            {
                1 => "{\"Schema\":1,\"Profiles\":["u8,
                2 => "{\"Schema\":2,\"Profiles\":["u8,
                _ => "{\"Schema\":3,\"Profiles\":["u8
            };
            var p = OfflineCatalog.Decode([.. prefix, .. raw, .. "]}"u8]).Profiles.Single();
            Require(Path.GetFileName(path) == p.Id + ".json" && p.Current);
            Require((register.Schema >= 2) == (p.TaskChecks != null));
            var entry = entries.Single(e => e.Id == p.Id);
            Require(entry.Version == p.Version && entry.Digest == Digest(raw));
            Stage = "reports";
            Require(Digest(Read(Path.Combine(studies, p.Id + ".md"))) == p.StudyDigest);
            Require(entry.Evidence.Length is > 0 and <= 16 && entry.Evidence.All(e => e != null) &&
                entry.Evidence.DistinctBy(e => e.Report).Count() == entry.Evidence.Length);
            foreach (var evidence in entry.Evidence)
            {
                Require(Regex.IsMatch(evidence.Report, @"\A[a-z][a-z0-9-]{0,63}\z") && evidence.Report != p.Id);
                Require(Digest(Read(Path.Combine(studies, evidence.Report + ".md"))) == evidence.Digest);
            }
            Stage = "map";
            var map = Path.Combine(maps, p.Id + ".json");
            var other = Path.Combine(maps, p.Id + "-ui-map.json");
            Require(File.Exists(map) != File.Exists(other));
            string selected = File.Exists(map) ? map : other;
            Require(usedMaps.Add(selected));
            var bytes = Read(selected);
            Require(Digest(bytes) == p.MapDigest);
            int pages = CheckMap(bytes, p);
            Stage = "replay";
            Results.Add(new(p.Id, entry.FieldRoutes, pages, Replay.Run(p, entry.FieldRoutes), p.MenuExit.Length != 0));
            cards.Add(p);
        }
        Stage = "catalog";
        var data = JsonSerializer.SerializeToUtf8Bytes(new OfflineCatalog(register.Schema, [.. cards]));
        OfflineCatalog.Decode(data);
        return data;
    }
}
