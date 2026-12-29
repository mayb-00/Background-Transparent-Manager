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
        using var item = OpenOptional(RegistryHive.CurrentUser, RegistryView.Registry64, mount + card.ClassId);
        using var overlay = OpenOptional(RegistryHive.CurrentUser, RegistryView.Registry64, classes + cls);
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

    [System.Runtime.InteropServices.DllImport("advapi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegOpenKeyExW(nint root, string path,
        int options, int access, out Microsoft.Win32.SafeHandles.SafeRegistryHandle result);

    private static RegistryKey? OpenOptional(RegistryHive hive, RegistryView view, string path)
    {
        // Use the predefined pseudo-handle; RegistryKey.Handle can reopen the root with write access.
        int error = RegOpenKeyExW((nint)(int)hive, path, 0, 0x20019 | (int)view, out var handle);
        if (error == 0)
        {
            try { return RegistryKey.FromHandle(handle, view); }
            catch { handle.Dispose(); throw; }
        }
        handle.Dispose();
        if (error == 2) return null; // ERROR_FILE_NOT_FOUND only
        throw new IOException();
    }

    private static MountReading Scope(string id, EntryReading? expected = null)
    {
        if (!Environment.Is64BitOperatingSystem || Profile is not { } card || card.Id != id)
            return MountReading.Unconfirmed;
        try
        {
            const string classes = @"Software\Classes\";
            string cls = @"CLSID\" + card.ClassId;
            string path = @"Software\Microsoft\Windows\CurrentVersion\Explorer\MyComputer\NameSpace\" + card.ClassId;
            (bool Present, bool Simple, bool Machine, bool Overlay) View(RegistryView view)
            {
                using var mount = OpenOptional(RegistryHive.CurrentUser, view, path);
                using var duplicate = OpenOptional(RegistryHive.LocalMachine, view, path);
                using var overlay = OpenOptional(RegistryHive.CurrentUser, view, classes + cls);
                return (mount != null, mount is { ValueCount: 1, SubKeyCount: 0 } && Text(mount) == card.Label,
                    duplicate != null, overlay != null);
            }
            MountReview Probe()
            {
                var x = View(RegistryView.Registry64);
                var y = View(RegistryView.Registry32);
                using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var merged = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry64);
                return new(x.Present, y.Present, x.Simple, y.Simple, x.Machine, y.Machine, x.Overlay || y.Overlay,
                    Matches(machine, classes + cls, card) && Matches(merged, cls, card));
            }
            var scope = MountReview.Read(Probe(), Probe());
            return expected switch
            {
                null => scope,
                EntryReading.Registered when scope == MountReading.Matching => scope,
                EntryReading.NotObserved when scope == MountReading.Missing => scope,
                _ => MountReading.Unconfirmed
            };
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return MountReading.Unconfirmed; }
    }

    internal static int Report(string id)
    {
        var state = Inspect(id);
        Console.WriteLine(JsonSerializer.Serialize(new { State = state.ToString(), MountScope = Scope(id, state).ToString(), VisibilityVerified = false,
            ActionAuthorized = false }));
        return state == EntryReading.Unconfirmed ? 1 : 0;
    }

    internal static void Show(Form owner, string id)
    {
        if (Profile is not { } card || card.Id != id) return;
        var state = Inspect(id);
        string message = state switch
        {
            EntryReading.Registered => "已登记。打开和删除两项的登记值与适配记录相符。\n尚未验证删除效果和恢复方式。",
            EntryReading.NotObserved => "本次未读到此用户的对应登记，不能排除其他入口。",
            _ => "未能核实。登记可能已变化，或读取受限。"
        };
        var previous = Scope(id, state);
        string detail = previous switch
        {
            MountReading.Matching => "两种注册表视图均符合单项登记特征，未见对应的机器级挂载。",
            MountReading.Missing => "两种视图均未读到对应挂载，关联类仍匹配。",
            _ => "登记范围未确认，可能存在额外信息、冲突或读取限制。"
        };
        using var dialog = new Form { Text = "系统附加入口", StartPosition = FormStartPosition.CenterParent,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false, Padding = new Padding(16) };
        var layout = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        dialog.Controls.Add(layout);
        layout.Controls.Add(new Label { AutoSize = true, UseMnemonic = false,
            Text = $"此电脑 · {card.Label}（Windows 内容入口，不代表新增磁盘）\n\n打开窗口时：{message}\n{detail}\n\n仅复查登记，不打开或删除入口，命令仅核对 64 位。\n不判断实际显示、来源或恢复效果。" });
        var update = new Label { AutoSize = true, Text = "可在本窗口对比相邻两次登记范围。" };
        var again = new Button { AutoSize = true, Text = "复查登记变化" };
        layout.Controls.Add(update);
        layout.Controls.Add(again);
        again.Click += (_, _) =>
        {
            var latest = Scope(id);
            update.Text = MountReview.Compare(previous, latest) switch
            {
                MountChange.StillMatches => "两次均符合单项登记特征。",
                MountChange.StillMissing => "两次均未读到对应挂载。",
                MountChange.NowMissing => "本次未读到原挂载，不代表已永久移除。",
                MountChange.MatchesAgain => "再次读到匹配登记，不能区分恢复还是重新创建。",
                _ => "至少一次范围未确认，无法对比。"
            };
            previous = latest;
        };
        dialog.ShowDialog(owner);
    }
}
