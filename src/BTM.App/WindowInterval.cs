using System.Diagnostics;
using System.Runtime.InteropServices;
using BTM.Core;

namespace BTM.App;

internal static class WindowInterval
{
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int owner);

    internal static bool Visible(DeskPin pin)
    {
        var hwnd = (nint)pin.Window;
        uint before = GetWindowThreadProcessId(hwnd, out int first);
        bool visible = IsWindowVisible(hwnd);
        uint after = GetWindowThreadProcessId(hwnd, out int last);
        return WindowGate.Classify(true, (uint)pin.Id, pin.WindowThread, before, (uint)first, after, (uint)last, visible) switch
        {
            "visible" => true,
            "hidden" => false,
            _ => throw new InvalidDataException()
        };
    }

    // Only during the bounded follow-up. This cannot exclude a show/hide between two probes.
    internal static bool RemainsHidden(DeskPin pin, WaitHandle[] sources)
    {
        var clock = Stopwatch.StartNew();
        while (!Visible(pin))
        {
            long remaining = 5100 - clock.ElapsedMilliseconds;
            if (remaining <= 0) return WaitHandle.WaitAny(sources, 0) == WaitHandle.WaitTimeout;
            if (WaitHandle.WaitAny(sources, (int)Math.Min(250, remaining)) != WaitHandle.WaitTimeout) return false;
        }
        return false;
    }
}
