using BTM.Core;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BTM.App;

internal static partial class CatalogRuntime
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CommandLineToArgvW(string commandLine, out int count);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint handle);
    internal static bool MatchesFirstSwitch(string command, string marker)
    {
        if (string.IsNullOrWhiteSpace(command)) return false;
        var argv = CommandLineToArgvW(command, out int count);
        if (argv == 0) return false;
        try { return count >= 2 && Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, IntPtr.Size)) == marker; }
        finally { LocalFree(argv); }
    }
    private static bool Marked(int id, string marker)
    {
        dynamic locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!)!;
        dynamic services = locator.ConnectServer(".", @"root\cimv2");
        foreach (dynamic item in services.ExecQuery($"SELECT CommandLine FROM Win32_Process WHERE ProcessId={id}"))
        {
            string command = item.Properties_.Item("CommandLine").Value;
            return MatchesFirstSwitch(command, marker);
        }
        return false;
    }

    // A common parent PID alone proves nothing. Retain the live parent and cloud handles across the user's close.
    internal sealed class HomeWitness : IDisposable
    {
        private readonly Process home, cloud;
        private readonly string? folder;
        private readonly long started = Environment.TickCount64;
        internal DeskPin[] Original { get; }
        internal string Id { get; }
        private HomeWitness(DeskRow row, Process parent, Process target)
        {
            home = parent; cloud = target; folder = row.Root; Id = row.Profile.Id; Original = row.Pins.ToArray();
        }
        internal static HomeWitness? Capture(DeskRow row)
        {
            var tree = row.Profile.Tree;
            if (!row.Current || tree?.HomeMarker == null || tree.PeerMarker == null ||
                tree.SelectPeer(row.Pins, row.Pins.Where(p => p.Window == 0).ToArray()) is not { } root) return null;
            var parent = row.Pins.Single(p => p.Window != 0);
            Process? h = null, c = null;
            try
            {
                h = Process.GetProcessById(parent.Id); c = Process.GetProcessById(root.Id);
                _ = h.SafeHandle; _ = c.SafeHandle;
                if (h.StartTime.ToUniversalTime().Ticks != parent.Created || c.StartTime.ToUniversalTime().Ticks != root.Created ||
                    !Marked(parent.Id, tree.HomeMarker) || !Marked(root.Id, tree.PeerMarker) ||
                    WindowGate.Check(h).ToInt64() != parent.Window || c.HasExited || h.HasExited) return null;
                var witness = new HomeWitness(row, h, c);
                h = c = null;
                return witness;
            }
            catch (Exception e) when (e is not OutOfMemoryException) { return null; }
            finally { h?.Dispose(); c?.Dispose(); }
        }
        internal DeskPin? Select(DeskRow row) => row.Current && row.Profile.Id == Id && row.Root == folder &&
            Environment.TickCount64 - started < 3600000 && home.HasExited && !cloud.HasExited
            ? row.Profile.Tree?.SelectPeer(Original, row.Pins) : null;
        internal Process Target => cloud;
        public void Dispose() { home.Dispose(); cloud.Dispose(); }
    }
    private static void CheckTree(DeskRow row)
    {
        var root = row.TreeRoot ?? throw new InvalidOperationException();
        dynamic locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!)!;
        dynamic services = locator.ConnectServer(".", @"root\cimv2");
        string ids = string.Join(" OR ", row.Pins.Select(p => $"ProcessId={p.Id}"));
        string parents = string.Join(" OR ", row.Pins.Select(p => $"ParentProcessId={p.Id}"));
        if (services.ExecQuery("SELECT ProcessId FROM Win32_Service WHERE " + ids).Count != 0)
            throw new InvalidOperationException();
        var children = new HashSet<int>();
        foreach (dynamic child in services.ExecQuery("SELECT ProcessId,ParentProcessId FROM Win32_Process WHERE " + parents))
        {
            int id = Convert.ToInt32(child.Properties_.Item("ProcessId").Value);
            int parent = Convert.ToInt32(child.Properties_.Item("ParentProcessId").Value);
            if (!row.Pins.Any(p => p.Id == id && p.Parent == parent) || !children.Add(id)) throw new InvalidOperationException();
        }
        if (children.Count != row.Pins.Length - (row.Witness == null ? 1 : 2)) throw new InvalidOperationException();
        var tree = row.Profile.Tree!;
        if (!Marked(root.Id, row.Witness == null ? tree.Marker : tree.PeerMarker!) ||
            row.Pins.Any(p => !HasOnlyExpectedWindows(p.Id, 0))) throw new InvalidOperationException();
    }

    private static async Task FinishTreeRoot(DeskRow row, DeskApproval approval)
    {
        var root = row.TreeRoot ?? throw new InvalidOperationException();
        if (StudyLibrary.Load(true).Any(pair => pair.Rule.Components.Any(c => row.Pins.Any(p =>
            Path.GetFileName(c.File).Equals(Path.GetFileName(p.File), Eq))))) throw new InvalidOperationException();
        var held = new Dictionary<int, Process>();
        try
        {
            foreach (var pin in row.Pins)
            {
                var p = Process.GetProcessById(pin.Id);
                held.Add(pin.Id, p);
                _ = p.SafeHandle;
                if (p.StartTime.ToUniversalTime().Ticks != pin.Created) throw new InvalidOperationException();
            }
            using var file = File.OpenRead(Path.Combine(row.Root!, root.File));
            CheckTree(row);
            await Task.Delay(2500);
            var live = Refresh(row) with { Witness = row.Witness };
            CheckTree(live);
            if (held.Values.Any(p => p.HasExited) || approval.ConsumeTree(live.Pins, row.Witness?.Original) != root) throw new InvalidOperationException();
            var target = row.Witness?.Target ?? held[root.Id];
            target.Kill(false);
            await target.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
        }
        finally { foreach (var process in held.Values) process.Dispose(); }
    }
}
