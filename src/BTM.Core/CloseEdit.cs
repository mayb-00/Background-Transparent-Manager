using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BTM.Core;

// The host binds the reviewed product, exact setting, install and file identity.
// A receipt is a consistency check, never permission to write or a secret.
public sealed record CloseEdit(string Binding, string Key, CloseMode Initial, string Before, string After)
{
    public CloseMode Target => Initial switch
    {
        CloseMode.Confirm => CloseMode.Direct,
        CloseMode.Direct => CloseMode.Confirm,
        _ => CloseMode.Unknown
    };

    private static int Locate(ReadOnlyMemory<byte> bytes, string key, CloseMode expected)
    {
        if (expected is not (CloseMode.Confirm or CloseMode.Direct) || string.IsNullOrWhiteSpace(key) ||
            key.Length > 96 || key.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_')) ||
            SavedClose.Decode(bytes, key, 0, 1) != expected) throw new InvalidDataException();
        try
        {
            _ = new UTF8Encoding(false, true).GetCharCount(bytes.Span);
            var reader = new Utf8JsonReader(bytes.Span, new JsonReaderOptions { MaxDepth = 16 });
            int offset = -1;
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName ||
                    !key.Equals(reader.GetString(), StringComparison.OrdinalIgnoreCase)) continue;
                if (reader.CurrentDepth != 1 || reader.ValueIsEscaped || !reader.ValueTextEquals(key) ||
                    offset >= 0 || !reader.Read() ||
                    reader.TokenType != JsonTokenType.Number || reader.ValueSpan.Length != 1 ||
                    reader.ValueSpan[0] != (expected == CloseMode.Confirm ? (byte)'0' : (byte)'1'))
                    throw new InvalidDataException();
                offset = checked((int)reader.TokenStartIndex);
            }
            return offset >= 0 ? offset : throw new InvalidDataException();
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException();
        }
    }

    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    public static CloseEdit Prepare(ReadOnlyMemory<byte> bytes, string key, string binding, CloseMode expected)
    {
        if (binding is not { Length: 64 } || !binding.All(char.IsAsciiHexDigitUpper)) throw new InvalidDataException();
        int offset = Locate(bytes, key, expected);
        var copy = bytes.ToArray();
        try
        {
            copy[offset] ^= 1;
            if (Locate(copy, key, expected == CloseMode.Confirm ? CloseMode.Direct : CloseMode.Confirm) != offset)
                throw new InvalidDataException();
            return new(binding, key, expected, Hash(bytes.Span), Hash(copy));
        }
        finally { CryptographicOperations.ZeroMemory(copy); }
    }

    public SettingReturn Inspect(ReadOnlyMemory<byte> current, string key, string binding)
    {
        if (current.Length is 0 or > SavedClose.MaxBytes || key != Key || binding != Binding || Target == CloseMode.Unknown)
            return SettingReturn.Conflict;
        try
        {
            var hash = Hash(current.Span);
            if (hash == Before && Prepare(current, key, binding, Initial) == this) return SettingReturn.Original;
            if (hash == After && Prepare(current, key, binding, Target) == new CloseEdit(binding, key, Target, After, Before))
                return SettingReturn.Changed;
        }
        catch (InvalidDataException) { }
        return SettingReturn.Conflict;
    }

    public (int Offset, byte Value) Plan(ReadOnlyMemory<byte> current, string key, string binding, bool restore)
    {
        if (Inspect(current, key, binding) != (restore ? SettingReturn.Changed : SettingReturn.Original))
            throw new InvalidOperationException();
        int offset = Locate(current, key, restore ? Target : Initial);
        return (offset, (byte)(current.Span[offset] ^ 1));
    }
}
