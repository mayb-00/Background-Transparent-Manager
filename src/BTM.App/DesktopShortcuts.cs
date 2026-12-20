using BTM.Core;

namespace BTM.App;

internal static class DesktopShortcuts
{
    internal static ShortcutStore For(LabProfile profile)
    {
        ManagedSession.RequireDesktop(profile);
        if (!LaunchRequest.IsAppId(profile.LaunchId)) throw new InvalidOperationException("本构建未登记受管启动应用。");
        var profileDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(profileDir) || string.IsNullOrEmpty(local) || !string.Equals(
            Path.Combine(profileDir, "Desktop"), desktop, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("当前桌面不是默认的本地个人桌面。此版本不修改重定向或同步桌面，可继续从管家启动。");
        var invalid = Path.GetInvalidFileNameChars();
        string name = new(profile.Rule.DisplayName.Select(c => c == '.' || invalid.Contains(c) ? '_' : c).ToArray());
        string target = Environment.ProcessPath ?? throw new InvalidOperationException("无法确定当前管家程序的位置。");
        return new(desktop, Path.Combine(local, "BTM", "Shortcuts"), name + "（由 BTM 启动）.lnk", target,
            profile.LaunchId!, profile.LaunchScope);
    }
}
