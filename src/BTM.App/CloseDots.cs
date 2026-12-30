using System.Runtime.InteropServices;
using System.Windows.Automation;
using Rect = System.Windows.Rect;

namespace BTM.App;

internal static class CloseDots
{
    private const int Side = 24;

    // The caller pins the signed Douyin image and supplies its foreground settings window.
    internal static (string Value, Point Tray, Point Exit) Read(nint hwnd, int pid)
    {
        uint thread = GetWindowThreadProcessId(hwnd, out int owner);
        if (hwnd == 0 || pid <= 0 || thread == 0 || owner != pid) throw new InvalidDataException();

        void CheckWindow()
        {
            if (GetForegroundWindow() != hwnd || GetAncestor(hwnd, 2) != hwnd || !IsWindowVisible(hwnd) ||
                !IsWindowEnabled(hwnd) || IsIconic(hwnd) || GetDpiForWindow(hwnd) != 144 ||
                GetWindowThreadProcessId(hwnd, out int current) != thread || current != pid)
                throw new InvalidDataException();
        }

        CheckWindow();
        var root = AutomationElement.FromHandle(hwnd);
        var id = root.GetRuntimeId();
        var dots = Locate(root, hwnd, pid);
        if (Patch(dots.Tray).IntersectsWith(Patch(dots.Exit))) throw new InvalidDataException();

        int CountRed(Point center)
        {
            var patch = Patch(center);
            using var bitmap = new Bitmap(Side, Side);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                CheckWindow();
                CheckOwnership(hwnd, pid, patch);
                CheckWindow();
                graphics.CopyFromScreen(patch.Location, Point.Empty, patch.Size);
                CheckWindow();
                CheckOwnership(hwnd, pid, patch);
            }
            int red = 0;
            for (int y = 0; y < Side; y++)
                for (int x = 0; x < Side; x++)
                    if (bitmap.GetPixel(x, y) is { R: > 210, G: < 95, B: < 135 }) red++;
            return red;
        }

        int tray = CountRed(dots.Tray), exit = CountRed(dots.Exit);
        CheckWindow();
        var again = AutomationElement.FromHandle(hwnd);
        if (!id.SequenceEqual(again.GetRuntimeId()) || Locate(again, hwnd, pid) != dots)
            throw new InvalidDataException();
        CheckWindow();
        string value = (tray, exit) switch
        {
            (> 210, < 5) => "tray",
            (< 5, > 210) => "exit",
            _ => throw new InvalidDataException()
        };
        return (value, dots.Tray, dots.Exit);
    }

    // Hover changes the unselected ring colour. Recheck geometry and occlusion
    // under the pointer, never interpret that hover as a new saved value.
    internal static void CheckHover(nint hwnd, int pid, Point tray, Point exit)
    {
        if (GetForegroundWindow() != hwnd || GetWindowThreadProcessId(hwnd, out int current) == 0 || current != pid ||
            Locate(AutomationElement.FromHandle(hwnd), hwnd, pid) != (tray, exit)) throw new InvalidDataException();
        CheckOwnership(hwnd, pid, Patch(tray));
        CheckOwnership(hwnd, pid, Patch(exit));
    }

    private static Rectangle Patch(Point p) => new(checked(p.X - Side / 2), checked(p.Y - Side / 2), Side, Side);

    private static (Point Tray, Point Exit) Locate(AutomationElement root, nint hwnd, int pid)
    {
        if ((nint)root.Current.NativeWindowHandle != hwnd || root.Current.ProcessId != pid || root.Current.IsOffscreen)
            throw new InvalidDataException();
        Rect window = root.Current.BoundingRectangle;
        var texts = root.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));
        AutomationElement? tray = null, exit = null;
        foreach (AutomationElement text in texts)
        {
            switch (text.Current.Name)
            {
                case "最小化到托盘":
                    if (tray != null) throw new InvalidDataException();
                    tray = text;
                    break;
                case "退出应用":
                    if (exit != null) throw new InvalidDataException();
                    exit = text;
                    break;
            }
        }
        if (tray == null || exit == null) throw new InvalidDataException();

        Point Center(AutomationElement label)
        {
            var parent = TreeWalker.RawViewWalker.GetParent(label);
            Rect bounds = label.Current.BoundingRectangle;
            if (parent == null || parent.Current.ProcessId != pid || label.Current.ProcessId != pid ||
                label.Current.IsOffscreen || bounds.Width <= 0 || bounds.Height <= 0 || !window.Contains(bounds))
                throw new InvalidDataException();

            // Only geometry and ownership are relevant; never query an Edit's name or value.
            Point? found = null;
            foreach (AutomationElement edit in parent.FindAll(TreeScope.Children,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)))
            {
                Rect box = edit.Current.BoundingRectangle;
                double y = box.Top + box.Height / 2;
                if (box.Width != 28 || box.Right > bounds.Left || y < bounds.Top || y >= bounds.Bottom) continue;
                if (found != null || edit.Current.ProcessId != pid || edit.Current.IsOffscreen ||
                    !window.Contains(box) || box.Height < Side) throw new InvalidDataException();
                found = new Point(checked((int)Math.Floor(box.Left + box.Width / 2)), checked((int)Math.Floor(y)));
            }
            return found ?? throw new InvalidDataException();
        }
        return (Center(tray), Center(exit));
    }

    private static void CheckOwnership(nint hwnd, int pid, Rectangle patch)
    {
        // Hit testing alone can skip disabled or click-through overlays. Veto any
        // overlapping visible top-level window above the target in Z order.
        bool reached = false;
        EnumWindows((other, _) =>
        {
            if (other == hwnd) { reached = true; return false; }
            if (!IsWindowVisible(other)) return true;
            return GetWindowRect(other, out var r) &&
                !patch.IntersectsWith(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom));
        }, 0);
        if (!reached) throw new InvalidDataException();
        for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++)
            {
                nint hit = WindowFromPoint(new Point(patch.X + x, patch.Y + y));
                if (hit == 0 || GetAncestor(hit, 2) != hwnd ||
                    GetWindowThreadProcessId(hit, out int owner) == 0 || owner != pid)
                    throw new InvalidDataException();
            }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { internal int Left, Top, Right, Bottom; }
    private delegate bool Visitor(nint hwnd, nint data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Visitor visitor, nint data);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Bounds bounds);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
}
