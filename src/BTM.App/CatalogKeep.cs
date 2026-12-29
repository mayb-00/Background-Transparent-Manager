using BTM.Core;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BTM.App;

internal static class CatalogKeep
{
    private const string Key = @"Software\BTM\CatalogKeep";
    internal const string Lease = @"Local\BTM.OfflineDesk";
    internal static string Binding(OfflineProfile profile) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(profile)));

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegOpenKeyExW(nint hive, string path, uint options, uint access, out SafeRegistryHandle key);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegQueryValueExW(SafeRegistryHandle key, string name, nint reserved, out uint kind,
        [Out] byte[] data, ref uint bytes);

    internal static KeepMark Read(OfflineProfile profile)
    {
        var raw = new byte[512];
        uint size = (uint)raw.Length;
        var binding = Binding(profile);
        // HKCU, REG_SZ only. Never confuse an access error or unsupported value type with absence.
        int opened = RegOpenKeyExW(unchecked((int)0x80000001), Key, 0, 1, out var handle);
        using var key = handle;
        if (opened != 0) return KeepMark.Read(null, binding, opened == 2);
        // RegGetValue may append a missing terminator. Inspect exactly the stored bytes instead.
        int status = RegQueryValueExW(key, profile.Id, 0, out var kind, raw, ref size);
        if (status == 2) return KeepMark.Read(null, binding, true);
        if (status != 0 || kind != 1 || size < 4 || size > raw.Length || size % 2 != 0 ||
            raw[size - 1] != 0 || raw[size - 2] != 0) return KeepMark.Read(null, binding, false);
        var text = Encoding.Unicode.GetString(raw, 0, (int)size - 2);
        return KeepMark.Read(text, binding, !text.Contains('\0'));
    }

    internal static void Toggle(DeskRow row, KeepMark previous)
    {
        using var lease = new Mutex(false, Lease, out bool first);
        if (!first || !row.Current || !previous.Readable || Read(row.Profile) != previous)
            throw new InvalidOperationException();
        var value = previous.Next(Binding(row.Profile));
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue(row.Profile.Id, value, RegistryValueKind.String);
        if (Read(row.Profile).Value != value) throw new IOException();
    }

    internal static void RequireUnchanged(DeskRow row)
    {
        if (!Read(row.Profile).StillUnblocked(row.Protection))
            throw new InvalidOperationException("应用受保护、策略已变化或无法核验。请重新核验。");
    }
}
