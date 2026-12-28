using System.Diagnostics;
using System.Security.Cryptography;

namespace BTM.Core;

// Diagnostic only, on a trusted local installation tree. Do not cache this as execution evidence.
public sealed record ImageReview(int Index, string State)
{
    public bool ActionAuthorized => false;
    public string Next => State switch
    {
        "matched" => "none",
        "missing" => "review-layout",
        "changed" or "version" => "review-version",
        "signer" => "review-publisher",
        _ => "verify-scope"
    };

    public static string Scope(int direct, int unresolved) => (direct, unresolved) switch
    {
        (< 0, _) or (_, < 0) => "unavailable",
        (> 1, _) => "ambiguous",
        (_, > 0) => "scope",
        (0, 0) => "not-found",
        _ => "unique"
    };

    public static ImageReview Inspect(string root, OfflineProfile profile, int index, Func<string, string, bool> verify)
    {
        var stamp = profile.Images[index];
        try
        {
            if (!Path.IsPathFullyQualified(root) || Path.IsPathRooted(stamp.File)) return new(index, "scope");
            var path = Path.GetFullPath(Path.Combine(root, stamp.File));
            if (!path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return new(index, "scope");
            var current = Path.GetPathRoot(path)!;
            foreach (var part in path[current.Length..].Split(Path.DirectorySeparatorChar))
            {
                current = Path.Combine(current, part);
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint)) return new(index, "scope");
            }
            using var file = File.OpenRead(path);
            if (file.Length is <= 0 or > 1073741824) return new(index, "limit");
            if (!Convert.ToHexString(SHA256.HashData(file)).Equals(stamp.Digest, StringComparison.OrdinalIgnoreCase))
                return new(index, "changed");
            if (!verify(path, stamp.Signer)) return new(index, "signer");
            if (index == 0 && FileVersionInfo.GetVersionInfo(path).FileVersion != profile.Version)
                return new(index, "version");
            return new(index, "matched");
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new(index, "missing"); }
        catch (Exception e) when (e is not OutOfMemoryException) { return new(index, "unavailable"); }
    }
}
