namespace BTM.Core;

public sealed record LoginItem(string Name, string File, string Publisher, string Digest)
{
    public string Command => "\"" + File + "\"";
    public bool Valid => !string.IsNullOrWhiteSpace(Name) && Name.Length <= 128 && !Name.Any(char.IsControl) &&
        !Name.Contains('\\') && !Name.Contains('/') && !Name.Contains('&') &&
        File.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !File.Any(char.IsControl) && !File.Contains('"') &&
        !string.IsNullOrWhiteSpace(Publisher) && !Publisher.Any(char.IsControl) && Digest.Length == 64 && Digest.All(Uri.IsHexDigit);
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
    public static void Apply(ILoginStore store, LoginItem[] items, bool restore)
    {
        if (items.Length is < 1 or > 32 || items.Any(i => !i.Valid) ||
            items.DistinctBy(i => i.Name, StringComparer.OrdinalIgnoreCase).Count() != items.Length)
            throw new InvalidDataException();
        foreach (var item in items) Verify(item);
        foreach (var item in items)
        {
            Verify(item);
            if (!restore) store.Save(item);
            if (store.Saved(item.Name) != item) throw new InvalidOperationException("记录回读不符。");
            store.Check(item);
            if (!restore || store.Current(item.Name) == null) store.Replace(item, restore);
            if (store.Current(item.Name) != (restore ? item.Command : null)) throw new InvalidOperationException("登录项回读失败。");
            if (restore) store.Release(item);
        }
        void Verify(LoginItem item)
        {
            store.Check(item);
            var current = store.Current(item.Name);
            if (store.Saved(item.Name) != (restore ? item : null) || (current != item.Command && (!restore || current != null)))
                throw new InvalidOperationException("出现外部修改，停止操作。");
        }
    }
}
