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

    internal static IntPtr Check(Process pinned)
    {
        pinned.Refresh();
        if (pinned.HasExited) return IntPtr.Zero;
        var window = pinned.MainWindowHandle;
        if (window == IntPtr.Zero) return window;
        var name = new StringBuilder(257);
        if (GetWindowThreadProcessId(window, out uint pid) == 0 || pid != pinned.Id ||
            GetClassNameW(window, name, name.Capacity) == 0 || BlockedClass(name.ToString()) || pinned.HasExited)
            throw new WindowVetoException();
        return window;
    }
}
