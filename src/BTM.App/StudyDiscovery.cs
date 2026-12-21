using BTM.Core;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace BTM.App;

// One explicit, bounded inspection of direct children of the selected main process.
// The OS snapshot is transient. Never retain unrelated names, arguments or window content.
internal static class StudyDiscovery
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Entry
    {
        internal uint Size, Usage, Id;
        internal nuint Heap;
        internal uint Module, Threads, Parent;
        internal int Priority;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] internal string File;
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool Process32FirstW(SafeFileHandle snapshot, ref Entry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool Process32NextW(SafeFileHandle snapshot, ref Entry entry);

    internal static StudyRule Expand(StudyRule card)
    {
        var point = StudyInventory.Read(card);
        var parents = point.Processes.Where(p => p.Role == Role.Main).ToDictionary(p => p.Id);
        if (!point.Complete || parents.Count == 0) throw new InvalidOperationException("需要原主程序仍在运行且身份核验完整。");
        using var snapshot = CreateToolhelp32Snapshot(2, 0);
        var entry = new Entry { Size = (uint)Marshal.SizeOf<Entry>() };
        if (snapshot.IsInvalid || !Process32FirstW(snapshot, ref entry)) throw new IOException();
        var programs = card.Components.ToList();
        do
        {
            if (programs.Count >= 32) break;
            if (!parents.TryGetValue((int)entry.Parent, out var prior)) continue;
            try
            {
                using var parent = Process.GetProcessById(prior.Id);
                using var child = Process.GetProcessById((int)entry.Id);
                _ = parent.SafeHandle;
                _ = child.SafeHandle;
                if (parent.StartTime.ToUniversalTime().Ticks != prior.Created || parent.SessionId != child.SessionId ||
                    StudyInventory.Parent(child) != prior.Id || child.StartTime.ToUniversalTime().Ticks <= prior.Created ||
                    parent.MainModule?.FileName is not string path || child.MainModule?.FileName is not string file) continue;
                var root = StudyInventory.Roots.Select(r => Path.Combine(r, card.Folder)).Single(r =>
                    string.Equals(Path.Combine(r, card.Main), path, StringComparison.OrdinalIgnoreCase));
                if (!file.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                string relative = Path.GetRelativePath(root, file);
                if (programs.Any(c => c.File.Equals(relative, StringComparison.OrdinalIgnoreCase))) continue;
                StudyInventory.CheckPath(file);
                if (!WindowsApi.SignedBy(file, card.Publisher) || child.HasExited || parent.HasExited) continue;
                var candidate = new ProgramRule(relative, Role.Background, "候选子组件（用途待核对）");
                (card with { Components = [.. programs, candidate] }).Validate();
                programs.Add(candidate);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { /* no evidence, no candidate */ }
        } while (Process32NextW(snapshot, ref entry));
        if (programs.Count == card.Components.Length) throw new InvalidOperationException("这次没有发现新的同签名、同安装目录的直接子程序。短时组件可能未被采到。");
        return card with { Components = [.. programs] };
    }
}
