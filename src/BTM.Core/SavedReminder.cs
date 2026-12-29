using System.Text;

namespace BTM.Core;

// A narrow on-disk observation, not a general INI reader or an effective notification state.
public static class SavedReminder
{
    public const int MaxBytes = 65535;

    public static bool? Decode(ReadOnlySpan<byte> bytes, string section, string key)
    {
        if (bytes.Length is 0 or > MaxBytes || !Identifier(section) || !Identifier(key)) return null;
        foreach (byte b in bytes)
            if (b is not (13 or 10 or >= 32 and <= 126)) return null;

        var sections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? current = null;
        bool? found = null;
        // Never materialize unrelated values as managed strings.
        foreach (var range in bytes.Split("\r\n"u8))
        {
            var line = bytes[range];
            if (line.IsEmpty) continue;
            if (line.ContainsAny((byte)'\n', (byte)'\r')) return null;
            if (line[0] == '[')
            {
                if (line[^1] != ']') return null;
                current = Encoding.ASCII.GetString(line[1..^1]);
                if (!Identifier(current) || !sections.Add(current)) return null;
                keys.Clear();
                continue;
            }
            int at = line.IndexOf((byte)'=');
            if (current == null || at <= 0) return null;
            string name = Encoding.ASCII.GetString(line[..at]);
            if (!Identifier(name) || !keys.Add(name)) return null;
            if (!name.Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
            if (current != section || name != key || found != null) return null;
            if (line.Length != at + 2 || line[at + 1] is not (48 or 49)) return null;
            found = line[at + 1] == '1';
        }
        return found;
    }

    private static bool Identifier(string value) => !string.IsNullOrEmpty(value) &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
}
