# 0.12 · Windows 行为实验室与适配证据

目标：在不占用真实应用、不修改系统账户或启动项的情况下，检查「从观测到建议」这段路径。实验程序不进入 BTM 发布包。它不加载真实管理配置，不点击确认、不结束其他进程。运行要求 Windows、.NET 10 Desktop 和可创建私有桌面的窗口站。

## 设计依据

- Windows 的 [进程标识与句柄](https://learn.microsoft.com/windows/win32/procthread/process-handles-and-identifiers) 和 [进程终止](https://learn.microsoft.com/windows/win32/procthread/terminating-a-process)：保留启动时得到的进程对象，核对创建时刻，等待确切实例退出。非零返回码只测试异常路径，不是崩溃的独立证明。
- [CreateDesktopW](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-createdesktopw)、[SetThreadDesktop](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setthreaddesktop)：先绑定新桌面，再创建窗口。工作进程和独立探针处在同一私有桌面，不调用 SwitchDesktop；创建失败即失败，不回退用户桌面。私有桌面是 UI 隔离，不是系统沙箱。
- [IsWindowVisible](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-iswindowvisible) 检查可见样式，不保证人看到了窗口。[通知区域](https://learn.microsoft.com/windows/win32/shell/notification-area) 由系统外壳提供，测试不向用户任务栏插入真实图标。
- [PROCESSENTRY32W](https://learn.microsoft.com/windows/win32/api/tlhelp32/ns-tlhelp32-processentry32w) 的父 PID 是关联线索。安装目录、相同签名、父进程、同时出现均不是独占或清理授权。

## 可复现测试

在仓库根目录执行 `dotnet build BTM.slnx -c Release`，然后：

```powershell
dotnet run --project tests/BTM.FieldLab -c Release --no-build
dotnet run --project tests/BTM.FieldLab -c Release --no-build -- --matrix
dotnet run --project tests/BTM.FieldLab -c Release --no-build -- --live
dotnet run --project tests/BTM.FieldLab -c Release --no-build -- --benchmark
```

首行包含原 12 个自有进程场景、矩阵与现场夹具；其余可单独使用。非零退出视为失败。CI 不上传现场数据。

| 层次 | 真实部分 | 受控或模拟部分 | 独立判定 |
|---|---|---|---|
| 进程回放 | 子进程、PID、创建时间、资源与退出 | 角色、窗口标记、时间 | 每条脚本预先指定终态和来源线索 |
| 组合矩阵 | 生产 `StudySeries` 与跟随策略 | 4 种起点 × 8 种首样本 × 8 种次样本 × 8 种时间差 | 单独真值表直接按脚本编号判状态，不调用生产分类器生成预期 |
| 适配矩阵 | 生产 `LifecycleTrace`、`Adaptation` | 普通、隐藏、托盘、同步、已有后台、重开、再现、共享 | 分别断言等级、行为与必要复核步骤 |
| 私有窗口 | 真正 WinForms 窗口、显示隐藏、并发实例、延迟退出、非零退出、内存写入与复制 | 托盘角色、登录值、共享关系、版本和采样时钟；媒体只在内存生成波形 | 父进程另行查询窗口归属及样式、进程退出码、延迟、数据长度与校验和 |

矩阵中 6 条满足稳定归零，12 条满足稳定仅后台。验证所有阶段及三种提前停止条件，而不只统计正确率。它不能给出真实误判率。一次扩展判定暴露 96 条差异：缺测后的长间隔和连续异版本样本会被无版本约束的序列当作新起点。现在卡片序列显式绑定登记版本，超时中断独立于分类器是否还保存上帧，另有回归测试。仍允许未绑定版本的通用序列重新开始。

## 从候选到方案

1. 在应用中心选一张已核实版本的只读卡，停止抽样后选择「应用 → 查找安装目录中的同签名候选」。只枚举登记目录及下两层，最多 24 个目录、512 个条目、32 次新增文件签名检查。4 秒为条目之间的软预算，不中断正在进行的系统调用。跳过重定向；达到上限、跳过目录或无法完整核对时明确标示部分结果。未发现不等于不存在。
2. 按相对路径去重，当前库中另一张卡已声明的程序不可通过该选择器添加。所有项默认不选。选中后重新检查目录、主程序版本、文件签名和声明重叠；只有用户另行确认才写卡。作为后台候选不代表它是守护进程。另有运行中直接子程序发现入口，两者均不使用名称推断所有权。
3. 「应用 → 查看行为档案与待核实项」展示每项登记程序的实例计数、共享、标签冲突及建议顺序。候选方案只含核对步骤，不生成执行命令。新一轮可从空闲开始，版本变化、缺测、暂停、时钟回退或间隔超过 20 秒均切断轨迹。历史摘要可增加保留建议，不能直接提升本段等级。
4. CLI `--plan-cards`、`--study-cards` 增加 `Level`、`Patterns`、`Steps`、`Components`；组件编号从 1 开始，与该卡声明顺序相同。`--discover-cards` 另做目录发现，接受 1～4 张卡，只比较输入卡组重叠，不访问用户卡库，返回数量而非候选路径。不完整时返回 1；`null` 不是零。所有 CLI 均为单次检查，至多 L2。

## 分级协议

等级衡量当前证据范围，不构成管理认证。应用中心当前段可生成 L0～L3。L4 以上保留为单独的工程验收级别，不能从统计、卡片字段或文件名推断。

|等级|最低证据|
|---|---|
|L0|只有声明或缺少完整同版本核验|
|L1|已核对安装版本与完整快照，主程序证据尚不足|
|L2|见过主程序，样本可唯一映射到角色和标签；不保证已发现所有程序|
|L3|本段至少一次空闲 → 主程序出现 → 稳定归零；不跨实例替换拼接，不判断退出原因|
|L4|限定版本、可复查的自启限制与完整恢复实测|
|L5|受管启动、用户确认式收尾、冲突与重开验证|
|L6|另行授权的低打扰管理通过误处置防护实测|
|L7|跨版本变更检测、重新签收与安全回退|

## 资源测量

`--benchmark` 使用四张虚构卡，分别构造 1、8、32、128 个同版本进程。各预热 16 次、测量 256 次，输出档案与方案计算（含结果检查）单次 p50、p95 微秒和当前线程平均托管分配字节。只用于同环境趋势比较，不包括磁盘、签名、系统扫描、UI 或用户启动耗时。CI 不设跨机器绝对阈值。
