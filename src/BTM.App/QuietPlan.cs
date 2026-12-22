using BTM.Core;

namespace BTM.App;

// Fixed build, transaction and startup context. A plan cannot authorize a close request.
internal static class QuietPlan
{
    internal static string Inspect(LabProfile profile)
    {
        if (profile is not { Host: not null, LaunchId: not null } || profile.Session.ObserveLockPair || profile.Session.ExtendedLockWait)
            throw new InvalidOperationException("此版本不支持安静模式。");
        ManagedSession.RequireDesktop(profile);
        var session = new ManagedSession(profile);
        var prep = session.Prepare(false, false);
        var build = typeof(LaunchFlow).Module.ModuleVersionId;
        var scope = prep.Keep.Length == 0 ? LaunchPreference.Scope(profile.LaunchId, profile.LaunchScope, profile.Version,
            build, session.ManagedSince, true, false, false, prep.ReleaseBeforeStart.Length, 0) :
            LaunchPreference.PreservedScope(profile.LaunchId, profile.LaunchScope, profile.Version, build, session.ManagedSince,
                true, false, false, prep.ReleaseBeforeStart.Length, profile.Session, prep.Keep);
        return LaunchPreference.QuietScope(scope) ?? throw new InvalidOperationException("当前组件不完整或需单独确认，不能设置安静模式。请保留原状，正常使用即可。");
    }
    internal static async Task Configure(Form owner, LabProfile profile)
    {
        var store = new LaunchPreferenceStore(profile.LaunchId!, PreferenceKind.Quiet);
        if (store.HasRecord() == true)
        {
            if (MessageBox.Show(owner, "移除已保存的安静模式？普通启动、自动保留和组件预选等独立偏好不变。", "恢复原有询问方式",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes && !store.Reset())
                throw new InvalidOperationException("未能核对撤回结果。");
            return;
        }
        var scope = await Task.Run(() => Inspect(profile));
        if (owner.IsDisposed || MessageBox.Show(owner,
            $"为 {profile.Rule.DisplayName} 开启安静模式？\n\n仅当前构建、管理事务及相同启动条件：从管家或受管快捷方式直接启动。已有组件须仍为同一批，会原样保留。\n\n正常退出时短暂等待组件自行结束，仍在运行的将保留，不再弹出清理选择。不会自动强制结束。单独授权的本次退出预约仍优先。\n\n遇到升级、身份变化或冲突仍会提示或停止。可从此处或托盘撤回。不会修改系统启动项。",
            "安静启动与退出", MessageBoxButtons.YesNo, MessageBoxIcon.Information, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        if (await Task.Run(() => Inspect(profile)) != scope || owner.IsDisposed || !store.Remember(scope))
            throw new InvalidOperationException("条件已变化或无法保存安静模式，请重新检查。");
    }
}
