using System.Security.Cryptography;
using System.Text;

namespace BTM.Core;

public enum ExitMode { Off, Enabled, Paused }

// The checksum detects corruption. This preference grants no authority to act.
public sealed record ExitChoice
{
    public ExitMode Mode { get; }
    public string Binding { get; }
    public Guid Generation { get; }

    private ExitChoice(ExitMode mode, string binding, Guid generation) =>
        (Mode, Binding, Generation) = (mode, binding, generation);

    public static ExitChoice Read(string? raw, string binding)
    {
        if (binding is not { Length: 64 } || !binding.All(char.IsAsciiHexDigitUpper))
            throw new InvalidDataException();
        if (raw is null) return new(ExitMode.Off, binding, Guid.NewGuid());
        int maxLength = "EX1:Enabled:::".Length + 64 + 32 + 64;
        if (raw.Length > maxLength || raw.Split(':') is not ["EX1", var name, var scope, var id, _] ||
            scope != binding || !Guid.TryParseExact(id, "N", out var generation) || generation == Guid.Empty)
            throw new InvalidDataException();

        var mode = name switch
        {
            "Off" => ExitMode.Off,
            "Enabled" => ExitMode.Enabled,
            "Paused" => ExitMode.Paused,
            _ => throw new InvalidDataException()
        };
        var choice = new ExitChoice(mode, binding, generation);
        if (choice.Encode() != raw) throw new InvalidDataException();
        return choice;
    }

    public string Encode()
    {
        var payload = $"EX1:{Mode}:{Binding}:{Generation:N}";
        return payload + ":" + Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(payload)));
    }

    public ExitChoice Change(ExitMode next, bool confirmed)
    {
        bool allowed = (Mode, next) switch
        {
            (ExitMode.Off, ExitMode.Enabled) => confirmed,
            (ExitMode.Enabled, ExitMode.Paused or ExitMode.Off) => true,
            (ExitMode.Paused, ExitMode.Enabled or ExitMode.Off) => true,
            _ => false
        };
        if (!allowed) throw new InvalidOperationException();
        return new(next, Binding, Guid.NewGuid());
    }

    public bool Continues(ExitChoice? current) =>
        Mode == ExitMode.Enabled && current is { Mode: ExitMode.Enabled } &&
        Generation == current.Generation && Binding == current.Binding;
}
