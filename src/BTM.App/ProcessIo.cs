using BTM.Core;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace BTM.App;

internal static class ProcessIo
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Counters
    {
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
    }
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool GetProcessIoCounters(SafeProcessHandle process, out Counters counters);

    // Reuse the handle already held for identity validation. No paths, handles to files or network endpoints.
    internal static IoTotals? Read(SafeProcessHandle process) => GetProcessIoCounters(process, out var value)
        ? new IoTotals(value.ReadBytes, value.WriteBytes) : null;
}
