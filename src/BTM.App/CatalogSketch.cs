using BTM.Core;
using System.Diagnostics;
using System.Text.Json;
using System.Windows.Automation;

namespace BTM.App;

internal static partial class CatalogDiscovery
{
    internal static int Sketch(string id)
    {
        using var output = new StreamWriter(Console.OpenStandardOutput());
        using var stop = new CancellationTokenSource();
        var clock = Stopwatch.StartNew();
        var token = stop.Token;
        string stage = "identity";
        SketchReport ReadSketch()
        {
            var profile = CatalogRuntime.Load().Profiles.Single(p => p.Id == id);
            var row = CatalogRuntime.Inspect(profile);
            var h = GetForegroundWindow();
            var thread = GetWindowThreadProcessId(h, out var owner);
            if (!row.Current || h == 0 || thread == 0 || !row.Pins.Any(p => p.Id == owner))
                return new("not-target", "check-focus");
            void CheckFocus()
            {
                token.ThrowIfCancellationRequested();
                if (GetForegroundWindow() != h || GetWindowThreadProcessId(h, out var pid) != thread || pid != owner)
                    throw new InvalidDataException();
            }
            Volatile.Write(ref stage, "root");
            CheckFocus();
            var root = AutomationElement.FromHandle(h);
            var original = root.GetRuntimeId();
            var bounds = root.Current.BoundingRectangle;
            if (root.Current.ProcessId != owner || bounds.IsEmpty || root.Current.IsPassword || root.Current.IsOffscreen ||
                root.Current.ControlType == ControlType.Edit || root.Current.ControlType == ControlType.Document)
                throw new InvalidDataException();
            var walker = TreeWalker.RawViewWalker;
            SketchRole Classify(AutomationElement element)
            {
                CheckFocus();
                var node = element.Current;
                if (node.ProcessId != owner || node.IsPassword || node.IsOffscreen) return SketchRole.Boundary;
                var type = node.ControlType;
                if (type == ControlType.Pane || type == ControlType.Group || type == ControlType.ToolBar || type == ControlType.Menu)
                    return SketchRole.Container;
                if (type == ControlType.Button) return SketchRole.Button;
                if (type == ControlType.MenuItem) return SketchRole.MenuItem;
                return SketchRole.Other;
            }
            SurfaceSketch Sample() => SurfaceSketch.Read(root,
                parent => { CheckFocus(); return walker.GetFirstChild(parent); },
                child => { CheckFocus(); return walker.GetNextSibling(child); }, Classify, token);
            Volatile.Write(ref stage, "first");
            var a = Sample();
            CheckFocus();
            Volatile.Write(ref stage, "second");
            var b = Sample();
            CheckFocus();
            Volatile.Write(ref stage, "recheck");
            var current = CatalogRuntime.Refresh(row);
            CheckFocus();
            var again = AutomationElement.FromHandle(h);
            if (!row.Pins.OrderBy(p => p.Id).SequenceEqual(current.Pins.OrderBy(p => p.Id)) ||
                again.Current.ProcessId != owner || !original.SequenceEqual(again.GetRuntimeId()) ||
                !bounds.Equals(again.Current.BoundingRectangle)) throw new InvalidDataException();
            CheckFocus();
            return SurfaceSketch.Compare(a, b);
        }
        SketchReport report;
        try { report = Task.Run(ReadSketch).WaitAsync(TimeSpan.FromSeconds(9)).GetAwaiter().GetResult(); }
        catch (TimeoutException) { stop.Cancel(); report = new("timeout", "review-alternative"); }
        catch (Exception e) when (e is not OutOfMemoryException) { report = new("unconfirmed", "research.stop"); }
        output.WriteLine(JsonSerializer.Serialize(new { report.State, report.Next, report.Items, report.Commands,
            report.ActionAuthorized, Stage = Volatile.Read(ref stage), Ms = clock.ElapsedMilliseconds }));
        return report.State is "sampled" or "partial" ? 0 : 1;
    }
}
