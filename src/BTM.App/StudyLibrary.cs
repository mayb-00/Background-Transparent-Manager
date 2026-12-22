using BTM.Core;
using Microsoft.Win32;
using System.Security.Cryptography;
using System.Text;

namespace BTM.App;

// Separate from management receipts and executable adapters. No profile or write permissions.
internal static class StudyLibrary
{
    private const string Root = @"Software\BTM\InventoryCards";
    private static string Address(StudyRule rule) => Root + "\\" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rule.Key)));
    private static StudyRule? Card(RegistryKey key, string pointer)
    {
        if (key.GetValue(pointer) is not string id || id.Length != 64 || !id.All(Uri.IsHexDigit) ||
            key.GetValue(id) is not byte[] bytes || bytes.Length > 65536 || Convert.ToHexString(SHA256.HashData(bytes)) != id) return null;
        var rule = StudyRule.Decode(bytes);
        return key.Name.EndsWith("\\" + Address(rule), StringComparison.OrdinalIgnoreCase) ? rule : null;
    }
    internal static IEnumerable<(StudyRule Rule, bool Watch)> Load()
    {
        using var root = Registry.CurrentUser.OpenSubKey(Root);
        if (root == null) yield break;
        foreach (string name in root.GetSubKeyNames().Where(n => n.Length == 64 && n.All(Uri.IsHexDigit)).Take(128))
        {
            using var key = root.OpenSubKey(name);
            if (key == null) continue;
            StudyRule? rule;
            try { rule = Card(key, "Active"); }
            catch (Exception e) when (e is not OutOfMemoryException) { continue; }
            if (rule != null) yield return (rule, key.GetValue("Watch") is 1);
        }
    }
    internal static StudyRule? Previous(StudyRule rule)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Address(rule));
        return key == null ? null : Card(key, "Previous");
    }
    internal static void Save(StudyRule rule, bool watch)
    {
        var bytes = rule.Encode();
        var id = Convert.ToHexString(SHA256.HashData(bytes));
        using var key = Registry.CurrentUser.CreateSubKey(Address(rule));
        if (key.GetValue("Active") is string old && old != id && Card(key, "Active") != null) key.SetValue("Previous", old);
        key.SetValue(id, bytes, RegistryValueKind.Binary);
        if (key.GetValue(id) is not byte[] check || !bytes.SequenceEqual(check)) throw new IOException();
        key.SetValue("Active", id);
        key.SetValue("Watch", watch ? 1 : 0);
        if (Card(key, "Active") == null) throw new IOException();
        var previous = key.GetValue("Previous") as string;
        foreach (var stale in key.GetValueNames().Where(n => n.Length == 64 && n.All(Uri.IsHexDigit) && n != id && n != previous))
        {
            key.DeleteValue(stale, false);
            key.DeleteValue("Facts-" + stale, false);
        }
    }
    // A versioned aggregate; no executable paths, timestamps, session IDs or raw observations.
    private static string BookName(StudyRule rule) => "Facts-" + Convert.ToHexString(SHA256.HashData(rule.Encode()));
    internal static BehaviorFacts Facts(StudyRule rule)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Address(rule));
        if (key?.GetValue(BookName(rule)) is not { } raw) return new();
        if (raw is byte[] { Length: <= 512 } bytes && System.Text.Json.JsonSerializer.Deserialize<BehaviorFacts>(bytes) is { Valid: true } facts) return facts;
        throw new InvalidDataException();
    }
    internal static void StoreFacts(StudyRule rule, BehaviorFacts expected, BehaviorFacts facts)
    {
        using var gate = new Mutex(false, @"Local\BTM.BehaviorBook");
        try { if (!gate.WaitOne(0)) throw new InvalidOperationException("另一窗口正在保存，请稍后重试。"); }
        catch (AbandonedMutexException) { }
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Address(rule), true) ?? throw new InvalidDataException();
            if (!facts.Valid || key.GetValue("Active") as string != BookName(rule)[6..] || Facts(rule) != expected)
                throw new InvalidOperationException("知识卡或摘要已在其他窗口更新，请重新打开应用中心。");
            if (facts == new BehaviorFacts()) key.DeleteValue(BookName(rule), false);
            else key.SetValue(BookName(rule), System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(facts), RegistryValueKind.Binary);
            if (Facts(rule) != facts) throw new IOException();
        }
        finally { gate.ReleaseMutex(); }
    }
    internal static void SetWatch(StudyRule rule, bool watch)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Address(rule), true) ?? throw new InvalidDataException();
        if (Card(key, "Active") is not { } current || rule.Diff(current).Length != 0)
            throw new InvalidOperationException("知识卡已在其他窗口变化，请重新打开中心。");
        key.SetValue("Watch", watch ? 1 : 0);
    }
    internal static void Forget(StudyRule rule) => Registry.CurrentUser.DeleteSubKey(Address(rule), false);
    internal static int[] Counts(StudyRule rule)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Address(rule));
        return Enumerable.Range(0, 9).Select(i => key?.GetValue("Feedback" + i) is int n ? Math.Clamp(n, 0, 100000) : 0).ToArray();
    }
    internal static int Feedback(StudyRule rule, int label)
    {
        if (label is < 0 or > 8) throw new ArgumentOutOfRangeException(nameof(label));
        using var key = Registry.CurrentUser.CreateSubKey(Address(rule));
        string name = "Feedback" + label;
        var count = key.GetValue(name) is int n ? Math.Clamp(n, 0, 99999) + 1 : 1;
        key.SetValue(name, count);
        return count;
    }
}
