using BTM.Core;

namespace BTM.App;

internal static class DesktopShortcuts
{
    internal static ShortcutStore For(LabProfile profile, bool startMenu = false)
    {
        ManagedSession.RequireDesktop(profile);
        if (!LaunchRequest.IsAppId(profile.LaunchId)) throw new InvalidOperationException("本构建未登记受管启动应用。");
        var profileDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var desktop = Environment.GetFolderPath(startMenu ? Environment.SpecialFolder.Programs : Environment.SpecialFolder.DesktopDirectory);
        var expected = startMenu ? Path.Combine(profileDir, @"AppData\Roaming\Microsoft\Windows\Start Menu\Programs") : Path.Combine(profileDir, "Desktop");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(profileDir) || string.IsNullOrEmpty(local) || !string.Equals(
            expected, desktop, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("不修改重定向或同步的个人目录，可继续从管家启动。");
        var invalid = Path.GetInvalidFileNameChars();
        string name = new(profile.Rule.DisplayName.Select(c => c == '.' || invalid.Contains(c) ? '_' : c).ToArray());
        string target = Environment.ProcessPath ?? throw new InvalidOperationException("无法确定当前管家程序的位置。");
        return new(desktop, Path.Combine(local, "BTM", startMenu ? "StartLinks" : "Shortcuts"), name + "（由 BTM 启动）.lnk", target,
            profile.LaunchId!, profile.LaunchScope);
    }
}
