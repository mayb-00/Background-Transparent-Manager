using BTM.Core;

namespace BTM.App;

internal sealed partial class MainForm
{
    private Dashboard dashboard = new("检查中", ManagementAction.Preview);
    private readonly Button overviewTab = new(), recentTab = new();

    private void ApplyDashboard(AppSnapshot scan)
    {
        status.Text = dashboard.Status;
        manage.Text = dashboard.Action switch
        {
            ManagementAction.Enable => "开启管理",
            ManagementAction.Restore => "解除管理",
            ManagementAction.Recover => "继续恢复",
            _ => "查看方案"
        };
        var busy = dashboard.Session is SessionHint.Observing or SessionHint.Pending or SessionHint.Cleaning;
        launch.Visible = !example && (observing || dashboard.Action == ManagementAction.Restore);
        launch.Text = observing ? (lifetime.IsCancellationRequested ? "正在停止…" : "停止观察（不退出应用）") :
            busy ? "已有受管会话" : scan.Activity is BTM.Core.Activity.Main or BTM.Core.Activity.Tray ? "应用已在运行" : "启动" + scan.Name;
        launch.Enabled = observing ? !lifetime.IsCancellationRequested : dashboard.CanLaunch && !busy && !managing && !editingShortcut;
        manage.Enabled = !observing && !managing && !editingShortcut && (example || dashboard.Action == ManagementAction.Preview ||
            (!busy && scan.Activity is not (BTM.Core.Activity.Main or BTM.Core.Activity.Tray)));
        shortcut.Enabled = !observing && !managing && !editingShortcut && !busy && dashboard.ExpectedVersion == null;
        identity.Enabled = true;
        identity.Text = $"{scan.Name}   {scan.Install.Version}   ·   安装详情 ›";
        heading.Text = scan.Heading;
        subtitle.Text = scan.Summary;
        if (dashboard.Session == SessionHint.Observing && scan.Activity == BTM.Core.Activity.Main)
            subtitle.Text = "BTM 正在观察本次使用。退出时只核对本次启动的组件。";
        count.Text = scan.Install.State == Installation.NotFound ? "—" : $"{scan.Enabled} 项";
        countLabel.Text = scan.Uncertain > 0 ? $"启用 · {scan.Uncertain} 待核验" : "已启用的自启动项";
        running.Text = scan.Activity is BTM.Core.Activity.Uncertain or BTM.Core.Activity.NotInstalled ? "—" : $"{scan.Processes.Length} / {scan.ServicesRunning}";
    }

    private void RenderOverview(AppSnapshot scan)
    {
        bool alert = scan.Warnings.Length + scan.Uncertain > 0;
        bool managed = dashboard.Action == ManagementAction.Restore;
        if (dashboard.ExpectedVersion is string expected)
        {
            AddRow("版本", "当前安装与授权版本不匹配", "先保留管家和备份，不要自行覆盖启动项。", "仅供查看", Amber, AmberSoft,
                $"授权版本：{expected}\n当前版本：{scan.Install.Version ?? "无法核对"}\n\n本窗口不提供受管启动、修改配置或恢复操作。旧的启动限制可能仍然存在。请保留原管理记录和独立恢复包，核对新版应用的安装位置、签名和启动配置。不要直接套用旧版恢复命令。");
        }
        if (selected is { } external)
        {
            var info = RuleReview.Describe(external);
            string coverage = scan.Install.State != Installation.Verified || scan.Install.Version == null ? "版本未确认" :
                scan.Tested ? "规则已列出" : "规则未列出";
            AddRow("规则", "本次选择的只读规则", "刷新只检查本机状态，更新规则请重新选择。", coverage, Muted, NeutralSoft,
                $"声明的程序：{info.Programs} 个（托盘 {info.Trays}，后台 {info.Background}）\n服务：{info.Services} 个\n已测版本声明：{info.TestedVersions} 个\n\n规则中的版本声明不等于管家授权。切换应用不会修改上一个应用，关闭窗口即忘记所选规则。");
        }
        string policy = dashboard.Action switch
        {
            ManagementAction.Recover => "上次操作未完成，请先继续恢复。",
            ManagementAction.Restore when scan.Enabled > 0 || scan.ServicesRunning > 0 || alert => "配置或服务状态有变化，请查看入口与提示。",
            ManagementAction.Restore => "关闭管家后，已设置的启动限制仍然保留。",
            ManagementAction.Enable => "开启管理前可查看变更范围并取消。",
            _ => "仅展示本机状态，不会更改系统设置。"
        };
        AddRow("启动", dashboard.Status, policy, alert ? "待核验" : $"启用 {scan.Enabled}",
            alert ? Amber : AccentInk, alert ? AmberSoft : AccentSoft,
            policy + "\n\n" + (example ? "示例只修改内存，不读写本机。" : ManagementDialog.Scope) +
            "\n\n在「启动项」中查看各项配置。启动限制、当前运行状态和按次观察是三件不同的事。");

        string observation = dashboard.Session switch
        {
            SessionHint.Observing => "正在观察本次使用",
            SessionHint.Pending => "正在核对退出状态",
            SessionHint.Cleaning => "正在处理退出请求",
            SessionHint.Unknown => "无法读取观察状态",
            _ when observing => "正在处理本次请求",
            _ => "未检测到观察信号"
        };
        string hint = dashboard.Session switch
        {
            SessionHint.Observing => observing ? "可停止观察，应用会继续运行。" : "从发起启动的窗口或 BTM 托盘图标管理本次观察。",
            SessionHint.Pending => "如需选择，请回到发起启动的窗口或查看桌面提示。",
            SessionHint.Cleaning => "正在复查组件，请稍候。",
            _ when scan.Activity is BTM.Core.Activity.Main or BTM.Core.Activity.Tray => "应用运行不等于已被管家接管。",
            _ when managed && dashboard.CanLaunch => "从左侧启动应用，或使用受管快捷方式。",
            _ => "原版快捷方式不会自动发起观察。"
        };
        AddRow("使用", example ? "模拟运行状态" : observation, hint, $"进程 {scan.Processes.Length}", AccentInk, AccentSoft,
            hint + "\n\n观察只在受管使用期间进行。未检测到信号也可能是启动中、正在切换或使用旧版管家。管家不会根据历史记录接管已经运行的应用。" +
            (example ? "" : LabProfile.Current?.Session is { AllowLockResume: true } rule ?
                $"\n\n本版本支持首轮短锁屏暂停一次。仅当原实例、配置和管理事务在 {(rule.ExtendedLockWait ? 180 : 60)} 秒内全部复核通过时继续。" : ""));

        int background = scan.Processes.Count(p => p.Role == Role.Background);
        string bg = background == 0 ? "未发现已知后台进程" : $"发现 {background} 个后台进程";
        string bgHint = background == 0 ? "服务单独统计，详见「组件」。" : "不会仅凭进程名称或数量结束组件。";
        AddRow("后台", bg, bgHint, $"服务 {scan.ServicesRunning}", Muted, NeutralSoft,
            bgHint + "\n\n本次启动前已有的组件不属于本轮清理范围。确认退出不等于允许清理；实际处理前还会核对身份和是否重新打开。");

        if (hasShortcutUI && dashboard.ExpectedVersion == null)
        {
            var (caption, description) = dashboard.Shortcut switch
            {
                ShortcutState.Owned => ("桌面快捷方式已连接本版管家", "可从桌面直接启动并观察。"),
                ShortcutState.StaleTarget => ("桌面快捷方式指向另一份管家", "要使用当前版本，请点左侧「启动应用」。不影响自启动限制。"),
                ShortcutState.Missing => ("未创建受管快捷方式", "可从「快捷方式」添加，原图标保留。"),
                ShortcutState.Conflict => ("桌面快捷方式无法匹配", "已有文件或记录冲突，不会自动覆盖。"),
                _ => ("无法核对桌面快捷方式", "可从管家启动；不会改动桌面文件。")
            };
            bool issue = dashboard.Shortcut is not (ShortcutState.Owned or ShortcutState.Missing);
            AddRow("桌面", caption, description, issue ? "需留意" : "个人桌面", issue ? Amber : Muted, issue ? AmberSoft : NeutralSoft,
                description + "\n\n可在个人桌面或开始菜单额外创建链接。原快捷方式和任务栏固定项不变。移除受管链接不等同于解除管理。" +
                "\n\n当前管家：" + Environment.ProcessPath);
            if (LabProfile.Current?.Host != null)
            {
                static string Saved(bool? value) => value switch { true => "有记录", false => "未记忆", _ => "未知" };
                var preferences = $"普通启动：{Saved(dashboard.LaunchSaved)}\n保留并启动：{Saved(dashboard.PreservedSaved)}\n退出时自动保留：{Saved(dashboard.KeepSaved)}";
                var records = new[] { dashboard.LaunchSaved, dashboard.PreservedSaved, dashboard.KeepSaved };
                string title = records.Contains(null) ? "部分偏好无法读取" : records.Contains(true) ?
                    $"已保存 {records.Count(v => v == true)} 项选择" : "按次询问";
                AddRow("偏好", title, "点此查看详情，从左侧偏好菜单分别撤回。", "清理需确认", Muted, NeutralSoft,
                    preferences + "\n\n仅表示本账户是否有记录，不保证当前构建和管理事务匹配。保留并启动仅限同一批已核验实例，变化后不沿用。三项选择相互独立，均不授予自动清理权限。");
            }
        }
        if (example || !hasShortcutUI)
            AddRow("指引", example ? "这是演示，未扫描本机" : "本机运行说明", example ? "试用左侧管理按钮，退出后自动重置。" : "扫描规则不提供启动或修改配置的权限。", "使用说明", Muted, NeutralSoft,
                "从「启动项」了解哪些入口可能启动应用，在「组件」中查看实际进程与服务。提示表示核验限制，不表示已经检测到风险。\n\n按 F5 更新当前快照。");
    }

    private static string RecoveryDetails(HostScope host)
    {
        var (started, items) = host.ReviewRecovery();
        static string Describe(RecoveryItem item) => Policy.Labels[(int)item.Slot] + "：" + (item.State switch
        {
            RecoveryState.ManagedValue => "与管理后的配置一致",
            RecoveryState.OriginalValue => "与备份原值一致，尚未解除记录",
            RecoveryState.Released => "已解除，不再核对或覆盖",
            RecoveryState.NotAttempted => "上次未尝试修改",
            RecoveryState.Conflict => "与备份及管理值均不同，不覆盖",
            _ => "无法核对，请检查读取权限和版本"
        });
        string next = items.Any(i => i.State is RecoveryState.Conflict or RecoveryState.Unreadable)
            ? "存在冲突或无法读取的项目。请保留备份，先核对应用更新或外部设置变化。"
            : "如确需恢复，先正常退出应用并等待观察结束，再从左侧解除管理或继续恢复。";
        return $"管理开始：{started.LocalDateTime:yyyy-MM-dd HH:mm:ss}　独立恢复包摘要相符\n\n" +
            string.Join("\n", items.Select(Describe)) + "\n\n" + next +
            "\n这是只读快照，不代表已经恢复，也不保证稍后可以写入。实际操作需重新核验和确认。";
    }

    private void RenderRecent()
    {
        empty.Text = example ? "演示模式不读取本机记录" : dashboard.History == null ? "当前版本或账户无法读取受管记录" :
            "暂无本应用的新版记录。通过管家启动后，按 F5 更新。";
        foreach (var item in dashboard.History ?? [])
        {
            var (title, badge) = item.Result switch
            {
                SessionResult.Verified when item.Cleaned == 0 => ("复查未见已知残留", "已复查"),
                SessionResult.Verified => ($"已处理 {item.Cleaned} 项，复查无残留", "已复查"),
                SessionResult.Remaining => ($"复查仍有 {item.Remaining} 项", "有剩余"),
                SessionResult.Excluded => ($"保留启动前已有的 {item.Remaining} 项", "未干预"),
                SessionResult.Kept => ("按本次选择保留组件", "已保留"),
                SessionResult.AutoKept => ("按已保存偏好保留组件", "自动保留"),
                SessionResult.Unconfirmed => ("未确认退出，未执行清理", "未确认"),
                SessionResult.TimedOut => ("等待恢复或复核超时", "观察停止"),
                SessionResult.Stopped => ("已请求停止观察", "停止请求"),
                SessionResult.Interrupted => ("桌面或系统状态变化", "观察中断"),
                SessionResult.Reopened => ("重新打开，中止原收尾", "已撤销"),
                SessionResult.Conflict => ("检测到冲突，已停止处理", "状态变化"),
                SessionResult.Paused => ("会话未完成，请核对当前状态", "暂停"),
                _ => ("运行中或没有完整结果", "待核对")
            };
            var start = item.Started.ToLocalTime();
            var last = item.Last.ToLocalTime();
            string hint = $"{start:HH:mm} 开始  ·  {item.Rounds} 轮" + (item.Resumed ? item.Suspended ? "  ·  唤醒后继续" : "  ·  解锁后继续" : "");
            string launchNote = item.Preference switch
            {
                RememberedLaunch.Preserved => "\n启动偏好：同一批已有组件，保留并启动",
                RememberedLaunch.Ordinary => "\n启动偏好：普通启动免询问",
                _ => ""
            };
            if (item.Evidence != null)
            {
                title = item.Evidence switch
                {
                    Departure.Updating => "暂停后观察到更新迹象",
                    Departure.Restart => "暂停后主程序或托盘再次出现",
                    Departure.Abnormal => "异常退出码，未按主动退出处理",
                    _ => "退出信号不完整，未按主动退出处理"
                };
                badge = "待核对";
            }
            if (item.Origin != null) launchNote += "\n管家启动入口线索：" + item.Origin;
            if (item.Declared) launchNote += "\n本次退出预约命中";
            if (item.Subset != null) launchNote += $"\n仅选择 {item.Subset} 项处理";
            string actions = item.CloseRequests + item.ForceRequests == 0 ? "" :
                $"\n退出处理：请求正常关闭 {item.CloseRequests} 次，定向强制结束 {item.ForceRequests} 次。\n同一组件可能收到两种请求；发出请求不代表已退出。";
            bool good = item.Result == SessionResult.Verified;
            AddRow(start.ToString("MM-dd"), title, hint, badge, good ? AccentInk : Muted, good ? AccentSoft : NeutralSoft,
                $"{title}\n\n开始：{start:yyyy-MM-dd HH:mm:ss}\n最后记录：{last:yyyy-MM-dd HH:mm:ss}\n{hint}{launchNote}{actions}\n\n这是本机近期记录的摘要，不是当前状态，也不会用于接管进程。旧版未标识应用的记录不展示。按 F5 重新检查。");
        }
    }
}
