using BTM.Core;
using System.Runtime.InteropServices;
using System.Text;

namespace BTM.App;

internal static partial class CatalogRuntime
{
    internal sealed partial class ExitRound
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Bounds { internal int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Bounds rect);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
        private sealed record WidgetWindow(nint Handle, uint Thread, int Width, int Height);
        private WidgetWindow[]? widgetWindows;

        // This is a veto on an already pinned, signed widget, not a window classifier
        // that can confer process identity. Never target a window or read its contents.
        private static WidgetWindow[] WidgetWindows(DeskPin widget)
        {
            var seen = new List<WidgetWindow>();
            bool complete = EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd)) return true;
                uint thread = GetWindowThreadProcessId(hwnd, out int owner);
                if (thread == 0) return false;
                if (owner != widget.Id) return true;
                var name = new StringBuilder(256);
                if (seen.Count >= 2 || GetClassNameW(hwnd, name, name.Capacity) == 0 || name.ToString() != "Chrome_WidgetWin_0" ||
                    GetDpiForWindow(hwnd) != 144 || !IsWindowEnabled(hwnd) || !GetWindowRect(hwnd, out var r) ||
                    GetWindowThreadProcessId(hwnd, out int again) != thread || again != widget.Id) return false;
                seen.Add(new(hwnd, thread, r.Right - r.Left, r.Bottom - r.Top));
                return true;
            }, 0);
            if (!complete || widget.Window != 0 && !seen.Any(w => w.Handle == widget.Window && w.Thread == widget.WindowThread))
                throw new InvalidDataException();
            var windows = seen.OrderBy(w => w.Width).ToArray();
            if (windows.Length != 0 && windows is not [{ Width: 5, Height: 1001 }, { Width: 1377, Height: 225 }])
                throw new InvalidDataException();
            return windows;
        }

        private bool Widget(DeskPin pin) => native && pin.File == profile.Images[3].File;
        private bool SameWindows(DeskPin pin) => Widget(pin)
            ? widgetWindows != null && widgetWindows.SequenceEqual(WidgetWindows(pin))
            : pin.Window == 0 && HasOnlyExpectedWindows(pin.Id, 0);
    }
}
