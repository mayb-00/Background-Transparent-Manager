# 后台透明管家（Background Transparent Manager / BTM）

> **让桌面应用只在你需要时运行。**  
> 一款面向 Windows 11 的应用级后台生命周期管理工具——从源头限制非使用期的后台自启，保留正常使用与托盘体验，在明确退出后按需清理已知后台残留，并支持完全可逆的配置恢复。

[中文](./README.md) · [English](./README.en.md) · [项目方案](./docs/roadmap.md) · [检修索引](./docs/maintenance.md) · [用户行为与验收](./docs/session-cases.md) · [M1 只读扫描](./docs/m1.md) · [M2 启动管理](./docs/m2.md) · [M3 按需运行](./docs/m3.md) · [新应用接入](./docs/onboarding.md)

![后台透明管家界面预览（--example 模拟演示）](./docs/images/demo.png)

---

## 为什么做 BTM？

在 Windows 上，许多桌面应用即使在「设置 → 启动」中关闭了开机自启，仍会通过 **计划任务（Task Scheduler）**、**系统服务（SCM）** 或 **预热守护组件** 在后台自行拉起或长期驻留。

传统处理方式往往存在两个极端：
- **系统自带启动管理**：只覆盖常规 `Run` / Startup 入口，管不住计划任务与服务；
- **强杀进程脚本**：只按进程名粗暴结束，容易误杀正常使用中的程序或引发配置损坏，且无法阻止下次自启。

**BTM 的解决思路**：**通用管理框架 + 声明式应用知识库**，在普通权限 UI 与 UAC 提权操作隔离的前提下，实现「源头限制 → 按需启动 → 会话追踪 → 确认后清理 → 可逆恢复」的完整闭环。

---

## 核心工程特性

- **多源启动入口识别与归属核验**  
  统一扫描并管理 `Run` 注册表、计划任务、Windows 服务及进程，结合安装路径、本地 Authenticode 数字签名与版本信息校验组件归属，不靠进程名模糊猜测。
- **写前备份与可逆事务机制**  
  每次修改系统启动配置前均先写入本地备份与持久化事务记录，执行后逐项回读验证；支持按**逆序恢复（Rollback）**，并具备**外部修改冲突检测**，避免盲目覆盖。
- **权限最小化与操作隔离**  
  日常扫描与观察以普通用户权限运行；仅在涉及机器级配置变更时通过独立提权流程申请 UAC 授权，拒绝授权时保持系统原状。
- **基于会话与身份的残留清理**  
  点 × 后若应用仍在托盘运行，BTM 不清理。主程序与托盘均结束也不等于用户主动退出；目前仍需用户确认、宽限复查和逐个实例核验，才可处理本次受管会话的已知残留。应用更新、身份不明或发现外部重开时暂停。
- **双仓库解耦设计（框架开源 · 规则私有）**  
  开源仓库仅包含通用引擎、桌面应用、合成规则样例与自动化测试；正式应用适配规则独立维护在私有知识库中，编译与演示无需私人规则。

---

## 系统架构

```mermaid
flowchart TB
    UI["BTM.App (WinForms 桌面端 / 普通权限)"] --> Core["BTM.Core (通用管理引擎)"]
    Core --> Inventory["多源扫描与签名归属核验"]
    Core --> Tx["写前备份 / 持久化事务 / 逆序恢复"]
    Core --> Policy["会话生命周期与残留清理策略"]
    Core --> RuleIf["声明式规则接口 (Rule Schema)"]

    RuleIf --> Sample["公开示例规则 (samples/example.json)"]
    RuleIf -.-> PrivateKB["私有正式知识库 (BTM-KnowledgeBase)"]
```

---

## 当前进展与实测结果

> 下表严格区分**已验收功能**与**后续规划**，所有实验数据均来自受控环境及脱敏复核记录（详见 [M3 验收记录](./docs/m3.md)）。

| 阶段 | 核心交付 | 当前状态 | 关键验证结果 |
| :--- | :--- | :--- | :--- |
| **M1 只读扫描** | 只读桌面应用与 `--example` 内存演示 | ✅ 已完成 | 区分未安装、运行与托盘、仅后台、未见运行等状态；无系统写入 |
| **M2 启动管理** | 写前备份、事务记录、逆序恢复、UAC 隔离 | ✅ 已完成 | 完成两次联网冷启动、原定时点与跨重启配置恢复验收 |
| **M3 / H3.1 按需闭环** | 按需启动、托盘退出识别、用户确认式残留清理 | ✅ 已验证 | Windows 11 真实环境抖音桌面版：已知启用自启动入口 `2 → 0`；正常播放与托盘退出后确认清理守护残留，复查已知残留 `0`；通过定时触发窗口、快速启动（`BootType=1`）及完整重启（`BootType=0`）复查，解除管理后任务 XML 与服务配置与原备份逐字一致 |
| **P2.1 受管快捷方式** | 额外桌面入口、按次托盘、确认退出后排队重开 | ✅ 指定场景实测通过 | 抖音 8.8.1：确认退出后约 3 秒收到受管重开请求，旧会话处理两个残留并复查为零后，新会话通过启动确认并重新打开。未验证确认前的无缝接续 |
| **M4 可持续使用** | 登录自启轻量守护、变化处理、多应用扩展 | 🚧 规划中 | 待完成更多重开场景、更新中暂停复测及规则库扩展 |

---

## 快速开始

### 环境要求
- **操作系统**：Windows 11 x64
- **SDK**：.NET 10 SDK（版本见 [`global.json`](./global.json)）
- **脚本测试**：Python 3.10+（仅标准库）

### 1. 运行自动化测试

```powershell
# C# 核心库与事务/策略单元测试
dotnet test BTM.slnx -c Release

# Python 离线快照归属统计测试
python -m unittest discover -s tests -v
```

### 2. 运行桌面合成演示（`--example` 模式）

`--example` 模式在内存中加载合成样例数据，**不扫描也不修改本机任何系统配置**：

```powershell
dotnet run --project src/BTM.App -- --example
```

或发布为独立可执行目录后运行：

```powershell
.\tools\publish.ps1 -DirectoryName BTM-Example
.\artifacts\BTM-Example\BTM.exe --example
```

在演示窗口中点击 **「开启管理」** 与 **「解除管理」**，即可直观体验配置预览、模拟变更与逆序恢复流程（关闭窗口即丢弃）。

### 3. 离线快照归属统计工具

```powershell
python tools/snapshot_totals.py --root 'C:\Apps\Example' capture.json timeline.json
```

> 注：真实环境扫描需在 `BTM.exe` 同级目录放置 `rules/app.json`（格式参考 [`samples/example.json`](./samples/example.json)）。`BTM.Trial` 为经授权的单机往返验证构建，默认公开构建不包含私人实验配置，不可直接写入宿主机。

---

## 仓库结构

```text
├── .github/workflows/ci.yml   # Windows CI：自动运行 .NET 与 Python 测试
├── docs/                      # 项目路线图、M1-M3 验收记录与接入规范
├── samples/example.json       # 声明式应用规则示例
├── src/
│   ├── BTM.Core/              # 核心领域模型、事务管理与会话策略
│   ├── BTM.App/               # WinForms 桌面界面与 Windows 平台适配器
│   └── BTM.Trial/             # 受控单机往返验证入口（默认无私人授权）
├── tests/
│   ├── BTM.Core.Tests/        # C# 单元测试
│   └── test_snapshot_totals.py# Python 离线统计测试
├── tools/
│   ├── publish.ps1            # 独立目录发布脚本
│   └── snapshot_totals.py     # 进程/内存快照离线归属统计工具
├── BTM.slnx                   # .NET 解决方案
├── global.json                # .NET SDK 版本约束
└── LICENSE                    # MIT 开源许可证
```

---

## 安全与隐私边界

本仓库采用严格的 `.gitignore` 白名单策略（默认忽略一切未显式放行的文件），确保私人应用知识库（`rules/`）、原始实验产物（`artifacts/`）、本机配置（`*.local.json`）及系统恢复备份不会进入 Git 历史。

## 开源许可

本项目框架部分采用 [MIT License](./LICENSE) 开源。
