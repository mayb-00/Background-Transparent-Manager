using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BTM.Core;

// A byte transform for a single, documented option. No file paths, I/O, authorization or execution.
public enum RecommendationOrigin { Missing, ExplicitFalse, AlreadyTrue }
public enum SettingReturn { Original, Changed, Conflict }

public sealed class RecommendationSetting
{
    private const string Key = "extensions.ignoreRecommendations";
    private const int Limit = 256 * 1024;
    private const int ReceiptLength = 4 + 32 * 3;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly byte[] scope;
    private readonly byte[] original;
    private int used;
    public RecommendationOrigin Origin { get; }

    private RecommendationSetting(ReadOnlySpan<byte> input, ReadOnlySpan<byte> binding)
    {
        if (binding.Length != 32) throw new InvalidDataException();
        scope = binding.ToArray();
        Origin = Inspect(input).Origin;
        original = SHA256.HashData(input);
    }

    // The caller binds the product build, profile and file identity before preview and on every return.
    public static RecommendationSetting Preview(ReadOnlySpan<byte> input, ReadOnlySpan<byte> binding) => new(input, binding);

    public (byte[] Content, byte[] Receipt) Prepare(ReadOnlySpan<byte> current, ReadOnlySpan<byte> binding)
    {
        if (Interlocked.Exchange(ref used, 1) != 0 || Origin == RecommendationOrigin.AlreadyTrue ||
            !binding.SequenceEqual(scope) || current.Length > Limit || !SHA256.HashData(current).AsSpan().SequenceEqual(original))
            throw new InvalidOperationException();
        var info = Inspect(current);
        var patch = Origin == RecommendationOrigin.ExplicitFalse ? "true"u8 : Insert(info.HasProperties);
        int remove = Origin == RecommendationOrigin.ExplicitFalse ? 5 : 0;
        var content = Splice(current, info.Offset, remove, patch);
        if (Inspect(content).Origin != RecommendationOrigin.AlreadyTrue) throw new InvalidDataException();
        // Store no settings contents. The inverse is reconstructed only for the exact approved result.
        byte kind = remove != 0 ? (byte)1 : info.HasProperties ? (byte)2 : (byte)3;
        byte[] receipt = [.. "BR1"u8, kind, .. scope, .. original, .. SHA256.HashData(content)];
        return (content, receipt);
    }

    public static SettingReturn Recover(ReadOnlySpan<byte> current, ReadOnlySpan<byte> binding,
        ReadOnlySpan<byte> receipt, out byte[]? restored)
    {
        restored = null;
        if (receipt.Length != ReceiptLength || !receipt.StartsWith("BR1"u8) || receipt[3] is < 1 or > 3 ||
            !binding.SequenceEqual(receipt[4..36]) || current.Length > Limit) return SettingReturn.Conflict;
        var digest = SHA256.HashData(current).AsSpan();
        bool present = digest.SequenceEqual(receipt[36..68]);
        if (!present && !digest.SequenceEqual(receipt[68..])) return SettingReturn.Conflict;
        try
        {
            byte[] candidate;
            if (present) candidate = current.ToArray();
            else
            {
                var info = Inspect(current);
                if (info.Origin != RecommendationOrigin.AlreadyTrue) return SettingReturn.Conflict;
                if (receipt[3] == 1) candidate = Splice(current, info.Offset, 4, "false"u8);
                else
                {
                    var patch = Insert(receipt[3] == 2);
                    if (!current[info.Open..].StartsWith(patch)) return SettingReturn.Conflict;
                    candidate = Splice(current, info.Open, patch.Length, []);
                }
            }
            // Rebuild both fingerprints and the origin tag, including for an interrupted pre-write.
            var plan = Preview(candidate, binding);
            if (plan.Origin == RecommendationOrigin.AlreadyTrue || !plan.Prepare(candidate, binding).Receipt.AsSpan().SequenceEqual(receipt))
                return SettingReturn.Conflict;
            if (present) return SettingReturn.Original;
            restored = candidate;
            return SettingReturn.Changed;
        }
        catch (InvalidDataException) { return SettingReturn.Conflict; }
    }

    private static ReadOnlySpan<byte> Insert(bool comma) => comma
        ? "\"extensions.ignoreRecommendations\":true,"u8 : "\"extensions.ignoreRecommendations\":true"u8;

    private static byte[] Splice(ReadOnlySpan<byte> input, int offset, int remove, ReadOnlySpan<byte> replacement)
    {
        if (offset < 0 || offset + remove > input.Length || input.Length - remove + replacement.Length > Limit)
            throw new InvalidDataException();
        return [.. input[..offset], .. replacement, .. input[(offset + remove)..]];
    }

    private readonly record struct Location(RecommendationOrigin Origin, int Offset, int Open, bool HasProperties);
    private static Location Inspect(ReadOnlySpan<byte> input)
    {
        if (input.Length is 0 or > Limit) throw new InvalidDataException();
        try
        {
            _ = Utf8.GetCharCount(input);
            int bom = input.StartsWith(Encoding.UTF8.Preamble) ? 3 : 0;
            var reader = new Utf8JsonReader(input[bom..], new JsonReaderOptions
                { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 32 });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw new InvalidDataException();
            int open = bom + (int)reader.BytesConsumed, offset = open;
            var origin = RecommendationOrigin.Missing;
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString()!;
                if (!keys.Add(name) || keys.Count > 4096 || !reader.Read()) throw new InvalidDataException();
                if (name == Key)
                {
                    offset = bom + (int)reader.TokenStartIndex;
                    origin = reader.TokenType switch
                    {
                        JsonTokenType.True => RecommendationOrigin.AlreadyTrue,
                        JsonTokenType.False => RecommendationOrigin.ExplicitFalse,
                        _ => throw new InvalidDataException()
                    };
                }
                else
                {
                    if (name.Equals(Key, StringComparison.OrdinalIgnoreCase) || name.Equals("extensions", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException();
                    if (reader.TokenType is JsonTokenType.StartArray or JsonTokenType.StartObject)
                    {
                        int depth = reader.CurrentDepth;
                        while (reader.Read() && reader.CurrentDepth > depth)
                            if (reader.TokenType == JsonTokenType.PropertyName &&
                                reader.GetString()!.Equals(Key, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
                    }
                }
            }
            if (reader.TokenType != JsonTokenType.EndObject || reader.Read()) throw new InvalidDataException();
            return new(origin, offset, open, keys.Count > 0);
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or InvalidOperationException)
        {
            throw new InvalidDataException();
        }
    }
}
