using System.Security.Cryptography;
using System.Text.Json;
using BTM.Core;

// Offline build tool. One reviewed edition per build. No stored signing key or runtime signing API.
if (args.Length != 2 || Directory.Exists(args[1])) return 2;
string Read(string file) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(File.ReadAllText(file).Replace("\r\n", "\n"))));
var profiles = new List<OfflineProfile>();
foreach (var path in Directory.GetFiles(Path.Combine(args[0], "processes", "profiles"), "*.json").Order(StringComparer.Ordinal))
{
    byte[] raw = File.ReadAllBytes(path);
    var profile = OfflineCatalog.Decode([.. "{\"Schema\":1,\"Profiles\":["u8, .. raw, .. "]}"u8]).Profiles.Single();
    if (Path.GetFileNameWithoutExtension(path) != profile.Id) return 3;
    var map = Path.Combine(args[0], "ui-maps", profile.Id + ".json");
    if (!File.Exists(map)) map = Path.Combine(args[0], "ui-maps", profile.Id + "-ui-map.json");
    var study = Path.Combine(args[0], "processes", profile.Id + ".md");
    if (Read(map) != profile.MapDigest || Read(study) != profile.StudyDigest) return 4;
    using var doc = JsonDocument.Parse(File.ReadAllBytes(map));
    var scope = doc.RootElement.GetProperty("scope");
    if (doc.RootElement.GetProperty("authority").GetString() != "observation-only" ||
        scope.GetProperty("version").GetString() != profile.EvidenceVersion ||
        scope.GetProperty("product").GetString() != profile.Name ||
        scope.GetProperty("publisher").GetString() != profile.Images[0].Signer) return 5;
    if (doc.RootElement.GetProperty("observations").GetProperty("reviewedFileVersion").GetString() != profile.ReviewedVersion) return 6;
    profiles.Add(profile);
}
var data = JsonSerializer.SerializeToUtf8Bytes(new OfflineCatalog(1, [.. profiles]));
using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
var sig = signer.SignData(data, HashAlgorithmName.SHA256);
byte[] trust = [.. SHA256.HashData(data), .. signer.ExportSubjectPublicKeyInfo()];
Console.WriteLine($"Verified: {OfflineCatalog.Verify(data, sig, trust).Profiles.Length}");
Directory.CreateDirectory(args[1]);
foreach (var (file, bytes) in new[] { ("edition.pin", trust), ("edition.json", data), ("edition.sig", sig) })
{
    using var stream = File.Open(Path.Combine(args[1], file), FileMode.CreateNew, FileAccess.Write, FileShare.None);
    stream.Write(bytes);
}
return 0;
