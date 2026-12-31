using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace BTM.App;

internal static class LifeRunCheck
{
    private const string CurrentVersion = @"Software\Microsoft\Windows\CurrentVersion\";
    private const string Run = CurrentVersion + "Run";
    private const string Approved = CurrentVersion + @"Explorer\StartupApproved\";
    private const string Name = "BiliBiliPC";
    private const int QueryValue = 0x0001, View64 = 0x0100, View32 = 0x0200;
    private const int FileNotFound = 2, PathNotFound = 3;
    private const uint RegSz = 1;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegOpenKeyExW(nint hive, string subKey, int options, int access,
        out SafeRegistryHandle key);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegQueryValueExW(SafeRegistryHandle key, string name, nint reserved,
        out uint type, [Out] byte[]? data, ref uint size);

    internal static void Verify(string path, bool enabled)
    {
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path) ||
            path.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '%' or '"'))
            throw new InvalidDataException("启动路径无效。");

        byte[]? expected = enabled ? new UnicodeEncoding(false, false, true).GetBytes(path + '\0') : null;
        CheckView(Environment.Is64BitOperatingSystem ? View64 : 0, expected);
        if (Environment.Is64BitOperatingSystem) CheckView(View32, expected);
    }

    private static void CheckView(int view, byte[]? expected)
    {
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            Check(hive, Approved + "Run", view, null);
            Check(hive, Approved + "Run32", view, null);
            Check(hive, Run, view, hive == RegistryHive.CurrentUser ? expected : null);
        }
    }

    // A null expectation requires absence, even for a zero-length or unknown value type.
    private static void Check(RegistryHive hive, string subKey, int view, byte[]? expected)
    {
        int status = RegOpenKeyExW((nint)(int)hive, subKey, 0, QueryValue | view, out var key);
        using (key)
        {
            if (expected == null && status is FileNotFound or PathNotFound) return;
            if (status != 0) throw new Win32Exception(status);

            // Bound the single raw read by the exact expected size. ERROR_MORE_DATA fails closed.
            byte[]? data = expected == null ? null : new byte[expected.Length];
            uint size = (uint)(data?.Length ?? 0);
            status = RegQueryValueExW(key, Name, 0, out uint type, data, ref size);
            if (expected == null && status == FileNotFound) return;
            if (status != 0) throw new Win32Exception(status);
            if (expected == null || type != RegSz || size != expected.Length ||
                !data.AsSpan().SequenceEqual(expected))
                throw new InvalidDataException("BiliBiliPC 启动项或审批状态不符合预期。");
        }
    }
}
