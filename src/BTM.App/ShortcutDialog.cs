namespace BTM.App;

internal static class ShortcutDialog
{
    internal static async Task<string?> Show(Form owner, LabProfile profile, CancellationToken token, bool removeOnly = false, bool startMenu = false)
    {
        ShortcutStore store;
        ShortcutState state;
        try
        {
            store = DesktopShortcuts.For(profile, startMenu);
            state = await Task.Run(store.Inspect, token);
        }
        catch (InvalidOperationException) when (removeOnly) { return null; }
        token.ThrowIfCancellationRequested();
        if (removeOnly && state is (ShortcutState.Missing or ShortcutState.Conflict)) return null;
        string path = "\n\n" + store.LinkPath;
        if (state == ShortcutState.Conflict)
        {
            MessageBox.Show(owner, "该位置已有文件或管理记录无法核对。BTM 不会覆盖或删除它。原快捷方式不受影响。" + path,
                "受管快捷方式", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return null;
        }
        if (state == ShortcutState.Missing)
        {
            if (!Confirm((startMenu ? "在个人开始菜单新增受管入口？可自行尝试固定到任务栏，请核对固定后是否仍使用此入口。" : "在你的本地桌面新增受管快捷方式？") + "\n\n只在应用已开启管理且环境核验通过时创建。原快捷方式保留，不开启管家登录自启。"))
                return null;
            await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                using var slot = new LaunchSlot(profile.LaunchScope);
                if (slot.Enter(requestReopen: false) != LaunchAdmission.Acquired)
                    throw new InvalidOperationException("管家正在启动、观察或管理该应用，请稍后再创建快捷方式。");
                new ManagedSession(profile).VerifyLaunchSetup();
                token.ThrowIfCancellationRequested();
                store.Create();
            }, token);
            return "已新增受管快捷方式，原快捷方式保留。";
        }
        string note = removeOnly ? "应用已解除管理，受管快捷方式将无法启动。" : state == ShortcutState.StaleTarget
            ? "管家位置已变化。可移除旧的受管链接，再从当前位置重新创建。" : "此位置已有一个由 BTM 创建且未被改动的受管链接。";
        if (!Confirm(note + "\n\n移除这个受管快捷方式？原快捷方式及启动配置不受影响。")) return null;
        await Task.Run(() => { token.ThrowIfCancellationRequested(); store.Remove(); }, token);
        return "已移除受管快捷方式，未改动原快捷方式。";

        bool Confirm(string text) => MessageBox.Show(owner, text + path, "受管快捷方式",
            MessageBoxButtons.YesNo, MessageBoxIcon.Information, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }
}
