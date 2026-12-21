using System.Text;

namespace BTM.Core;

// Offline inventory schema review, never evidence that an application is installed or authorized.
public sealed record RuleReview(int Programs, int Trays, int Background, int Services, int TestedVersions)
{
    public static RuleReview Describe(Rule rule) => new(rule.Programs.Length,
        rule.Programs.Count(p => p.Role == Role.Tray), rule.Programs.Count(p => p.Role == Role.Background),
        rule.Services.Length, rule.TestedVersions.Length);

    // Return categories only. No paths, arguments, registry values or app-specific identifiers.
    public static string[] Changes(Rule previous, Rule next)
    {
        var result = new List<string>();
        if (previous.DisplayName != next.DisplayName) result.Add("display-name");
        if (previous.Signer != next.Signer || previous.DefaultFolder != next.DefaultFolder ||
            previous.UninstallKey != next.UninstallKey || previous.Main != next.Main) result.Add("installation");
        if (!previous.TestedVersions.Order(StringComparer.Ordinal).SequenceEqual(next.TestedVersions.Order(StringComparer.Ordinal)))
            result.Add("version-coverage");
        if (!previous.Programs.OrderBy(p => p.File, StringComparer.Ordinal).SequenceEqual(
            next.Programs.OrderBy(p => p.File, StringComparer.Ordinal))) result.Add("programs");
        if (previous.Run != next.Run) result.Add("login");
        if (previous.Task != next.Task) result.Add("scheduled-task");
        if (!previous.Services.SequenceEqual(next.Services)) result.Add("services");
        return [.. result];
    }

    public static Rule Read(Stream stream)
    {
        const int limit = 65536;
        var buffer = new byte[limit + 1];
        int count = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        if (count > limit) throw new InvalidDataException("规则文件超过 64 KiB。");
        var data = buffer.AsSpan(0, count);
        if (data.StartsWith(Encoding.UTF8.Preamble)) data = data[Encoding.UTF8.Preamble.Length..];
        return Rule.Parse(new UTF8Encoding(false, true).GetString(data));
    }
}
