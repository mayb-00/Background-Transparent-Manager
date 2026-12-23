using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BTM.App;

// A creation-time hint only. The caller must separately reject exited/reused instances.
internal static class ObservedParent
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Basic { public nint Exit, Peb, Affinity, Priority, Pid, Parent; }
    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(Microsoft.Win32.SafeHandles.SafeProcessHandle process, int info,
        out Basic basic, int length, out int returned);
    internal static int Read(Process process) => NtQueryInformationProcess(process.SafeHandle, 0, out var b,
        Marshal.SizeOf<Basic>(), out int size) == 0 && size == Marshal.SizeOf<Basic>() && b.Pid == process.Id ? (int)b.Parent : 0;
}
