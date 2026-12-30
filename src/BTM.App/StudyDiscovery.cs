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
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool Process32NextW(SafeFileHandle snapshot, ref Entry entry);

    // Wake hint only. No match means keep waiting, not that the application is absent.
    internal static bool WakeHint(HashSet<string> names, CancellationToken stop) => ScanNames(names.Contains, stop);

    internal static string[] ArrivalHints(ArrivalBatch batch, CancellationToken stop)
    {
        var hits = new HashSet<string>();
        ScanNames(name => { batch.Match(name, hits); return false; }, stop);
        return batch.Claim(hits);
    }

    internal static List<(int Id, string File)> MatchingNames(HashSet<string> names, CancellationToken stop)
    {
        var hits = new List<(int, string)>();
        ScanEntries((name, id) =>
        {
            if (names.Contains(name)) hits.Add((checked((int)id), name));
            if (hits.Count > 512) throw new InvalidDataException();
            return false;
        }, stop);
        return hits;
    }

    private static bool ScanNames(Func<string, bool> match, CancellationToken stop) => ScanEntries((name, _) => match(name), stop);

    private static bool ScanEntries(Func<string, uint, bool> match, CancellationToken stop) =>
        ScanEntries((name, id, _) => match(name, id), stop);

    // Veto only. Include direct children of exited but still pinned parents even when
    // the child image path could not be read. No descendant is ever added as a target.
    internal static bool ExitConflict(IEnumerable<int> held, DeskPin[] remaining, OfflineProfile profile, CancellationToken stop)
    {
        var parents = held.Select(i => checked((uint)i)).ToHashSet();
        var expected = remaining.ToDictionary(p => checked((uint)p.Id));
        var names = profile.Images.Select(i => Path.GetFileName(i.File)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        names.Add("app_shell_updater.exe");
        return ScanEntries((name, id, parent) => expected.Remove(id, out var pin)
            ? parent != pin.Parent || !Path.GetFileName(pin.File).Equals(name, StringComparison.OrdinalIgnoreCase)
            : parents.Contains(parent) || names.Contains(name), stop) || expected.Count != 0;
    }

    private static bool ScanEntries(Func<string, uint, uint, bool> match, CancellationToken stop)
    {
        using var snapshot = CreateToolhelp32Snapshot(2, 0);
        var entry = new Entry { Size = (uint)Marshal.SizeOf<Entry>() };
        if (snapshot.IsInvalid || !Process32FirstW(snapshot, ref entry)) throw new IOException();
        do
        {
            stop.ThrowIfCancellationRequested();
            if (match(entry.File, entry.Id, entry.Parent)) return true;
        } while (Process32NextW(snapshot, ref entry));
        if (Marshal.GetLastPInvokeError() != 18) throw new IOException(); // ERROR_NO_MORE_FILES
        return false;
    }

    // Explicit, bounded inventory. No execution or recursive traversal through links.
    internal static ComponentDraft Nearby(StudyRule card, StudyRule[] library, CancellationToken cancel)
    {
        string root = StudyInventory.Locate(card);
        string main = Path.Combine(root, card.Main);
        using var pinned = File.OpenRead(main);
        if (card.Version == "未知" || FileVersionInfo.GetVersionInfo(main).FileVersion != card.Version ||
            !WindowsApi.SignedBy(main, card.Publisher)) throw new InvalidOperationException("请先复核当前版本。");
        var pending = new Queue<(string Folder, int Depth)>();
        pending.Enqueue((root, 0));
        var hints = new Dictionary<string, PurposeHint[]>(StringComparer.OrdinalIgnoreCase);
        ComponentDraft Draft(bool limited) => new(card, library, hints.Keys, limited, hints);
        int dirs = 1, entries = 0, verified = 0;
        bool partial = false;
        var clock = Stopwatch.StartNew();
        while (pending.TryDequeue(out var item))
        {
            try
            {
                StudyInventory.CheckPath(item.Folder);
                foreach (var path in Directory.EnumerateFileSystemEntries(item.Folder))
                {
                    cancel.ThrowIfCancellationRequested();
                    if (++entries > 512 || clock.ElapsedMilliseconds > 4000) return Draft(true);
                    var attr = File.GetAttributes(path);
                    if ((attr & FileAttributes.ReparsePoint) != 0) { partial = true; continue; }
                    if ((attr & FileAttributes.Directory) != 0)
                    {
                        if (item.Depth < 2 && dirs < 24) { pending.Enqueue((path, item.Depth + 1)); dirs++; }
                        else partial = true;
                        continue;
                    }
                    if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    string relative = Path.GetRelativePath(root, path);
                    if (card.Components.Any(c => c.File.Equals(relative, StringComparison.OrdinalIgnoreCase))) continue;
                    if (++verified > 32) return Draft(true);
                    StudyInventory.CheckPath(path);
                    using var file = File.OpenRead(path);
                    if (!WindowsApi.SignedBy(path, card.Publisher)) continue;
                    var info = FileVersionInfo.GetVersionInfo(path);
                    hints[relative] = ComponentContext.Hints(info.OriginalFilename, info.FileDescription);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { partial = true; }
        }
        return Draft(partial);
    }

    internal static void Recheck(StudyRule old, StudyRule next)
    {
        string folder = StudyInventory.Locate(old);
        if (StudyInventory.CheckVersion(old) != old.Version) throw new InvalidDataException();
        var library = StudyLibrary.Load(true).Select(x => x.Rule).ToArray();
        var added = next.Components.Skip(old.Components.Length).ToArray();
        foreach (var component in added)
        {
            string path = Path.Combine(folder, component.File);
            StudyInventory.CheckPath(path);
            using var file = File.OpenRead(path);
            if (!WindowsApi.SignedBy(path, old.Publisher)) throw new InvalidDataException();
        }
        var draft = new ComponentDraft(old, library, added.Select(x => x.File), false);
        if (draft.Partial || draft.Options.Count != added.Length || draft.Options.Any(x => x.Shared))
            throw new InvalidOperationException("候选范围或共享声明已变化，请重新检查。");
    }

    internal static StudyRule Expand(StudyRule card)
    {
        var point = StudyInventory.Read(card);
        var parents = point.Processes.Where(p => p.Role == Role.Main).ToDictionary(p => p.Id);
        if (!point.Complete || parents.Count == 0 || point.Version != card.Version || point.Version == "未知") throw new InvalidOperationException("需要原主程序仍在运行且身份核验完整。");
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
                var candidate = new ProgramRule(relative, Role.Background, $"候选子组件 {programs.Count + 1}（用途待核对）");
                (card with { Components = [.. programs, candidate] }).Validate();
                programs.Add(candidate);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { /* no evidence, no candidate */ }
        } while (Process32NextW(snapshot, ref entry));
        if (programs.Count == card.Components.Length) throw new InvalidOperationException("这次没有发现新的同签名、同安装目录的直接子程序。短时组件可能未被采到。");
        return card with { Components = [.. programs] };
    }
}
