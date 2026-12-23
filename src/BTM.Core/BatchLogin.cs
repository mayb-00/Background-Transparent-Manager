using System.Text.Json;
using System.Text.Json.Serialization;

namespace BTM.Core;

public sealed record LoginItem(string Name, string File, string Publisher, string Digest)
{
    public string Command => "\"" + File + "\"";
    public bool Valid => !string.IsNullOrWhiteSpace(Name) && Name.Length <= 128 && !Name.Any(char.IsControl) &&
        !Name.Contains('\\') && !Name.Contains('/') && !Name.Contains('&') &&
        !string.IsNullOrWhiteSpace(File) && File.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !File.Any(char.IsControl) && !File.Contains('"') &&
        !string.IsNullOrWhiteSpace(Publisher) && !Publisher.Any(char.IsControl) && Digest is { Length: 64 } && Digest.All(Uri.IsHexDigit);
}
// Existing local receipts include the computed Command property. Require the same byte representation
// that was written, without treating that property as an independent command to execute.
public static class LoginReceipt
{
    private static readonly JsonSerializerOptions Strict = new()
    {
        AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 2
    };
    public static byte[] Encode(LoginItem item)
    {
        if (!item.Valid) throw new InvalidDataException();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(item);
        return bytes.Length <= 8192 ? bytes : throw new InvalidDataException();
    }
    public static LoginItem Decode(byte[] bytes)
    {
        if (bytes.Length is 0 or > 8192) throw new InvalidDataException();
        try
        {
            var item = JsonSerializer.Deserialize<LoginItem>(bytes, Strict);
            if (item == null || !bytes.AsSpan().SequenceEqual(Encode(item))) throw new InvalidDataException();
            return item;
        }
        catch (JsonException) { throw new InvalidDataException(); }
    }
}
public interface ILoginStore
{
    LoginItem? Saved(string name);
    void Save(LoginItem item);
    void Release(LoginItem item);
    void Check(LoginItem item);
    string? Current(string name);
    void Replace(LoginItem item, bool restore);
}

// Independent durable receipts; no partial batch is reported as complete. The caller
// previews and confirms a fixed list. Retry a recorded item via restoration only.
public static class BatchLogin
{
    public static void Apply(ILoginStore store, LoginItem[] items, bool restore) => Preview(store, items, restore).Commit();

    public static LoginPlan Preview(ILoginStore store, LoginItem[] items, bool restore) => new(store, items, restore);
}

// Binds the exact pre-confirmation state to the same store. Restoration of an already present
// command only releases its receipt; it must not put the command back if the user then removes it.
public sealed class LoginPlan
{
    private readonly ILoginStore store;
    private readonly LoginItem[] items;
    private readonly bool restore;
    private readonly string?[] original;
    private int used;
    public int Writes => restore ? original.Count(x => x == null) : items.Length;
    public int ReleaseOnly => items.Length - Writes;

    internal LoginPlan(ILoginStore store, LoginItem[] items, bool restore)
    {
        this.store = store;
        this.items = items.ToArray();
        this.restore = restore;
        if (this.items.Length is < 1 or > 8 || this.items.Any(i => !i.Valid) ||
            this.items.DistinctBy(i => i.Name, StringComparer.OrdinalIgnoreCase).Count() != this.items.Length)
            throw new InvalidDataException();
        original = this.items.Select(i => store.Current(i.Name)).ToArray();
        for (int i = 0; i < this.items.Length; i++)
        {
            if (original[i] != this.items[i].Command && (!restore || original[i] != null)) throw Conflict();
            Verify(i, original[i], restore);
        }
    }
    private static InvalidOperationException Conflict() => new("登录项、文件或回执已变化，停止操作。请重新核对。");
    private void Verify(int index, string? expected, bool receipt)
    {
        var item = items[index];
        store.Check(item);
        if (store.Saved(item.Name) != (receipt ? item : null) || store.Current(item.Name) != expected) throw Conflict();
    }
    public void Commit()
    {
        if (Interlocked.Exchange(ref used, 1) != 0) throw Conflict();
        for (int i = 0; i < items.Length; i++) Verify(i, original[i], restore);
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            Verify(i, original[i], restore);
            if (!restore) store.Save(item);
            Verify(i, original[i], true);
            if (!restore || original[i] == null) store.Replace(item, restore);
            Verify(i, restore ? item.Command : null, true);
        }
        // A later write may have invalidated an earlier result. Keep receipts until all are verified.
        for (int i = 0; i < items.Length; i++) Verify(i, restore ? items[i].Command : null, true);
        if (!restore) return;
        for (int i = 0; i < items.Length; i++)
        {
            Verify(i, items[i].Command, true);
            store.Release(items[i]);
            Verify(i, items[i].Command, false);
        }
        for (int i = 0; i < items.Length; i++) Verify(i, items[i].Command, false);
    }
}
