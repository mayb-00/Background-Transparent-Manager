using System.Diagnostics;
using System.Runtime.Versioning;

namespace BTM.App;

// Short-lived name prefilter only. Never open modules, record metadata or issue
// actions for unrelated processes. The visitor must not retain Process objects.
[SupportedOSPlatform("windows")]
internal static class ProcessBatch
{
    internal static void Visit(IEnumerable<string> files, Action<Process> visit)
    {
        var names = files.Select(f => Path.GetFileNameWithoutExtension(f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (names.Count == 0) return;
        var snapshot = Process.GetProcesses();
        try
        {
            foreach (var process in snapshot)
                if (names.Contains(process.ProcessName)) visit(process);
        }
        finally { foreach (var process in snapshot) process.Dispose(); }
    }
}
