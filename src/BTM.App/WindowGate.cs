using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace BTM.App;

internal sealed class WindowVetoException() : InvalidOperationException("无法确认应用的关闭窗口，已停止处理。请从应用本身退出。");

// A process can host Windows input indicators which .NET may select as its
// main window. This is a veto only, never a way to discover a cleanup target.
[SupportedOSPlatform("windows")]
internal static class WindowGate
{
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetClassNameW(IntPtr window, StringBuilder buffer, int capacity);

    internal static bool BlockedClass(string name) => string.IsNullOrWhiteSpace(name) ||
        name.Equals("UAC_InputIndicatorOverlayWnd", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("UAC Input Indicator", StringComparison.OrdinalIgnoreCase);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    // A matching owner is a snapshot, not a guarantee against HWND reuse.
    // Both reads bracket the visibility query. Never use this result for actions.
    internal static string OriginalState(Process pinned, IntPtr window, uint thread)
    {
        uint before = GetWindowThreadProcessId(window, out uint first);
        bool visible = before != 0 && first == pinned.Id && before == thread && IsWindowVisible(window);
        uint after = GetWindowThreadProcessId(window, out uint last);
        return Classify(!pinned.HasExited, (uint)pinned.Id, thread, before, first, after, last, visible);
    }

    internal static string Classify(bool live, uint pid, uint thread, uint before, uint first,
        uint after, uint last, bool visible)
    {
        if (!live || thread == 0 || before != after) return "unknown";
        if (before == 0) return "unresolved";
        if (first != pid || last != pid || before != thread) return "unknown";
        return visible ? "visible" : "hidden";
    }

    internal static IntPtr Check(Process pinned) => Check(pinned, out _);

    internal static IntPtr Check(Process pinned, out uint thread)
    {
        thread = 0;
        pinned.Refresh();
        if (pinned.HasExited) return IntPtr.Zero;
        var window = pinned.MainWindowHandle;
        if (window == IntPtr.Zero) return window;
        var name = new StringBuilder(257);
        thread = GetWindowThreadProcessId(window, out uint pid);
        if (thread == 0 || pid != pinned.Id ||
            GetClassNameW(window, name, name.Capacity) == 0 || BlockedClass(name.ToString()) || pinned.HasExited)
            throw new WindowVetoException();
        return window;
    }
}
