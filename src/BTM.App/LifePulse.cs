using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using BTM.Core;

namespace BTM.App;

[SupportedOSPlatform("windows")]
internal sealed class LifePulse
{
    // Name matches are observations only, never proof of ownership or authority to act.
    internal Dictionary<string, string[]?> Sample(OfflineProfile[] profiles)
    {
        var result = profiles.ToDictionary(p => p.Id, _ => (string[]?)null);
        var hits = profiles.ToDictionary(p => p.Id, _ => new List<string>());
        var uncertain = new HashSet<string>();
        var names = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in profiles)
        {
            if (profile.Images.Length == 0) uncertain.Add(profile.Id);
            foreach (var image in profile.Images)
            {
                string name = Path.GetFileNameWithoutExtension(image.File);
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
                    foreach (string id in ids) hits[id].Add(identity);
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

    private delegate bool Visitor(nint window, nint data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Visitor visitor, nint data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int pid);
}
