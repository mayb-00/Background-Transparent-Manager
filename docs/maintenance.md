# BTM 检修索引

从用户说的现象入手，先确定发生在哪一步，再改对应模块。行为编号及验收边界见[用户行为与验收](session-cases.md)；历史证据见 [M1](m1.md)、[M2](m2.md)、[M3 / P2](m3.md)；计划只写入[路线图](roadmap.md)。

## 先分清三件事

| 问题 | 依据 | 不能推断 |
|---|---|---|
| 启动限制生效了吗？ | 管理事务、各入口实际回读、未知项和警告 | 进程为零不等于拦住了自启；`Managed` 也不是现场未变的证明 |
| 应用还在运行吗？ | 当前快照中已知的主程序、托盘、后台和运行服务 | 有进程不等于正在使用；没有窗口不等于用户选择退出 |
| BTM 还在观察吗？ | 本次启动入口、观察者状态、最近事件 | 静态管理可在观察结束后继续生效；旧日志不能授权新进程操作 |

## 按症状定位

| 用户看到的现象 | 首查 / 下一步 | 回归入口 |
|---|---|---|
| 未安装、版本不符、入口计数异常 | [WindowsInventory](../src/BTM.App/WindowsInventory.cs) 采集 → [Inventory](../src/BTM.Core/Inventory.cs) 分类 → [Rule](../src/BTM.Core/Rule.cs) 归属。先看读取失败和未知项 | `InventoryTests` |
| 预览与实际不符、解除未完成 | [ManagementDialog](../src/BTM.App/ManagementDialog.cs) 预览与 UAC → [Transaction](../src/BTM.Core/Management.cs) 写前记录/回滚 → [StartupSettings](../src/BTM.App/StartupSettings.cs) 读写。只恢复仍由本次事务持有的项 | `TransactionTests`；CFG-01 |
| 构建只能查看方案、拒绝操作 | [LabProfile](../src/BTM.App/LabProfile.cs) 区分公开规则、嵌入授权与机器记录 → [HostScope](../src/BTM.App/HostScope.cs) 核对设备、版本、恢复包。不要为通过测试放宽授权 | `TransactionTests` 仅覆盖事务；真实权限另验 |
| 快捷方式无法创建、移动后失效或删不掉 | [DesktopShortcuts](../src/BTM.App/DesktopShortcuts.cs) 目录 → [ShellShortcut](../src/BTM.App/ShellShortcut.cs) 属性回读 → [ShortcutStore](../src/BTM.App/ShortcutStore.cs) 位置、摘要、冲突。不可用外部同名文件代替原件 | `ShortcutTests`；LNK-01 |
| 按钮能开，桌面打不开 | [Program](../src/BTM.App/Program.cs) 参数分派 → [LaunchRequest](../src/BTM.Core/LaunchRequest.cs) 登记 ID → [LaunchFlow](../src/BTM.App/LaunchFlow.cs) 共用预检和确认 | `LaunchTests`；OPEN-01 |
| 普通启动重复弹框或希望撤回 | [LaunchPreference](../src/BTM.Core/LaunchPreference.cs) 核对范围 → [LaunchPreferenceStore](../src/BTM.App/LaunchPreferenceStore.cs) 仅当前用户 → `LaunchFlow` / `ManagedSession.Run` 二次检查；撤回用「恢复启动询问」 | `LaunchPreferenceTests`；OPEN-01、OPEN-02、REOPEN-01、REOPEN-02 |
| 重开被拒、排队后未启动 | [LaunchSlot](../src/BTM.App/LaunchSlot.cs) `Enter` / `ConfirmExit` / `CompleteCleanup` → [ManagedSession](../src/BTM.App/ManagedSession.cs) `Prepare`、`Check`。先区分确认前、确认后和外部启动 | `LaunchTests`；REOPEN-01～04 |
| 连续重开未接续、旧轮确认是否失效 | [ContinuousReopen](../src/BTM.Core/ContinuousReopen.cs) 完整集合 → `LaunchSlot.OfferContinuation` / `FinishPrompt` 轮次 → `ManagedSession.VerifyCycle` / `RunRound` 句柄及重新核验 | `ContinuousReopenTests`；REOPEN-01、REOPEN-02、STOP-01 |
| 关闭请求无效、辅助窗口拦截、等待未结束 | [WindowGate](../src/BTM.App/WindowGate.cs) → `ManagedSession` 的 `Ready` / `FinishExit` → [ExitTiming](../src/BTM.App/ExitTiming.cs)。新进程警告另查 [ProcessBatch](../src/BTM.App/ProcessBatch.cs) 与 `WindowsInventory.UpdateReason` | `ExitTimingTests`、`ProcessBatchTests`；EXIT-03、EXIT-06、STOP-01 |
| 旧组件挡住启动、退出只剩保留项 | [PreservedStart](../src/BTM.Core/PreservedStart.cs) 保留资格和排除名单 → `ManagedSession.InspectBackground` 采集身份 → `SessionPolicy.ReviewExit` 区分保留、无残留和待核验 | `PreservedStartTests`、`SessionTests`；REOPEN-01、STOP-01、EXIT-06 |
| 退出后没弹窗、清理后仍有进程 | [ManagedSession](../src/BTM.App/ManagedSession.cs) `ObserveTray` / `Run` → [SessionPolicy](../src/BTM.Core/SessionPolicy.cs) `MayAsk`、`Owned`、`StillPending` → `LaunchSlot.Cleanup`。先判断是否本来就应跳过 | `SessionTests`、`LaunchTests`；EXIT、STOP |
| 通知区、确认框或停止操作异常 | [LaunchTray](../src/BTM.App/LaunchTray.cs) 与 [MainForm](../src/BTM.App/MainForm.cs) 负责界面寿命；`LaunchFlow.Ask` 负责确认和撤回。不要在窗体中复制处置策略 | `LaunchTests` 仅测协调；显示、焦点和停止另验 |

## 读日志的顺序

授权宿主机构建的会话事件保存在本地 `%LOCALAPPDATA%\BTM\Sessions`。日志从同意启动后进入 `Run` 才开始，写入也可能失败。**没有日志不能证明没有点击，末尾缺少复查不能当作已清零。**

新构建的 `observation-stop-request` 由 [ObservationLifetime](../src/BTM.App/ObservationLifetime.cs) 保留首次取消来源：`tray-menu`（托盘停止）、`main-window`（主窗用户关闭路径）、`host-closing`（其他窗体关闭）、`disposing`（释放）。会话工作返回后才尝试写入已启用的本地日志。该条记录仅表示停止请求，不代表应用已退出、清理完成或授权；进程异常中断可能没有尾记录。旧版本不会补写。

P2.4 `launch-preference ordinary` 表示免询问偏好复核通过，不是启动成功。`round-start` 是每轮尝试，仍以 `main-start` 确认进程已创建。`exit-confirmed` → `cleanup-grace-complete` → `cleanup-actions-complete` → `verified` 分别拆出保护期剩余等待、核验和处理、沉降及最终扫描。日志时刻为墙钟，不替代内部单调计时。旧版本没有的阶段不要按零耗时处理。

P2.5：`exit-feedback keep` 表示明确保留，`exit-unconfirmed` 仍含不确定、关闭和超时。`exit-prompt targets-gone` 是提示期间候选均已退出，后续还要看清单。`cleanup-natural all-exited` 表示未发送处理动作前候选全退；稳定等待可与保护期重叠。`no-window`、`close-not-sent` 和 `window-after-wait=same/changed/gone` 区分没有主窗、请求未发出、等待后选中窗口相同/不同/未找到；不代表应用已退出。`paused WindowVetoException` 应检查是否有辅助窗口或归属变化，不得绕过核验。

P2.6 `window-after-wait` 后的 `original=visible/hidden` 指归属匹配时的可见标志（不是用户实际可见性）；`unresolved` 表示两次都查不到归属，不能断言窗口已销毁；`unknown` 表示归属不一致或进程已退出。同线程句柄复用仍可能漏检。离线回放 `window_observations` 按角色、当前主窗关系和原窗状态计样本，旧格式为 `not-recorded`。不用于判断退出意图或选择下一关闭目标。回归：`WindowObservationTests`、`test_exit_replay.py`。

P2.7：`exit-confirm-request` 只是进入决策，`exit-confirm-shown` 才表示弹框。`exit-preference keep` 是自动保留（回放 `keep_by_preference`），与本次明确选择 `exit-feedback keep` 分开；前者不是意图标签，后者也不证明偏好已写入。查 `LaunchPreference.MayRememberKeep/KeepScope`、`LaunchFlow` 和 `LaunchPreferenceTests`。自动保留只在当前用户 `Software\BTM\KeepPreferences` 保存范围摘要，不读写启动偏好值。更换构建后旧摘要不再匹配。

P2.7-B/C：`exit-surface corner` 是 [ExitPrompt](../src/BTM.App/ExitPrompt.cs) 非模态提示，`dialog` 为主界面确认。仅在显示后记录，不能证明用户看见。角落提示若抢焦点，先检查 `ShowWithoutActivation` 和窗口创建样式；隔离桌面复现过直接设置 `TopMost` 导致意外激活。`cleanup-grace-recheck` 表示额外复查开始，不是成功；未出现时先核对是否已全退或剩余保护不足 2 秒。定位 `ExitTiming.ObserveGrace`、`ManagedSession.FinishExit`、`ExitTimingTests`。

P2.8：`exit-prompt inventory-veto` 表示等待决策期间复查阻止了旧轮次，不等于用户拒绝。先看是否有 `cleanup-stopped-reopen` 或 `paused`，再查 `ExitTiming.WatchPrompt` 与 `ManagedSession.Check`。回放单列 `prompt_inventory_veto`，不作为独立意图标签。若用户在复查过程中点击清理，界面已经消失也不能跳过在途核验；以 `exit-confirmed` 及后续动作记录判断工作线程是否实际进入收尾。

网络中断等情况先对照原会话和轮次，不能用重启后的空快照代替原轮复查。离线回放 `verification` 按轮区分明确零残留 `zero`、仍有残留 `remaining`、没记录复查 `not_recorded` 和记录不可信 `unknown`；保留、询问或中途复查不等于清零。`consent_to_recheck` 和 `consent_to_verify` 分别统计确认至保护期复查开始、确认至最终复查的间隔，前者不可重复计入总耗时。

重复请求约 10 秒后退出：先区分有观察者（`LaunchSlot.Enter` 返回 `Busy`）与无观察者但仍有主程序或托盘（`HostScope.ValidateScope` / `Policy.Block`）。两者都可能返回 1 且不创建会话日志。`LaunchTray` 为非静默结果保留约 10 秒供查看详情；不代表预检耗时或系统一定展示了通知。不能按退出码或 `Busy` 一律静默，管理操作、排队冲突和预检故障也需要反馈。

0.8 [五阶段范围](first-five.md)：预约查 `ExitIntent` → `ExitDeclaration` → `ManagedSession` 原基线、首次退出与 `LaunchSlot`。`exit-declared one-shot` 是预约命中，`exit-subset count=N` 是选择范围，仍以末次 `verified` 为准。`pause-source suspend` 与锁屏分开聚合。应用中心查 `StudyCenter` → `StudyInventory` / `StudyDiscovery` → `StudySeries`。无完整样本不要推算用量或复活；来源标签和知识卡均不是操作权限。限时维护查 `LoginGuard` → `GuardWindow` → `HostScope.Reverted/Reapply`，批量登录项另查 `BatchLogin` → `LoginBatch`，两套记录不可混用。回归 `ExitIntentTests`、`GuardWindowTests`、`BatchLoginTests`、`StudyTests` 和离线回放。

0.6 已有组件启动仍询问：查 `LaunchPreference.PreservedScope`、`LaunchFlow`、`ManagedSession.Run`。除普通启动范围外，还需完整同批、精确创建时刻、路径、实例编号和独立勾选。预检与实际启动之间减少组件时，明确确认可按原规则缩减，偏好命中则停止。`launch-preference preserved` 不等于 `exit-preference keep`。`PreferenceMenu` 只撤回对应偏好，见 `PreservedPreferenceTests`。

0.6 启动项页只读恢复核对：`HostScope.ReviewRecovery` 核对包、事务、宿主和文件，`RecoveryReview.Inspect` 只比较未释放且已尝试的配置及指纹。读取失败、外部变化、已经恢复原值、已释放分别显示，不调用 `Change` 或执行脚本。核对失败保留备份，不作为恢复成功的凭据。见 `RecoveryReviewTests`。最近活动中 `forced` 是已请求强制结束，不是进程已退出；不得与 `close-requested` 相加作为处理项数。

0.5 概览或最近活动异常：先区分本次扫描、跨窗口观察信号、已保存偏好和历史摘要。查 `MainForm.Dashboard.cs` → `Dashboard.Read` → `LaunchSlot.Peek`（仅打开已有事件）、`SessionSummary.Parse`（固定词汇摘要）。未标应用的旧日志不展示，未见信号不代表可接管。`SessionSummaryTests` 与 `DashboardPeekNeverAcquiresOrReopensASession` 覆盖历史混淆和查询副作用。快捷方式指向另一版本时，先确认实际使用入口，不自动删除链接。

P2.9：重复请求拒绝后立即返回 1，不等于启动成功。先看 `LaunchSlot.SetObserving/Enter`，再查 `HostScope.ValidateScope` → `SessionPolicy.DuplicateCandidate` → `ManagedSession.VisibleDuplicate` → `LaunchFlow`。只调整结果显示。观察者标记不是身份凭证，不依赖该事件确定清理对象。

锁屏、休眠后未收尾：先检查 [SessionBoundary](../src/BTM.App/SessionBoundary.cs) 的 `observation-stop-request session-lock/session-disconnect/power-suspend/power-resume/listener-lost`。只记录本次收到的首个停止原因，未进入会话时可能无日志。不要恢复旧授权。回归 `ObservationLifetimeTests`、`LaunchTests`、`SessionTests` 和 `test_exit_replay.py`。

P2.10 实验版锁屏后短时仍见 BTM：查 `LaunchFlow` 是否启用 `ObserveLockPair`，再查 `SessionBoundary` → `LockProbe.Record` → `ManagedSession.SameLockedPair`。等待解锁上限 60 秒，不是常驻服务。`lock-probe` 只读诊断不能代替 `verified`。离线 `lock_probes.not_recorded` 包含旧版及不适用的锁屏；重复、缺少配对观察或对应停止记录等记 `unknown`。回归 `LockProbeTests`、`test_exit_replay.py`。

P2.10-B 另查 `SessionBoundary` → `LockResume.WaitForExit` → `HostScope.VerifyActive` 与 `ManagedSession.CaptureBaseline/ActivePair`。回放 `lock_resume` 仅统计每轮最后一个有效阶段：`armed` 仅已具备条件，`paused` 仅已暂停，均非成功；`continued` 只代表继续等待退出。`not-armed` 表示基线不足；`pair-ended`、`timeout`、`mismatch`、`unavailable`、`interrupted` 均不可接续。乱序或重复记 `unknown`；取消可能先结束等待，应结合停止来源。检查 `LockResumeTests` 及 `test_exit_replay.py`，不要将只读 `lock_probes` 混作接续。P2.10-C 起看 `timing_ms.lock_to_unlock` 和 `unlock_to_resume`，仅当接续成功且有完整、唯一、顺序正确的分段记录时纳入。旧日志不拆分，零样本不代表耗时为零。P2.10-D 起查 `lock_timeout_stages`：通知未见、到达过晚、调度超期和复核超期分列，旧版超时记 `not_recorded`。查询本身超时另查 `lock_resume.query-timeout`。

1. `session-request` → `main-start` → `tray-observed`：分别是已进入启动流程、创建主进程、确认托盘，不代表首帧已可用。
2. `exit main=… tray=… deltaMs=…` → `exit-confirm-request` → `exit-confirm-shown` → `exit-confirmed` 或 `exit-unconfirmed`。`deltaMs` 是主程序退出时间减托盘退出时间，不是用户点击耗时。`exit-timeout` 表示未在观察窗口内等到双方结束。
3. `residual … close-requested` 只表示已发出请求；`exited-after-request` 和 `forced` 分开统计。`verified cleaned=… remaining=…` 才是最后一次快照。`paused` 或重开中止后需要重新读取现场，不补执行旧动作。
4. P2.2 的 `preserved-start excluded=…` 是排除名单大小，不是清理数。`exit-review` 只记录下一步检查类别，不代表识别到了主动退出。`preserved-only` 表示未处理保留项，不能算清零。
5. P2.3 `continuous-reopen offered` 表示旧观察者可接受请求，不代表已收到。`revoked-previous-prompt` → `prompt-shown` → `round=… pinned=…` → 新 `main-start` / `tray-observed` 应在同一份日志内。`cancelled` 或 `expired` 不可视为启动成功。最终应有新一轮独立的确认记录；保留名单不是连续观察名单。
6. 排队成功应看到旧会话 `remaining=0`，再看到新会话 `session-request after-verified-cleanup`。不能只按日志文件修改顺序配对；还要核对版本、时序和新实例。旧版 P2b 在确认后也可能出现 `cleanup-stopped-managed-reopen`，与 P2.1 行为不同。

## 最小检修流程

1. 写下 **行为编号、构建提交、应用版本、启动入口、× 偏好、是否有托盘、已有组件、用户动作顺序、期望、实际**。时序问题注明确认前后；身份不明先停，不靠旧 PID 重试。
2. 先用对应测试复现。以下在 Windows 仓库根目录执行，按涉及范围选择过滤器；发布前全跑。公开构建不需要私有规则。

```powershell
dotnet build BTM.slnx -c Release
dotnet test BTM.slnx -c Release --no-build --filter "Case=REOPEN-02"
dotnet test BTM.slnx -c Release --no-build --filter "Case=EXIT-02|Case=EXIT-05"
dotnet test BTM.slnx -c Release --no-build --filter "FullyQualifiedName~LaunchTests|FullyQualifiedName~SessionTests"
dotnet test BTM.slnx -c Release --no-build
python -m unittest discover -s tests -v
```

3. `Case` 只筛选已标记的自动测试，零匹配不算通过。`STOP-02` 仅有关闭来源分类和释放观察权后不继承许可的测试；任何编号都不表示整条交互已被覆盖。修改最窄的责任点，同时补正常与拒绝路径。测试中使用合成身份、临时目录、模拟动作，不能操作已安装应用。通过不代表桌面体验通过。
4. 仅对受影响行为做授权实测，另记录恢复结果。当前使用的本机包、Git 提交、CI 通过三者分别核对。公共仓库只存脱敏结论与合成用例，不提交真实规则、原始日志、用户目录、机器标识或恢复包。
