using BTM.Core;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Automation;

namespace BTM.App;

internal static partial class CatalogDiscovery
{
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint h, out int owner);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint h, int index);

    private static object Read(string id, SurfaceIntent intent, bool route)
    {
        var profile = CatalogRuntime.Load().Profiles.Single(p => p.Id == id);
        var row = CatalogRuntime.Inspect(profile);
        var h = GetForegroundWindow();
        uint thread = GetWindowThreadProcessId(h, out int owner);
        if (!row.Current || h == 0 || thread == 0 || !row.Pins.Any(p => p.Id == owner)) throw new InvalidDataException();
        var root = AutomationElement.FromHandle(h);
        var original = root.GetRuntimeId();
        var rect = root.Current.BoundingRectangle;
        int style = GetWindowLong(h, -16);
        bool small = (style & 0x80000000) != 0 && (style & 0x00C00000) == 0 &&
            !rect.IsEmpty && rect.Width is > 0 and <= 600 && rect.Height is > 0 and <= 900;
        var items = new List<PublicControl>();
        var walk = TreeWalker.ControlViewWalker;
        int count = 0;
        void Visit(AutomationElement control, int container, int depth, string? parentToggle = null, bool groupParent = false)
        {
            if (++count > 1200 || depth > 28) throw new InvalidDataException();
            var node = control.Current;
            var type = node.ControlType;
            if (node.ProcessId != owner || node.IsPassword || type == ControlType.Edit || type == ControlType.Document) return;
            var role = type == ControlType.CheckBox ? SurfaceRole.Toggle : type == ControlType.Button ? SurfaceRole.Command :
                type == ControlType.MenuItem ? SurfaceRole.MenuItem : type == ControlType.Text ? SurfaceRole.Label :
                type == ControlType.TabItem || type == ControlType.ListItem ? SurfaceRole.Tab : SurfaceRole.Other;
            string? toggle = null;
            if (role != SurfaceRole.Other && container != 0 && !node.IsOffscreen && !node.BoundingRectangle.IsEmpty)
            {
                string text = node.Name;
                if (SurfaceStudy.Recognize(text, profile.Name) != null && !(role == SurfaceRole.Label && text == parentToggle))
                {
                    if (role == SurfaceRole.Toggle) toggle = text;
                    bool? value = null;
                    if (role == SurfaceRole.Toggle && control.TryGetCurrentPattern(TogglePattern.Pattern, out var pattern))
                        value = ((TogglePattern)pattern).Current.ToggleState switch { ToggleState.On => true, ToggleState.Off => false, _ => null };
                    bool? selected = null;
                    if (role == SurfaceRole.Tab && control.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selection))
                        selected = ((SelectionItemPattern)selection).Current.IsSelected;
                    items.Add(new(text, role, container, node.IsEnabled, value, selected));
                }
            }
            // Compact native popups often wrap each label in its own non-interactive Group.
            bool wrapper = small && type == ControlType.Group && groupParent && depth == 2;
            int parent = wrapper ? container : count;
            for (var child = walk.GetFirstChild(control); child != null; child = walk.GetNextSibling(child))
                Visit(child, parent, depth + 1, toggle, type == ControlType.Group);
        }
        Visit(root, 0, 0);
        var first = items.ToArray();
        items.Clear(); count = 0;
        Visit(root, 0, 0);
        if (!first.SequenceEqual(items) || style != GetWindowLong(h, -16) || !rect.Equals(root.Current.BoundingRectangle))
            throw new InvalidDataException();
        var current = CatalogRuntime.Refresh(row);
        if (!row.Pins.OrderBy(p => p.Id).SequenceEqual(current.Pins.OrderBy(p => p.Id)) || GetForegroundWindow() != h ||
            GetWindowThreadProcessId(h, out int pid) != thread || pid != owner || !original.SequenceEqual(AutomationElement.FromHandle(h).GetRuntimeId()))
            throw new InvalidDataException();
        if (route) return ResearchRoute.Login(profile.Name, items, true, small);
        return SurfaceStudy.Suggest(intent, profile.Name, items, true, small);
    }

    internal static int Report(string id, string query)
    {
        using var output = new StreamWriter(Console.OpenStandardOutput());
        bool route = query == "LoginRoute";
        if (!Enum.TryParse<SurfaceIntent>(route ? "LoginPreference" : query, true, out var intent) || !Enum.IsDefined(intent)) return 2;
        try
        {
            var task = Task.Run(() => Read(id, intent, route));
            var advice = task.WaitAsync(TimeSpan.FromSeconds(9)).GetAwaiter().GetResult();
            output.WriteLine(JsonSerializer.Serialize(advice));
            return 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            output.WriteLine(JsonSerializer.Serialize(new SurfaceAdvice("unconfirmed", "research.stop")));
            return 1;
        }
    }
}
