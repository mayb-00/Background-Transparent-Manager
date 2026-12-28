using BTM.Core;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BTM.App;

internal static partial class CatalogRuntime
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CommandLineToArgvW(string commandLine, out int count);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint handle);
    internal static bool MatchesFirstSwitch(string command, string marker, string? second = null)
    {
        if (string.IsNullOrWhiteSpace(command)) return false;
        var argv = CommandLineToArgvW(command, out int count);
        if (argv == 0) return false;
        try { return count >= 2 && Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, IntPtr.Size)) == marker &&
            (second == null || count >= 3 && Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, 2 * IntPtr.Size)) == second); }
        finally { LocalFree(argv); }
    }
    private static bool Marked(int id, string marker, string? second = null)
    {
        dynamic locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!)!;
        dynamic services = locator.ConnectServer(".", @"root\cimv2");
        foreach (dynamic item in services.ExecQuery($"SELECT CommandLine FROM Win32_Process WHERE ProcessId={id}"))
        {
            string command = item.Properties_.Item("CommandLine").Value;
            return MatchesFirstSwitch(command, marker, second);
        }
        return false;
    }

    // A common parent PID alone proves nothing. Retain the live parent and cloud handles across the user's close.
    internal sealed class HomeWitness : IDisposable
    {
        private readonly Process home, cloud;
        private readonly Process? helper;
        private readonly string? folder;
        private readonly long started = Environment.TickCount64;
        internal DeskPin[] Original { get; }
        internal string Id { get; }
        internal bool Document { get; }
        private HomeWitness(DeskRow row, Process parent, Process target, bool document, Process? assistant)
        {
            Document = document;
            helper = assistant;
            home = parent; cloud = target; folder = row.Root; Id = row.Profile.Id; Original = row.Pins.ToArray();
        }
        internal static HomeWitness? Capture(DeskRow row)
        {
            var tree = row.Profile.Tree;
            if (!row.Current || tree?.HomeMarker == null || tree.PeerMarker == null || row.Pins.Count(p => p.Window != 0) != 1) return null;
            var parent = row.Pins.Single(p => p.Window != 0);
            var remaining = row.Pins.Where(p => p.Window == 0).ToArray();
            var subtree = remaining.Where(p => p.Parent != parent.Id || p.File == tree.Root).ToArray();
            var documentRoot = tree.SelectDocument(row.Pins, subtree);
            bool document = documentRoot != null;
            var root = documentRoot ?? tree.SelectPeer(row.Pins, remaining);
            if (root == null) return null;
            Process? h = null, c = null, assistant = null;
            try
            {
                h = Process.GetProcessById(parent.Id); c = Process.GetProcessById(root.Id);
                _ = h.SafeHandle; _ = c.SafeHandle;
                if (h.StartTime.ToUniversalTime().Ticks != parent.Created || c.StartTime.ToUniversalTime().Ticks != root.Created ||
                    !Marked(parent.Id, tree.HomeMarker, document ? tree.DocumentSwitch : tree.HomeSwitch) || !Marked(root.Id, tree.PeerMarker) ||
                    WindowGate.Check(h).ToInt64() != parent.Window || c.HasExited || h.HasExited) return null;
                if (document)
                {
                    var pin = remaining.Single(p => p.Parent == parent.Id && p.File == tree.Worker);
                    assistant = Process.GetProcessById(pin.Id);
                    _ = assistant.SafeHandle;
                    if (assistant.StartTime.ToUniversalTime().Ticks != pin.Created || ObservedParent.Read(assistant) != parent.Id ||
                        assistant.HasExited || h.HasExited || c.HasExited) return null;
                }
                var witness = new HomeWitness(row, h, c, document, assistant);
                h = c = assistant = null;
                return witness;
            }
            catch (Exception e) when (e is not OutOfMemoryException) { return null; }
            finally { h?.Dispose(); c?.Dispose(); assistant?.Dispose(); }
        }
        internal DeskPin? Select(DeskRow row) => row.Current && row.Profile.Id == Id && row.Root == folder &&
            Environment.TickCount64 - started < 3600000 && home.HasExited && (!Document || helper is { HasExited: true }) && !cloud.HasExited
            ? (Document ? row.Profile.Tree?.SelectDocument(Original, row.Pins) : row.Profile.Tree?.SelectPeer(Original, row.Pins)) : null;
        internal Process Target => cloud;
        internal int ParentId => home.Id;
        public void Dispose() { home.Dispose(); cloud.Dispose(); helper?.Dispose(); }
    }
    private static void CheckTree(DeskRow row)
    {
        var root = row.TreeRoot ?? throw new InvalidOperationException();
        dynamic locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!)!;
        dynamic services = locator.ConnectServer(".", @"root\cimv2");
        string ids = string.Join(" OR ", row.Pins.Select(p => $"ProcessId={p.Id}"));
        string parents = string.Join(" OR ", row.Pins.Select(p => $"ParentProcessId={p.Id}"));
        if (row.Witness is { Document: true } proof)
        {
            int directCount = 0;
            foreach (dynamic direct in services.ExecQuery($"SELECT ProcessId FROM Win32_Process WHERE ParentProcessId={proof.ParentId}"))
            {
                if (Convert.ToInt32(direct.Properties_.Item("ProcessId").Value) != root.Id) throw new InvalidOperationException();
                directCount++;
            }
            if (directCount != 1) throw new InvalidOperationException();
        }
        if (services.ExecQuery("SELECT ProcessId FROM Win32_Service WHERE " + ids).Count != 0)
            throw new InvalidOperationException();
        var children = new HashSet<int>();
        foreach (dynamic child in services.ExecQuery("SELECT ProcessId,ParentProcessId FROM Win32_Process WHERE " + parents))
        {
            int id = Convert.ToInt32(child.Properties_.Item("ProcessId").Value);
            int parent = Convert.ToInt32(child.Properties_.Item("ParentProcessId").Value);
            if (!row.Pins.Any(p => p.Id == id && p.Parent == parent) || !children.Add(id)) throw new InvalidOperationException();
        }
        if (children.Count != row.Pins.Length - (row.Witness is { Document: false } ? 2 : 1)) throw new InvalidOperationException();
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
            AudioActivity.RequireNoActiveAudio(row);
            var live = Refresh(row) with { Witness = row.Witness };
            CheckTree(live);
            if (held.Values.Any(p => p.HasExited) || approval.ConsumeTree(live.Pins, row.Witness?.Original, row.Witness?.Document == true) != root) throw new InvalidOperationException();
            var target = row.Witness?.Target ?? held[root.Id];
            target.Kill(false);
            await target.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
        }
        finally { foreach (var process in held.Values) process.Dispose(); }
    }
}
