using BTM.Core;
using Microsoft.Win32;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BTM.App;

internal static class ShellEntryReader
{
    private sealed record Card(string Id, string Label, string ClassId, string Open, string Remove);
    private static readonly Card? Profile = Load();
    internal static string? Product => Profile?.Id;

    private static Card? Load()
    {
        try
        {
            using var source = typeof(ShellEntryReader).Assembly.GetManifestResourceStream("BTM.Shell.card");
            if (source == null || source.Length > 2048) return null;
            var card = JsonSerializer.Deserialize<Card>(source, new JsonSerializerOptions
            {
                RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false
            });
            return card != null && Guid.TryParseExact(card.ClassId, "B", out var id) &&
                id.ToString("B").Equals(card.ClassId, StringComparison.OrdinalIgnoreCase) && id != Guid.Empty &&
                !string.IsNullOrWhiteSpace(card.Id) && !string.IsNullOrWhiteSpace(card.Label) &&
                card.Open.Length == 64 && card.Remove.Length == 64 && card.Open != card.Remove ? card : null;
        }
        catch (JsonException) { return null; }
    }

    private static string Text(RegistryKey key)
    {
        if (key.GetValueKind("") != RegistryValueKind.String ||
            key.GetValue("", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string text ||
            text.Length is 0 or > 4096 || text.Contains('\0')) throw new InvalidDataException();
        return text;
    }

    private static bool Matches(RegistryKey basis, string path, Card card)
    {
        string Read(string suffix)
        {
            using var key = basis.OpenSubKey(path + suffix) ?? throw new InvalidDataException();
            return Text(key);
        }
        string Digest(string suffix) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Read(suffix))));
        return Read("") == card.Label && Read(@"\Shell") == "Open" && Read(@"\Shell\Delete") == "删除" &&
            Digest(@"\Shell\Open\Command") == card.Open && Digest(@"\Shell\Delete\Command") == card.Remove;
    }

    private static ShellEntry Sample(Card card)
    {
        const string mount = @"Software\Microsoft\Windows\CurrentVersion\Explorer\MyComputer\NameSpace\";
        const string classes = @"Software\Classes\";
        string cls = @"CLSID\" + card.ClassId;
        using var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
        using var item = user.OpenSubKey(mount + card.ClassId);
        using var overlay = user.OpenSubKey(classes + cls);
        if (item == null || overlay != null) return new(item != null, false, overlay != null, false, false);
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var merged = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry64);
        return new(true, Text(item) == card.Label, false, Matches(machine, classes + cls, card), Matches(merged, cls, card));
    }

    private static EntryReading Inspect(string id)
    {
        if (!Environment.Is64BitOperatingSystem || Profile is not { } card || card.Id != id)
            return EntryReading.Unconfirmed;
        try { return ShellEntry.Compare(Sample(card), Sample(card)); }
        catch (Exception e) when (e is not OutOfMemoryException) { return EntryReading.Unconfirmed; }
    }

    internal static int Report(string id)
    {
        var state = Inspect(id);
        Console.WriteLine(JsonSerializer.Serialize(new { State = state.ToString(), VisibilityVerified = false,
            ActionAuthorized = false }));
        return state == EntryReading.Unconfirmed ? 1 : 0;
    }

    internal static void Show(Form owner, string id)
    {
        if (Profile is not { } card || card.Id != id) return;
        string message = Inspect(id) switch
        {
            EntryReading.Registered => "已登记。打开和删除两项的登记值与适配记录相符。\n尚未验证删除效果和恢复方式。",
            EntryReading.NotObserved => "本次未读到此用户的对应登记，不能排除其他入口。",
            _ => "未能核实。登记可能已变化，或读取受限。"
        };
        MessageBox.Show(owner, $"此电脑 · {card.Label}\n\n{message}\n\n这是 Windows 内容入口，不代表新增磁盘。核对当前用户挂载及关联的 64 位登记值，不判断实际显示、后台运行或安装状态。未打开或删除入口。",
            "系统附加入口", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
