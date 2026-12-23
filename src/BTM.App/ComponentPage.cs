using BTM.Core;

namespace BTM.App;

internal static class ComponentPage
{
    internal static string Purpose(PurposeHint[] hints) => hints.Length == 0 ? "用途未知" : "可能涉及" + string.Join("、", hints.Select(h => h switch
    {
        PurposeHint.Update => "更新维护", PurposeHint.Diagnostics => "异常报告", PurposeHint.Installation => "安装卸载",
        PurposeHint.Transfer => "同步传输", PurposeHint.Media => "音视频", PurposeHint.Notifications => "消息通知",
        PurposeHint.Rendering => "渲染", _ => "未知"
    }));
    internal static string Delta(CardDelta d) => $"程序 +{d.Added} / −{d.Removed}　角色变化 {d.RoleChanges}　标签变化 {d.Relabeled}\n" +
        $"服务 +{d.AddedServices} / −{d.RemovedServices}" + (d.IdentityChanged ? "　安装身份不同，不沿用关联。" : "") +
        (d.RestartEvidence ? "\n卡片内容不同，请重新建立动态证据；不迁移管理权限。" : "");

    internal static string AfterUse(AfterUseReport r) => r.Phase switch
    {
        AfterUsePhase.NoBaseline => "尚未观察到本轮主程序，不能判断残留。",
        AfterUsePhase.InUse => "主程序仍在，隐藏或关窗不算退出。",
        AfterUsePhase.TrayPresent => "托盘仍在，不按退出处理。",
        _ => (r.Phase == AfterUsePhase.Recheck ? "正在复查" : r.Phase == AfterUsePhase.Clear ? "登记进程已连续归零" : "仍见后台") +
            $" · 延续 {r.Original} 个 · 后见 {r.Later} 个 · 私有内存 {r.PrivateMiB?.ToString() ?? "—"} MiB" +
            $" · 当前窗口线索 {r.WindowHints} · 新见 {r.NewWindowHints} 次 · 归零后再现 {r.Reappearances} 次"
    };

    internal static IEnumerable<string> Lines(StudyRule card, ComponentReport report, int[] common)
    {
        yield return "";
        if (report.AfterUse is { } after)
        {
            yield return "用后后台核对　/　仅观察";
            yield return AfterUse(after);
            yield return "主程序和托盘都未见才开始复查。延续指上一帧仍有主程序或托盘时就在、此后每帧都在的实例。";
            yield return "后见不等于由应用启动。窗口线索按实例计，不代表广告；内存按整 MiB 向下取整，不代表可释放量。";
            yield return "仅覆盖卡内登记角色；未证明退出意图、后台用途或独占性，不据此结束进程。";
            yield return "";
        }
        yield return $"动态关系　/　连续 {report.Frames} 次快照";
        yield return "按程序登记顺序编号。首次快照不记为新出现；仅有相邻样本，不能证明启动者、必要性或任务已完成。";
        yield return "用途来自已核验文件的版本资源关键词，不是功能鉴定。登录数仅为匹配的当前账户 Run 启用值。";
        foreach (var n in report.Nodes)
        {
            yield return "";
            yield return $"{n.Index:00}　{card.Components[n.Index - 1].Label}　/　{Purpose(n.Hints)}";
            yield return $"出现 {n.Samples} 帧 · 新出现 {n.Arrivals} 次 · 与主程序同在 {n.WithMain} 帧 · 主程序离开后 {n.AfterMain} 帧";
            yield return "匹配登录项 " + (n.EnabledLogin?.ToString() ?? "—") + (n.LoginChanged ? " · 本段数量变化" : "");
            if (common.Contains(n.Index)) yield return "另一张卡在相近采样时刻也看到了同一实例。不等于两款软件都依赖它。";
            if (n.Behavior.Length != 0) yield return string.Join(" · ", n.Behavior.Select(x => x switch
            {
                ComponentBehavior.Main => "主程序", ComponentBehavior.Tray => "托盘角色", ComponentBehavior.BeforeMain => "尚未见主程序时已在场",
                ComponentBehavior.Alongside => "与主程序同时在场", ComponentBehavior.Delayed => "主程序在场后出现",
                ComponentBehavior.Outlasted => "原实例在主程序离开后持续至少 5 秒", ComponentBehavior.Returned => "消失后再现",
                ComponentBehavior.Replaced => "同程序实例全部更换", ComponentBehavior.SameImageChildren => "同程序多进程关系", _ => "本段未见"
            }));
            yield return "建议　" + string.Join(" → ", n.Review.Select(x => x switch
            {
                ComponentReview.CheckSharing => "核对共享", ComponentReview.VerifyPurpose => "核对用途",
                ComponentReview.CheckLogin => "核对登录配置", ComponentReview.CheckRestart => "核对重启或更新",
                ComponentReview.PreserveWork => "保留并核对工作", ComponentReview.CheckTask => "检查是否还有任务", _ => "换一轮使用对照"
            }));
        }
        if (report.Edges.Length == 0) yield break;
        yield return "";
        yield return "同快照父子线索　/　不证明功能依赖";
        foreach (var e in report.Edges.Take(64))
            yield return $"{e.Parent:00} → {e.Child:00}　同见 {e.Frames} 帧 · 新见子实例 {e.DistinctStarts} 次";
        if (report.Edges.Length > 64) yield return "只显示前 64 组。";
    }
}
