using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BTM.Core;

// A bounded, non-authoritative log hint. Never expose raw lines, absolute times, or process IDs.
public sealed record ComponentRhythm(int Starts, int NearHalfHour, int Intervals)
{
    public const int MaxBytes = 1024 * 1024;
    public bool Regular => Intervals >= 3 && NearHalfHour == Intervals;
    public bool ActionAuthorized => false;
    public bool DisplayVerified => false;

    public static ComponentRhythm? Measure(ReadOnlySpan<byte> data, string marker)
    {
        if (data.Length is 0 or > MaxBytes || data.Contains((byte)0) || marker.Length is < 3 or > 96 ||
            !Regex.IsMatch(marker, @"\A[A-Za-z][A-Za-z0-9_]*::[A-Za-z][A-Za-z0-9_]*\z", RegexOptions.CultureInvariant)) return null;
        var token = Encoding.ASCII.GetBytes(marker + "\t(");
        int count = 0, near = 0;
        DateTime previous = default;
        while (!data.IsEmpty)
        {
            int end = data.IndexOf((byte)'\n');
            if (end < 0 || end > 4096) return null;
            var line = data[..end];
            data = data[(end + 1)..];
            if (line.IndexOf(token) < 0 || line.IndexOf("):start "u8) < 0) continue;
            if (line.Length <= 19 || line[18] != '\t') return null;
            var body = line[19..];
            int tab = body.IndexOf((byte)'\t');
            if (tab is < 1 or > 10 || body[..tab].IndexOfAnyExceptInRange((byte)'0', (byte)'9') >= 0 ||
                !body[(tab + 1)..].StartsWith(token)) return null;
            var suffix = body[(tab + 1 + token.Length)..];
            int sep = suffix.IndexOf("):start "u8);
            if (sep is < 1 or > 6 || suffix[..sep].IndexOfAnyExceptInRange((byte)'0', (byte)'9') >= 0) return null;
            // The format has no year or time zone. Reject rollbacks, including a year boundary.
            if (!DateTime.TryParseExact("2000-" + Encoding.ASCII.GetString(line[..18]), "yyyy-MM-dd\tHH:mm:ss.fff",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) || at <= previous) return null;
            if (count > 0 && Math.Abs((at - previous).TotalSeconds - 1800) <= 2) near++;
            previous = at;
            count++;
        }
        return count < 2 ? null : new(count, near, count - 1);
    }
}
