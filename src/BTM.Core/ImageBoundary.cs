using System.Text.RegularExpressions;

namespace BTM.Core;

// Negative evidence only: two identical OS inventory reads on a different local volume.
public static class ImageBoundary
{
    public static bool StableInstance(DateTime scanUtc, DateTime? before, DateTime? after) =>
        scanUtc.Kind == DateTimeKind.Utc && before is { Kind: DateTimeKind.Utc } born &&
        after is { Kind: DateTimeKind.Utc } && before == after && born > DateTime.UnixEpoch &&
        scanUtc - born >= TimeSpan.FromSeconds(1);

    public static bool OtherVolume(string? entry, string? first, string? second, string expectedLeaf)
    {
        static string? Volume(string? value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 32767 || value.Any(char.IsControl) ||
                value.Contains('/') || value.Contains(':')) return null;
            string[] parts = value.Split('\\');
            if (parts.Length < 4 || parts[0] != "" || !parts[1].Equals("Device", StringComparison.OrdinalIgnoreCase) ||
                !Regex.IsMatch(parts[2], @"\AHarddiskVolume[1-9][0-9]*\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
                parts.Skip(3).Any(p => p.Length == 0 || p.EndsWith('.') || p.EndsWith(' '))) return null;
            return parts[2];
        }
        return first == second && Volume(entry) is { } target && Volume(first) is { } other &&
            !string.Equals(target, other, StringComparison.OrdinalIgnoreCase) &&
            expectedLeaf.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !expectedLeaf.Contains('\\') &&
            first!.EndsWith("\\" + expectedLeaf, StringComparison.OrdinalIgnoreCase);
    }
}
