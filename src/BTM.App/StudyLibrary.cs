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
    private static IDisposable Lock()
    {
        var gate = new Mutex(false, @"Local\BTM.BehaviorBook");
        try
        {
            try { if (!gate.WaitOne(0)) throw new InvalidOperationException("另一窗口正在更新知识库，请稍后重试。"); }
            catch (AbandonedMutexException) { }
            return new Lease(gate);
        }
        catch { gate.Dispose(); throw; }
    }
    private sealed class Lease(Mutex gate) : IDisposable
    {
        public void Dispose() { gate.ReleaseMutex(); gate.Dispose(); }
    }
    private static void RequireCurrent(RegistryKey key, StudyRule rule)
    {
        if (Card(key, "Active") is not { } active || !rule.Encode().SequenceEqual(active.Encode()))
            throw new InvalidOperationException("卡片已变更，请重新打开应用中心。");
    }
    internal static bool Veto(Rule host, SessionRule session, string version)
    {
        try { return Load(true).Any(pair => pair.Rule.Conflicts(host, session, version)); }
        catch (Exception e) when (e is not OutOfMemoryException) { return true; }
    }
    internal static IEnumerable<(StudyRule Rule, bool Watch)> Load(bool strict = false)
    {
        using var guard = strict ? Lock() : null;
        using var root = Registry.CurrentUser.OpenSubKey(Root);
        if (root == null) yield break;
        var names = root.GetSubKeyNames();
        if (strict && names.Length > 128) throw new InvalidDataException();
        foreach (string name in names.Take(128))
        {
            if (name.Length != 64 || !name.All(Uri.IsHexDigit)) { if (strict) throw new InvalidDataException(); continue; }
            using var key = root.OpenSubKey(name);
            if (key == null) { if (strict) throw new InvalidDataException(); continue; }
            StudyRule? rule;
            try { rule = Card(key, "Active"); }
            catch (Exception e) when (!strict && e is not OutOfMemoryException) { continue; }
            if (strict && rule == null) throw new InvalidDataException();
            if (rule != null) yield return (rule, key.GetValue("Watch") is 1);
        }
    }
    internal static StudyRule? Previous(StudyRule rule)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Address(rule));
        return key == null ? null : Card(key, "Previous");
    }
    internal static void Save(StudyRule rule, bool watch, StudyRule? expected)
    {
        using var guard = Lock();
        var bytes = rule.Encode();
        if (bytes.Length > 65536) throw new InvalidDataException();
        using var previousKey = Registry.CurrentUser.OpenSubKey(Address(rule));
        if (expected != null && previousKey != null) RequireCurrent(previousKey, expected);
        else if (expected != null || previousKey != null) throw new InvalidOperationException("知识卡已变化，请先重新打开应用中心。");
        else if (Load(true).Count() >= 128) throw new InvalidOperationException("知识库最多容纳 128 张卡片。");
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
            key.DeleteValue("Goal-" + stale, false);
            key.DeleteValue("Needs-" + stale, false);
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
        using var guard = Lock();
        using var key = Registry.CurrentUser.OpenSubKey(Address(rule), true) ?? throw new InvalidDataException();
        RequireCurrent(key, rule);
        if (!facts.Valid || Facts(rule) != expected)
            throw new InvalidOperationException("知识卡或摘要已在其他窗口更新，请重新打开应用中心。");
        if (facts == new BehaviorFacts()) key.DeleteValue(BookName(rule), false);
        else key.SetValue(BookName(rule), System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(facts), RegistryValueKind.Binary);
        if (Facts(rule) != facts) throw new IOException();
    }
    internal static void SetWatch(StudyRule rule, bool watch)
    {
        using var guard = Lock();
        using var key = Registry.CurrentUser.OpenSubKey(Address(rule), true) ?? throw new InvalidDataException();
        RequireCurrent(key, rule);
        key.SetValue("Watch", watch ? 1 : 0);
    }
    internal static UsageGoal Goal(StudyRule rule)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Address(rule)) ?? throw new InvalidDataException();
        RequireCurrent(key, rule);
        var raw = key.GetValue("Goal-" + BookName(rule)[6..]);
        if (raw == null) return UsageGoal.Observe;
        if (raw is int n && Enum.IsDefined((UsageGoal)n)) return (UsageGoal)n;
        throw new InvalidDataException();
    }
    internal static void StoreGoal(StudyRule rule, UsageGoal expected, UsageGoal next)
    {
        using var guard = Lock();
        using var key = Registry.CurrentUser.OpenSubKey(Address(rule), true) ?? throw new InvalidDataException();
        if (!Enum.IsDefined(next) || Goal(rule) != expected) throw new InvalidOperationException("观察偏好已变化，请重试。");
        string field = "Goal-" + BookName(rule)[6..];
        if (next == UsageGoal.Observe) key.DeleteValue(field, false);
        else key.SetValue(field, (int)next);
        if (Goal(rule) != next) throw new IOException();
    }
    internal static NeedHistory Needs(StudyRule rule)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Address(rule)) ?? throw new InvalidDataException();
        RequireCurrent(key, rule);
        return key.GetValue("Needs-" + BookName(rule)[6..]) switch
        {
            null => new(),
            byte[] { Length: >= 1 and <= 5 } bytes => new(Encoding.Latin1.GetString(bytes)),
            _ => throw new InvalidDataException()
        };
    }
    internal static void StoreNeeds(StudyRule rule, NeedHistory expected, NeedHistory next)
    {
        using var guard = Lock();
        using var key = Registry.CurrentUser.OpenSubKey(Address(rule), true) ?? throw new InvalidDataException();
        if (Needs(rule) != expected) throw new InvalidOperationException("需求记录已变化，请重新核对。");
        string field = "Needs-" + BookName(rule)[6..];
        if (next.Answers.Length == 0) key.DeleteValue(field, false);
        else key.SetValue(field, Encoding.Latin1.GetBytes(next.Answers), RegistryValueKind.Binary);
        if (Needs(rule) != next) throw new IOException();
    }
    internal static void Forget(StudyRule rule)
    {
        using var guard = Lock();
        using (var key = Registry.CurrentUser.OpenSubKey(Address(rule)) ?? throw new InvalidDataException()) RequireCurrent(key, rule);
        Registry.CurrentUser.DeleteSubKey(Address(rule), false);
    }
    internal static int[] Counts(StudyRule rule)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Address(rule));
        return Enumerable.Range(0, 9).Select(i => key?.GetValue("Feedback" + i) is int n ? Math.Clamp(n, 0, 100000) : 0).ToArray();
    }
    internal static int Feedback(StudyRule rule, int label)
    {
        if (label is < 0 or > 8) throw new ArgumentOutOfRangeException(nameof(label));
        using var guard = Lock();
        using var key = Registry.CurrentUser.OpenSubKey(Address(rule), true) ?? throw new InvalidDataException();
        RequireCurrent(key, rule);
        string name = "Feedback" + label;
        var count = key.GetValue(name) is int n ? Math.Clamp(n, 0, 99999) + 1 : 1;
        key.SetValue(name, count);
        return count;
    }
}
