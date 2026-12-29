using BTM.Core;
using System.Diagnostics;

namespace BTM.App;

internal static partial class CatalogRuntime
{
    // Read-only: never request STOP or infer service state from a user process list.
    private static bool ServiceInactive(string root, OfflineProfile profile)
    {
        if (profile.Service is not { } service) return true;
        var image = profile.Images.Single(i => i.File == service.Image);
        Verify(root, image);
        dynamic locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!)!;
        dynamic wmi = locator.ConnectServer(".", @"root\cimv2");
        int matches = 0;
        foreach (dynamic row in wmi.ExecQuery($"SELECT PathName,ServiceType,State,ProcessId FROM Win32_Service WHERE Name='{service.Name}'"))
        {
            string path = row.Properties_.Item("PathName").Value;
            string type = row.Properties_.Item("ServiceType").Value;
            string state = row.Properties_.Item("State").Value;
            object pid = row.Properties_.Item("ProcessId").Value;
            if (pid is not (int or uint) || !ServiceBoundary.Inactive(type == "Own Process", path == "\"" + Path.Combine(root, image.File) + "\"", state, Convert.ToInt32(pid))) return false;
            matches++;
        }
        return matches == 1;
    }

    private static async Task FinishParent(DeskRow row, DeskApproval approval)
    {
        var selected = row.Profile.Pair?.Select(row.Profile, row.Pins) ?? throw new InvalidOperationException();
        var children = new List<Process>();
        var files = new List<FileStream>();
        try
        {
            foreach (var pin in row.Pins)
            {
                var path = Path.Combine(row.Root!, pin.File);
                files.Add(File.OpenRead(path));
                var process = Process.GetProcessById(pin.Id);
                children.Add(process);
                _ = process.SafeHandle;
                if (StudyLibrary.Load(true).Any(pair => pair.Rule.Components.Any(c => Path.GetFileName(c.File).Equals(Path.GetFileName(path), Eq))))
                    throw new InvalidOperationException();
            }
            bool Exact()
            {
                dynamic locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!)!;
                dynamic wmi = locator.ConnectServer(".", @"root\cimv2");
                string ids = string.Join(" OR ", row.Pins.Select(p => $"ProcessId={p.Id}"));
                if (wmi.ExecQuery("SELECT ProcessId FROM Win32_Service WHERE " + ids).Count != 0) return false;
                int count = 0;
                string parents = string.Join(" OR ", row.Pins.Select(p => $"ParentProcessId={p.Id}"));
                foreach (dynamic item in wmi.ExecQuery("SELECT ProcessId,ParentProcessId FROM Win32_Process WHERE " + parents))
                {
                    int id = Convert.ToInt32(item.Properties_.Item("ProcessId").Value);
                    if (id != row.Pins.Single(p => p.Parent == selected.Id).Id || Convert.ToInt32(item.Properties_.Item("ParentProcessId").Value) != selected.Id) return false;
                    count++;
                }
                return count == 1 && row.Pins.All(pin => HasOnlyExpectedWindows(pin.Id, 0) &&
                    Pin(children.Single(p => p.Id == pin.Id), Path.Combine(row.Root!, pin.File), row.Profile.Images.Single(i => i.File == pin.File), true) == pin);
            }
            var target = children.Single(p => p.Id == selected.Id);
            AudioActivity.RequireNoActiveAudio(row);
            if (!Exact() || approval.ConsumeParent(Refresh(row).Pins, Exact) != selected) throw new InvalidOperationException();
            target.Kill(false);
            await target.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
        }
        finally
        {
            foreach (var p in children) p.Dispose();
            foreach (var f in files) f.Dispose();
        }
    }

    internal static async Task<UseStep> Watch(DeskRow row, IProgress<UseStep> progress, CancellationToken token, Launcher? launcher = null)
    {
        if (!row.Current || row.Root == null) return UseStep.Retain;
        var watch = new UseWatch(row.Profile, row.Pins);
        long start = Environment.TickCount64;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var next = Inspect(row.Profile);
            launcher?.Observe(next);
            token.ThrowIfCancellationRequested();
            var step = watch.FollowUser(Environment.TickCount64 - start, next.Current && next.Root == row.Root ? next.Pins : null);
            progress.Report(step);
            if (step is not (UseStep.Watching or UseStep.CheckTray or UseStep.Settling)) return step;
            await Task.Delay(step == UseStep.Settling ? 5100 : 2200, token);
        }
    }
}
