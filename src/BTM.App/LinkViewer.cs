using BTM.Core;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BTM.App;

// A one-shot observation, never a subscription, content read, or permission to stop a process.
internal static class LinkViewer
{
    [DllImport("user32.dll")] private static extern nint GetClipboardViewer();

    internal static string Inspect(OfflineProfile profile)
    {
        const string unknown = "无法核实查看器链首。未匹配不代表没有监听。";
        try
        {
            if (profile.Id != "thunder" || !profile.Current) return unknown;
            nint h = GetClipboardViewer();
            if (h == 0 || PreferenceSurface.Class(h) != "XLClipboardWindow") return unknown;
            uint thread = PreferenceSurface.GetWindowThreadProcessId(h, out int pid);
            if (thread == 0 || pid <= 0 || PreferenceSurface.IsWindowVisible(h)) return unknown;
            using var child = Process.GetProcessById(pid);
            int parentId = ObservedParent.Read(child);
            if (parentId <= 0 || parentId == pid) return unknown;
            using var parent = Process.GetProcessById(parentId);
            var root = CatalogDrift.ObservationRoot(profile);
            if (root == null) return unknown;
            var path = Path.Combine(root, profile.Images[0].File);
            bool Matches(Process p) => CatalogRuntime.SameOwner(p) && p.SessionId == parent.SessionId &&
                path.Equals(CatalogRuntime.Image(p), StringComparison.OrdinalIgnoreCase) && !p.HasExited;
            if (!Matches(parent) || !Matches(child) || parent.StartTime.ToUniversalTime() >= child.StartTime.ToUniversalTime() ||
                ImageReview.Inspect(root, profile, 0, WindowsApi.SignedBy).State != "matched" ||
                !Matches(child) || !Matches(parent) || ObservedParent.Read(child) != parentId ||
                PreferenceSurface.GetWindowThreadProcessId(h, out int after) != thread || after != pid ||
                PreferenceSurface.Class(h) != "XLClipboardWindow" || PreferenceSurface.IsWindowVisible(h) ||
                GetClipboardViewer() != h || child.HasExited || parent.HasExited) return unknown;
            return "迅雷子进程的隐藏窗口位于 Windows 剪贴板查看器链首。关闭链接识别后它也可能保留，不能据此判断识别已开启或结束该进程。";
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return unknown; }
    }
}
