using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using BTM.Core;

namespace BTM.App;

[SupportedOSPlatform("windows")]
internal sealed class LifePulse(IReadOnlyDictionary<string, string?> roots, IReadOnlyDictionary<string, string?> players)
{
    internal HashSet<string> PlayerSeen { get; } = [];
    // Name matches are observations only, never proof of ownership or authority to act.
    internal Dictionary<string, string[]?> Sample(OfflineProfile[] profiles)
    {
        var result = profiles.ToDictionary(p => p.Id, _ => (string[]?)null);
        var hits = profiles.ToDictionary(p => p.Id, _ => new List<string>());
        var uncertain = new HashSet<string>();
        var paths = new Dictionary<string, HashSet<string>>();
        var names = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in profiles)
        {
            if (profile.Images.Length == 0 || !roots.TryGetValue(profile.Id, out var root) || root == null)
            {
                uncertain.Add(profile.Id);
                continue;
            }
            paths.Add(profile.Id, profile.Images.Select(i => Path.Combine(root, i.File)).ToHashSet(StringComparer.OrdinalIgnoreCase));
            if (players.TryGetValue(profile.Id, out var player))
            {
                if (player == null || !Path.GetDirectoryName(Path.GetDirectoryName(player))!.Equals(root, StringComparison.OrdinalIgnoreCase))
                    uncertain.Add(profile.Id);
                else paths[profile.Id].Add(player);
            }
            foreach (var file in paths[profile.Id])
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (!names.TryGetValue(name, out var ids)) names.Add(name, ids = []);
                ids.Add(profile.Id);
            }
        }

        long before = DateTime.UtcNow.Ticks;
        try
        {
            ProcessBatch.Visit(names.Keys.Select(name => name + ".exe"), process =>
            {
                var ids = names[process.ProcessName];
                try
                {
                    long created = process.StartTime.ToUniversalTime().Ticks;
                    // A newer PID generation cannot safely be paired with the snapshot name.
                    if (created > before) { uncertain.UnionWith(ids); return; }
                    string identity = Identity(process.Id, created);
                    string? path = CatalogRuntime.Image(process);
                    if (path == null || process.HasExited) { uncertain.UnionWith(ids); return; }
                    foreach (string id in ids)
                    {
                        if (!paths[id].Contains(path)) continue;
                        if (players.TryGetValue(id, out var player) && StringComparer.OrdinalIgnoreCase.Equals(path, player))
                            PlayerSeen.Add(id);
                        else hits[id].Add(identity);
                    }
                }
                catch (Exception e) when (Unavailable(e)) { uncertain.UnionWith(ids); }
            });
        }
        catch (Exception e) when (Unavailable(e)) { return result; }

        foreach (var (id, matches) in hits)
            if (!uncertain.Contains(id)) result[id] = matches.Order(StringComparer.Ordinal).ToArray();
        return result;
    }

    private static bool Unavailable(Exception e) =>
        e is Win32Exception or InvalidOperationException or ArgumentException or NotSupportedException;

    private static string Identity(int pid, long created) => FormattableString.Invariant($"{pid}:{created}");

    internal static HashSet<int> VisiblePlayerOwners(string id, HashSet<int> candidates)
    {
        var expected = id switch
        {
            "qqlive" => "EVO_WidgetWin_0",
            "iqiyi" => "244BF600-9015-42B0-A566-67F4EF764FB6",
            _ => throw new ArgumentException(nameof(id))
        };
        var owners = new HashSet<int>();
        if (!EnumWindows((h, _) =>
        {
            uint thread = GetWindowThreadProcessId(h, out int pid);
            if (thread != 0 && candidates.Contains(pid) && IsWindowVisible(h) &&
                PreferenceSurface.Class(h) == expected && GetWindowRect(h, out var rect) &&
                rect.Right > rect.Left && rect.Bottom > rect.Top &&
                GetWindowThreadProcessId(h, out int again) == thread && again == pid && IsWindowVisible(h)) owners.Add(pid);
            return true;
        }, 0)) throw new InvalidOperationException();
        return owners;
    }

    internal static int Visible(string[] identities)
    {
        var wanted = identities.ToHashSet(StringComparer.Ordinal);
        var counts = new Dictionary<int, int>();
        foreach (string identity in wanted)
        {
            int colon = identity.IndexOf(':');
            if (colon > 0 && int.TryParse(identity.AsSpan(0, colon), out int pid) && pid > 0)
                counts.TryAdd(pid, 0);
        }
        if (counts.Count == 0) return 0;
        if (!EnumWindows((window, _) =>
        {
            uint thread = GetWindowThreadProcessId(window, out int pid);
            if (thread != 0 && counts.ContainsKey(pid) && IsWindowVisible(window) &&
                GetWindowThreadProcessId(window, out int again) == thread && again == pid)
                counts[pid]++;
            return true;
        }, 0)) return 0;

        // Validate generations after enumeration so recycled PIDs don't inherit counts.
        int total = 0;
        foreach (var (pid, count) in counts)
        {
            if (count == 0) continue;
            try
            {
                using var process = Process.GetProcessById(pid);
                if (wanted.Contains(Identity(pid, process.StartTime.ToUniversalTime().Ticks))) total += count;
            }
            catch (Exception e) when (Unavailable(e)) { }
        }
        return total;
    }

    // Only ask Windows for an exact, generic task-dialog caption. Never collect a
    // URL, file name, or clipboard payload. A match is a reason to preserve, not
    // evidence of the source of the request or of an active transfer.
    internal static bool NewTask(string executable)
    {
        try
        {
            var before = DateTime.UtcNow;
            nint h = 0;
            for (int i = 0; i < 16; i++)
            {
                h = FindWindowExW(0, h, "Chrome_WidgetWin_1", "新建任务");
                if (h == 0) break;
                uint thread = GetWindowThreadProcessId(h, out int pid);
                if (thread == 0 || pid <= 0 || !IsWindowVisible(h)) continue;
                // A positive dialog signal is independent of group completeness. Never
                // use it to turn an unknown group into a successful process sample.
                using var p = Process.GetProcessById(pid);
                if (p.StartTime.ToUniversalTime() <= before && CatalogRuntime.SameOwner(p) &&
                    executable.Equals(CatalogRuntime.Image(p), StringComparison.OrdinalIgnoreCase) &&
                    GetWindowThreadProcessId(h, out int again) == thread && again == pid && IsWindowVisible(h) && !p.HasExited)
                    return true;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        return false;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint FindWindowExW(nint parent, nint after, string type, string caption);

    private delegate bool Visitor(nint window, nint data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Visitor visitor, nint data);
    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { internal int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Bounds rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int pid);
}
