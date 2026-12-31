using System.Text.Json;
using BTM.Core;

namespace BTM.App;

internal static class CatalogDrift
{
    private static (string Scope, string? Candidate) FindRoot(OfflineProfile profile)
    {
        try
        {
            var parts = profile.Folder.Split('\\');
            var roots = new List<string>();
            int unresolved = 0;
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
            {
                var path = drive.Name;
                try
                {
                    if (!drive.IsReady) { unresolved++; continue; }
                    foreach (var part in parts)
                    {
                        path = Path.Combine(path, part);
                        var attributes = File.GetAttributes(path);
                        if (attributes.HasFlag(FileAttributes.ReparsePoint) || !attributes.HasFlag(FileAttributes.Directory))
                            throw new InvalidDataException();
                    }
                    roots.Add(path);
                }
                catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
                catch (Exception e) when (e is not OutOfMemoryException) { unresolved++; }
            }
            return (ImageReview.Scope(roots.Count, unresolved), roots.Count == 1 ? roots[0] : null);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return ("unavailable", null); }
    }

    // Path matching only; this is not a verified installation.
    internal static string? ObservationRoot(OfflineProfile profile)
    {
        var (scope, root) = FindRoot(profile);
        return scope == "unique" ? root : null;
    }

    internal static (string State, ImageReview[] Images) Inspect(OfflineProfile profile, out string? verifiedRoot)
    {
        verifiedRoot = null;
        try
        {
            var (scope, root) = FindRoot(profile);
            if (root == null) return (scope, []);
            var images = Enumerable.Range(0, profile.Images.Length)
                .Select(i => ImageReview.Inspect(root, profile, i, WindowsApi.SignedBy)).ToArray();
            string state = scope != "unique" ? scope : images.Any(r => r.State != "matched") ? "review-images" :
                profile.Current ? "files-match" : "review-behavior";
            if (state == "files-match") verifiedRoot = root;
            return (state, images);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return ("unavailable", []); }
    }

    internal static int Report(string[] ids)
    {
        using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        try
        {
            var book = CatalogRuntime.Load();
            if (ids.Length > 64 || ids.Distinct().Count() != ids.Length || ids.Any(id => !book.Profiles.Any(p => p.Id == id))) return 2;
            bool complete = true;
            foreach (var profile in book.Profiles.Where(p => ids.Length == 0 || ids.Contains(p.Id)))
            {
                var (state, images) = Inspect(profile, out _);
                output.WriteLine(JsonSerializer.Serialize(new { profile.Id, State = state, Expected = profile.Images.Length,
                    Images = images, BehaviorVerified = false, ActionAuthorized = false }));
                complete &= state == "files-match";
            }
            return complete ? 0 : 1;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return 2; }
    }
}
