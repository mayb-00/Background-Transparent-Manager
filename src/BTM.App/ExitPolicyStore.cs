using BTM.Core;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace BTM.App;

// One exclusive UI owner per binding; this is not a cross-process compare-and-swap.
internal sealed class ExitPolicyStore(string binding)
{
    private const string Key = @"Software\BTM\ExitPolicies";
    private const int NotFound = 2;
    private readonly Lock gate = new();
    private readonly ExitChoice initial = ExitChoice.Read(null, binding);
    private bool observedValue;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegOpenKeyExW(nint hive, string path, uint options, uint access, out SafeRegistryHandle key);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegQueryValueExW(SafeRegistryHandle key, string name, nint reserved, out uint kind,
        [Out] byte[] data, ref uint bytes);

    internal ExitChoice Read()
    {
        lock (gate) return ReadCurrent();
    }

    private ExitChoice ReadCurrent()
    {
        // HKCU, KEY_QUERY_VALUE. Only initial absence represents the default Off generation.
        int opened = RegOpenKeyExW(unchecked((int)0x80000001), Key, 0, 1, out var handle);
        using var key = handle;
        if (opened == NotFound && !observedValue) return initial;
        if (opened != 0) throw new Win32Exception(opened);

        // Query the stored bytes directly so a missing terminator cannot be repaired on read.
        var raw = new byte[512];
        uint size = (uint)raw.Length;
        int status = RegQueryValueExW(key, initial.Binding, 0, out var kind, raw, ref size);
        if (status == NotFound && !observedValue) return initial;
        if (status != 0) throw new Win32Exception(status);
        observedValue = true;
        if (kind != (uint)RegistryValueKind.String || size < 4 || size > raw.Length || size % 2 != 0 ||
            raw[size - 2] != 0 || raw[size - 1] != 0) throw new InvalidDataException();
        var text = Encoding.Unicode.GetString(raw, 0, (int)size - 2);
        if (text.Contains('\0')) throw new InvalidDataException();
        return ExitChoice.Read(text, initial.Binding);
    }

    internal ExitChoice Change(ExitChoice expected, ExitMode next, bool confirmed)
    {
        lock (gate)
        {
            var current = ReadCurrent();
            if (current != expected) throw new InvalidOperationException("退出策略已变化，请重新读取。");
            var updated = current.Change(next, confirmed);
            using var key = Registry.CurrentUser.CreateSubKey(Key);
            key.SetValue(initial.Binding, updated.Encode(), RegistryValueKind.String);
            observedValue = true;
            var stored = ReadCurrent();
            if (stored != updated) throw new IOException("退出策略写入后核验失败。");
            return stored;
        }
    }
}
