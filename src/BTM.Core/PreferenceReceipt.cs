using System.Security.Cryptography;
using System.Text.Json;

namespace BTM.Core;

// Evidence only: the SHA-256 trailer detects accidental damage, not forgery.
public sealed record PreferenceReceipt(string App, string Binding, string Original, string Target, bool Trial, Guid Id)
{
    private const int MaxBytes = 512;

    internal static bool IsSaveOnlyApp(string app) => app is
        "life-bilibili" or "life-qqmusic" or "life-netease-music" or "life-iqiyi" or "life-qqlive" or "life-thunder";

    internal static bool IsDisableOnlySlot(string app) => app is "life-thunder-links" or "life-bilibili-login";

    private bool Valid => Id != Guid.Empty && Binding is { Length: 64 } && Binding.All(char.IsAsciiHexDigitUpper) &&
        (IsDisableOnlySlot(App) ? !Trial && Original == "on" && Target == "off" :
        App == "ldplayer"
            ? (Original, Target) is ("confirm", "exit") or ("exit", "confirm")
            : (App == "douyin" || (!Trial && IsSaveOnlyApp(App))) &&
              (Original, Target) is ("tray", "exit") or ("exit", "tray"));

    public byte[] Encode()
    {
        if (!Valid) throw new InvalidDataException();
        var payload = JsonSerializer.SerializeToUtf8Bytes(this);
        if (payload.Length + SHA256.HashSizeInBytes > MaxBytes) throw new InvalidDataException();
        return [.. payload, .. SHA256.HashData(payload)];
    }

    public static PreferenceReceipt Decode(byte[] raw)
    {
        if (raw is null || raw.Length <= SHA256.HashSizeInBytes || raw.Length > MaxBytes)
            throw new InvalidDataException();
        try
        {
            var payload = raw.AsSpan(..^SHA256.HashSizeInBytes);
            var receipt = JsonSerializer.Deserialize<PreferenceReceipt>(payload);
            // Compare the entire encoding to check both canonical form and checksum.
            if (receipt is null || !raw.AsSpan().SequenceEqual(receipt.Encode())) throw new InvalidDataException();
            return receipt;
        }
        catch (JsonException e) { throw new InvalidDataException("Invalid preference receipt.", e); }
    }

    public string Inspect(string app, string binding, string current)
    {
        if (!Valid || App != app || Binding != binding) return "conflict";
        return current == Original ? "original" : current == Target ? "changed" : "conflict";
    }
}
