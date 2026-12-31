using BTM.Core;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using static BTM.App.PreferenceSurface;

namespace BTM.App;

internal static class LifeInput
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Mouse { internal int X, Y; internal uint Data, Flags, Time; internal nuint Info; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Input { internal uint Type; internal Mouse Mouse; }
    [StructLayout(LayoutKind.Sequential)]
    private struct GuiInfo
    {
        internal uint Size, Flags;
        internal nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        internal Bounds CaretRect;
    }
    [DllImport("user32")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
    private delegate bool Visitor(nint hwnd, nint data);
    [DllImport("user32")] private static extern bool EnumWindows(Visitor visitor, nint data);
    [DllImport("user32")] private static extern bool GetWindowRect(nint h, out Bounds bounds);
    [DllImport("user32")] private static extern bool IsWindowEnabled(nint h);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint h);
    [DllImport("user32")] private static extern nint GetThreadDpiAwarenessContext();
    [DllImport("user32")] private static extern int GetAwarenessFromDpiAwarenessContext(nint context);
    [DllImport("user32")] private static extern nint WindowFromPoint(Point pt);
    [DllImport("user32")] private static extern nint GetAncestor(nint h, uint flag);
    [DllImport("user32")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] private static extern bool GetCursorPos(out Point pt);
    [DllImport("user32")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] private static extern uint SendInput(uint count, Input[] inputs, int size);

    private static bool Fits(Rectangle r, Size size) => r.X >= 0 && r.Y >= 0 && r.Width > 0 && r.Height > 0 &&
        (long)r.X + r.Width <= size.Width && (long)r.Y + r.Height <= size.Height;

    private sealed class Patch
    {
        private readonly Process process;
        private readonly nint hwnd;
        private readonly uint thread;
        private readonly Bounds window;
        internal readonly Rectangle ScreenArea;

        internal Patch(Process p, nint h, Rectangle area)
        {
            process = p;
            hwnd = h;
            thread = GetWindowThreadProcessId(h, out int pid);
            if (GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext()) != 2 ||
                h == 0 || thread == 0 || pid != p.Id || !GetWindowRect(h, out window) ||
                !Fits(area, new(checked(window.Right - window.Left), checked(window.Bottom - window.Top))))
                throw new InvalidDataException();
            area.Offset(window.Left, window.Top);
            if (!Screen.FromRectangle(area).Bounds.Contains(area)) throw new InvalidDataException();
            ScreenArea = area;
        }

        private void Hit(Point point)
        {
            nint hit = WindowFromPoint(point);
            if (hit == 0 || GetAncestor(hit, 2) != hwnd || !IsWindowEnabled(hit) ||
                GetWindowThreadProcessId(hit, out int pid) != thread || pid != process.Id) throw new InvalidDataException();
        }

        internal void Check(Point? target = null, bool atTarget = false)
        {
            if (GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext()) != 2 ||
                process.HasExited || !CatalogRuntime.SameOwner(process) || Foreground() != hwnd ||
                !IsWindowVisible(hwnd) || IsIconic(hwnd) || !IsWindowEnabled(hwnd) || GetDpiForWindow(hwnd) != 144)
                throw new InvalidDataException();
            // Hit testing alone skips some disabled and click-through overlays.
            bool reached = false;
            var a = ScreenArea;
            EnumWindows((other, _) =>
            {
                if (other == hwnd) { reached = true; return false; }
                return !IsWindowVisible(other) || GetWindowRect(other, out var r) &&
                    !a.IntersectsWith(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom));
            }, 0);
            if (!reached) throw new InvalidDataException();
            Hit(a.Location);
            Hit(new(a.Right - 1, a.Top));
            Hit(new(a.Left, a.Bottom - 1));
            Hit(new(a.Right - 1, a.Bottom - 1));
            Hit(new(a.Left + a.Width / 2, a.Top + a.Height / 2));
            for (int key = 1; key < 255; key++)
                if (GetAsyncKeyState(key) < 0) throw new InvalidDataException();
            if (target is Point pt) Hit(pt);
            var gui = new GuiInfo { Size = (uint)Marshal.SizeOf<GuiInfo>() };
            if (!GetGUIThreadInfo(thread, ref gui) || gui.Active != hwnd || gui.Capture != 0 || gui.MoveSize != 0 || gui.MenuOwner != 0)
                throw new InvalidDataException();
            if (!GetWindowRect(hwnd, out var now) || !now.Equals(window) || Foreground() != hwnd ||
                GetWindowThreadProcessId(hwnd, out int pid) != thread || pid != process.Id || process.HasExited ||
                atTarget && (!GetCursorPos(out var cursor) || cursor != target)) throw new InvalidDataException();
        }
    }

    internal static string Hash(Process p, nint h, Rectangle area, Rectangle? mask, Point? rounded = null)
    {
        if (mask is Rectangle m && !Fits(m, area.Size)) throw new InvalidDataException();
        if (rounded is Point center && (mask != null || !Fits(new(center.X - 10, center.Y - 10, 21, 21), area.Size)))
            throw new InvalidDataException();
        var patch = new Patch(p, h, area);
        using var image = new Bitmap(area.Width, area.Height);
        patch.Check();
        using (var g = Graphics.FromImage(image)) g.CopyFromScreen(patch.ScreenArea.Location, Point.Empty, area.Size);
        patch.Check();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] row = new byte[checked(area.Width * 3)];
        for (int y = 0; y < area.Height; y++)
        {
            for (int x = 0; x < area.Width; x++)
            {
                // Preserve the check mark, straight edges and label. Only the four 5×5
                // rounded corners vary by a colour step between native rendering passes.
                bool corner = rounded is Point pt && Math.Abs(x - pt.X) is >= 6 and <= 10 &&
                    Math.Abs(y - pt.Y) is >= 6 and <= 10;
                var c = corner || mask?.Contains(x, y) == true ? Color.Black : image.GetPixel(x, y);
                row[3 * x] = c.R;
                row[3 * x + 1] = c.G;
                row[3 * x + 2] = c.B;
            }
            hash.AppendData(row);
        }
        patch.Check();
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    internal static void Click(Process p, nint h, Rectangle area, Point target, Action verifyHover, Action validate, Action dispatched, bool animatedToggle = false)
    {
        ArgumentNullException.ThrowIfNull(dispatched);
        if (area.Width < 10 || !new Rectangle(Point.Empty, area.Size).Contains(target)) throw new InvalidDataException();
        var patch = new Patch(p, h, area);
        target.Offset(patch.ScreenArea.Location);
        Point away = new(patch.ScreenArea.Right - 10, target.Y);
        if (away == target) throw new InvalidDataException();
        patch.Check(away);
        patch.Check(target);
        if (!SetCursorPos(target.X, target.Y)) throw new InvalidDataException();
        try
        {
            // Wait for the reviewed hover transition before the final checks. No pixel tolerance.
            Thread.Sleep(animatedToggle ? 550 : 160);
            patch.Check(target, true);
            validate();
            patch.Check(target, true);
            verifyHover();
            Input down = new() { Mouse = new() { Flags = 2 } }, up = new() { Mouse = new() { Flags = 4 } };
            Input[] pair = [down, up];
            int size = Marshal.SizeOf<Input>();
            patch.Check(target, true);
            NativeInputPair.Send(() => SendInput(2, pair, size), () => SendInput(1, [up], size), dispatched);
        }
        finally
        {
            patch.Check(away);
            if (!GetCursorPos(out var cursor) || cursor != target || !SetCursorPos(away.X, away.Y))
                throw new InvalidDataException();
            patch.Check(away, true);
        }
    }
}
