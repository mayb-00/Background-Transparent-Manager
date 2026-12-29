using BTM.Core;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace BTM.App;

internal static class NativeExit
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);

    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);

    // Let the user expose the native menu. Never drive Explorer by coordinates or press through a confirmation.
    internal static async Task WaitForMenu(DeskRow row, DeskApproval approval, ResidualProgress receipt)
    {
        if (!receipt.IsMenu) throw new InvalidDataException();
        receipt.Phase = "未确认唯一可调用的菜单项";
        string label = row.Profile.MenuExit;
        if (label.Length == 0 || row.Pins.Length == 0) throw new InvalidDataException();
        long deadline = Environment.TickCount64 + 18000;
        while (Environment.TickCount64 < deadline)
        {
            await Task.Delay(400);
            var h = GetForegroundWindow();
            if (h == 0 || GetWindowThreadProcessId(h, out int pid) == 0 || !row.Pins.Any(p => p.Id == pid)) continue;
            var target = AutomationElement.FromHandle(h);
            var matches = target.FindAll(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
                new PropertyCondition(AutomationElement.NameProperty, label)));
            if (matches.Count == 0) continue;
            if (matches.Count != 1) throw new InvalidDataException();
            var item = matches[0];
            var id = item.GetRuntimeId();
            var parent = TreeWalker.RawViewWalker.GetParent(item)?.GetRuntimeId();
            AudioActivity.RequireNoActiveAudio(row);
            var now = CatalogRuntime.Refresh(row);
            // A menu can become the process's main handle, but must not replace a lost window.
            var oldWindow = (nint)row.Pins.Single(old => old.Id == pid).Window;
            if (oldWindow != 0 && (!IsWindowVisible(oldWindow) || GetWindowThreadProcessId(oldWindow, out int oldOwner) == 0 ||
                oldOwner != pid)) throw new InvalidDataException();
            var refreshed = AutomationElement.FromHandle(h).FindAll(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
                new PropertyCondition(AutomationElement.NameProperty, label)));
            if (refreshed.Count != 1 || !Automation.Compare(item, refreshed[0]) ||
                !DeskApproval.SameElement(id, parent, refreshed[0].GetRuntimeId(),
                    TreeWalker.RawViewWalker.GetParent(refreshed[0])?.GetRuntimeId())) throw new InvalidDataException();
            item = refreshed[0];
            if (!item.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern)) break;
            var live = item.Current;
            if (live.ProcessId != pid || live.Name != label || live.ControlType != ControlType.MenuItem ||
                !live.IsEnabled || live.IsOffscreen || live.IsPassword || live.BoundingRectangle.IsEmpty ||
                Environment.TickCount64 >= deadline || GetForegroundWindow() != h ||
                GetWindowThreadProcessId(h, out int owner) == 0 || owner != pid) throw new InvalidDataException();
            uint originalThread = 0;
            if (oldWindow != 0)
            {
                originalThread = GetWindowThreadProcessId(oldWindow, out int stillOwner);
                if (originalThread == 0 || originalThread != row.Pins.Single(p => p.Id == pid).WindowThread ||
                    stillOwner != pid || !IsWindowVisible(oldWindow)) throw new InvalidDataException();
            }
            uint popupThread = GetWindowThreadProcessId(h, out int popupOwner);
            if (popupThread == 0 || popupOwner != pid || !IsWindowVisible(h) || GetForegroundWindow() != h)
                throw new InvalidDataException();
            if (pattern is not InvokePattern invoke) throw new InvalidDataException();
            receipt.Phase = "最终核对菜单和授权";
            approval.ConsumeMenu(now.Pins, pid, h.ToInt64(), popupThread, originalThread);
            receipt.EnterCall();
            invoke.Invoke();
            receipt.Returned();
            return;
        }
        throw new InvalidOperationException("未确认唯一可调用的退出项。");
    }
}
