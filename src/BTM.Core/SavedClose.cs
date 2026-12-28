using System.Text.Json;

namespace BTM.Core;

public enum CloseMode { Unknown, Confirm, Direct }

public static class SavedClose
{
    public const int MaxBytes = 65536;

    public static CloseMode Decode(ReadOnlyMemory<byte> input, string key, int confirm, int direct)
    {
        if (input.Length is 0 or > MaxBytes || string.IsNullOrWhiteSpace(key) || confirm == direct)
            return CloseMode.Unknown;
        try
        {
            using var doc = JsonDocument.Parse(input, new JsonDocumentOptions { MaxDepth = 16 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return CloseMode.Unknown;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = CloseMode.Unknown;
            foreach (var field in doc.RootElement.EnumerateObject())
            {
                if (!names.Add(field.Name)) return CloseMode.Unknown;
                if (!field.NameEquals(key)) continue;
                if (field.Value.ValueKind != JsonValueKind.Number || !field.Value.TryGetInt32(out int value) ||
                    field.Value.GetRawText() == "-0") return CloseMode.Unknown;
                if (value == confirm) result = CloseMode.Confirm;
                if (value == direct) result = CloseMode.Direct;
            }
            return result;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            return CloseMode.Unknown;
        }
    }
}
