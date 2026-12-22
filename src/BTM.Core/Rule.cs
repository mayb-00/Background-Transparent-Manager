using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BTM.Core;

public enum Role { Main, Tray, Background }
public sealed record ProgramRule(string File, Role Role, string Label);
public sealed record RunRule(string Value, string Target, string Arguments);
public sealed record TaskRule(string Path, string Target, string Arguments);
public sealed record ServiceRule(string Name, string Target, bool Hosted, string Label);

// Declarative inventory only. Paths are relative to a verified installation, never launched.
public sealed record Rule(int Schema, string DisplayName, string Signer, string UninstallKey,
    string DefaultFolder, string[] TestedVersions, ProgramRule[] Programs,
    RunRule Run, TaskRule Task, ServiceRule[] Services)
{
    public string Main => Programs.Single(p => p.Role == Role.Main).File;
    public static Rule Parse(string json)
    {
        // Web defaults match keys case-insensitively. Reject ambiguous input before
        // deserialization, including alternate casing of a second nested field.
        using var document = JsonDocument.Parse(json);
        CheckKeys(document.RootElement);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true,
            Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
        };
        var rule = JsonSerializer.Deserialize<Rule>(json, options) ?? throw new InvalidDataException("规则为空");
        rule.Validate();
        return rule;
    }

    internal static void CheckKeys(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
            foreach (var child in element.EnumerateArray()) CheckKeys(child);
        if (element.ValueKind != JsonValueKind.Object) return;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in element.EnumerateObject())
        {
            if (!names.Add(field.Name)) throw new InvalidDataException("规则含重复字段。");
            if (field.Name.Equals("role", StringComparison.OrdinalIgnoreCase) &&
                (field.Value.ValueKind != JsonValueKind.String || !Enum.GetNames<Role>().Contains(field.Value.GetString(), StringComparer.OrdinalIgnoreCase)))
                throw new InvalidDataException("程序角色必须是单一的已登记角色。");
            CheckKeys(field.Value);
        }
    }

    private void Validate()
    {
        static bool Key(string s) => Regex.IsMatch(s, @"\A[\w-][\w. -]{0,100}\z") && !s.EndsWith('.') && !s.EndsWith(' ');
        static bool Relative(string s) => s.Length is > 0 and < 260 && s.Split('\\').All(Key);
        static bool Target(string s) => Relative(s.Replace("{version}", "1.0")) &&
            (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || s.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
        static bool Text(string s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 125 && !s.Any(char.IsControl);
        if (Schema != 1 || !Text(DisplayName) || !Text(Signer) || !Key(UninstallKey) || !Relative(DefaultFolder)
            || TestedVersions.Any(v => !Version.TryParse(v, out _))
            || Programs.Length is < 1 or > 32 || Programs.Any(p => p is null || !Enum.IsDefined(p.Role) || !Target(p.File) || !Text(p.Label)
                || !p.File.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            || Programs.Count(p => p.Role == Role.Main) != 1 || Main.Contains('{')
            || Programs.DistinctBy(p => p.File, StringComparer.OrdinalIgnoreCase).Count() != Programs.Length
            || !Key(Run.Value) || !Task.Path.StartsWith('\\') || !Relative(Task.Path[1..])
            || !Programs.Any(p => p.File == Run.Target) || !Programs.Any(p => p.File == Task.Target)
            || Run.Arguments.Any(char.IsControl) || Task.Arguments.Any(char.IsControl)
            || Services.Length > 16 || Services.Any(s => s is null || !Key(s.Name) || !Target(s.Target) || !Text(s.Label)
                || s.Hosted != s.Target.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            || Services.DistinctBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Count() != Services.Length)
            throw new InvalidDataException("规则格式、路径或组件引用无效");
    }
}
