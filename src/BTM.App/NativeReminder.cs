using BTM.Core;
using System.Diagnostics;
using System.Security.Cryptography;

namespace BTM.App;

internal static partial class NativePreference
{
    private sealed record ReminderCard(string Product, string Root, string Version, string EvidenceVersion,
        string Digest, string Config, string Section, string Key, string Route);

    internal static bool HasReminder(OfflineProfile profile) => Profile?.Reminder?.Product == profile.Id;

    // Separate from process policy: a running service neither permits cleanup nor proves a saved value.
    private static bool? ReadReminder(OfflineProfile profile, ReminderCard card)
    {
        try
        {
            if (!profile.Current || profile.Id != card.Product || profile.Version != card.Version ||
                profile.EvidenceVersion != card.EvidenceVersion || profile.Images[0].Digest != card.Digest ||
                !card.Config.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)) return null;
            var stamp = profile.Images[0];
            using var image = OpenLocal(card.Root, stamp.File, 1 << 30);
            if (Convert.ToHexString(SHA256.HashData(image)) != card.Digest ||
                FileVersionInfo.GetVersionInfo(image.Name).FileVersion != card.Version ||
                !WindowsApi.SignedBy(image.Name, stamp.Signer)) return null;
            string home = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            using var config = OpenLocal(home, card.Config, SavedReminder.MaxBytes);
            byte[] bytes = new byte[checked((int)config.Length)];
            try
            {
                config.ReadExactly(bytes);
                return SavedReminder.Decode(bytes, card.Section, card.Key);
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    internal static string ReminderText(OfflineProfile profile)
    {
        if (Profile?.Reminder is not { } card || card.Product != profile.Id) return "无对应的提醒设置记录。";
        string value = ReadReminder(profile, card) switch
        {
            true => "开启（保存值 1）",
            false => "保存值 0，可能已关闭，请在原应用核对",
            null => "未知，请在原应用核对"
        };
        return $"接收营销优惠提醒 · {value}\n\n" +
            $"原应用路径（适配版本 {card.EvidenceVersion}）：\n{card.Route}\n\n" +
            "如需调整，请先记下原状态，只改营销项并确定。恢复时选回原状态，确定后重新打开设置核对。\n\n" +
            "见微只读取本机保存值，不代表实际推送，也不判断预约和推荐提醒。";
    }
}
