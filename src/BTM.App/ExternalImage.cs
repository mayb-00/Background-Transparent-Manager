using BTM.Core;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;

namespace BTM.App;

internal static class ExternalImage
{
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessImage
    {
        internal nint Pid;
        internal ushort Length, Capacity;
        internal nint Buffer;
    }
    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int kind, ref ProcessImage info, int size, out int returned);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder result, uint size, uint flags);

    // SystemProcessIdInformation is an optional inventory source, never an action handle.
    private static string? Read(int pid)
    {
        const ushort capacity = 65534;
        nint buffer = Marshal.AllocHGlobal(capacity);
        try
        {
            var image = new ProcessImage { Pid = pid, Capacity = capacity, Buffer = buffer };
            if (NtQuerySystemInformation(88, ref image, Marshal.SizeOf<ProcessImage>(), out _) != 0 ||
                image.Pid != pid || image.Buffer != buffer || image.Length == 0 || image.Length > capacity || image.Length % 2 != 0)
                return null;
            return Marshal.PtrToStringUni(buffer, image.Length / 2);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static DateTime? Created(object connection, int pid, string leaf)
    {
        dynamic services = connection;
        foreach (dynamic item in services.ExecQuery($"SELECT Name, CreationDate FROM Win32_Process WHERE ProcessId={pid}"))
        {
            string name = item.Properties_.Item("Name").Value;
            string value = item.Properties_.Item("CreationDate").Value;
            if (!leaf.Equals(name, StringComparison.OrdinalIgnoreCase) || value.Length != 25 || value[21] is not ('+' or '-')) return null;
            var time = DateTime.ParseExact(value[..21], "yyyyMMddHHmmss.ffffff", System.Globalization.CultureInfo.InvariantCulture);
            int minutes = int.Parse(value[21..], System.Globalization.CultureInfo.InvariantCulture);
            return new DateTimeOffset(time, TimeSpan.FromMinutes(minutes)).UtcDateTime;
        }
        return null;
    }

    internal static bool Outside(int pid, string leaf, string entry, DateTime scanUtc)
    {
        try
        {
            dynamic locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!)!;
            object services = locator.ConnectServer(".", @"root\cimv2");
            var before = Created(services, pid, leaf);
            var first = Read(pid);
            if (first == null) return false;
            using var file = File.OpenRead(entry);
            var path = new StringBuilder(32768);
            uint length = GetFinalPathNameByHandleW(file.SafeFileHandle, path, (uint)path.Capacity, 2);
            return length > 0 && length < path.Capacity && ImageBoundary.OtherVolume(path.ToString(), first, Read(pid), leaf) &&
                ImageBoundary.StableInstance(scanUtc, before, Created(services, pid, leaf));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return false; }
    }
}
