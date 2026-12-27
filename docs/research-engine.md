# 自主研究引擎与陌生应用评测

面向研发，不随桌面客户端常驻。分为确定性的下一步规划器、Windows 只读探针、可信实验宿主和独立评测器。模型可以建议下一步，不能提供程序路径、领取处置权、执行任意命令或将候选写进签名包。没有经授权的适配器就停在建议步骤。所有输出 `action_authorized=false`。

## 接口和边界

- `python -I tools/research.py` 从标准输入读取一个 JSON 数组，返回状态、理由、建议工具、终态标记及历史摘要。`[]` 从 `app.identify` 开始。状态不是操作回执。输入无效退出 2；登录、保护、停止都是有效的研究结果，不代表清理成功。
- `python -P tools/research_probe.py <本机入口绝对路径> <独立审核的入口SHA256>` 仅在 Windows 普通用户环境使用，需可信 Python 3.11+、psutil 6+、pywin32、系统 PowerShell。使用隔离环境时需将依赖也装入该环境。入口父目录必须是专属安装目录，不可给共享程序目录。签名校验可能触发 Windows 正常证书检查。探针不启动目标、不读标题和命令行；两次读取目录内进程、会话、窗口存在性和服务，复查文件签名。发现权限不足、不可解释的映像、两次采样不一致或签名不符时拒绝肯定结论。`start` 仅为清空基线后的启动建议；服务、跨会话与不可读项不可直接处置。仅覆盖目录内可见实例；不证明没有目录外共享宿主、网络传输、文档、瞬态进程或用户任务。
- 每个观察帧必须恰有 `ms`（0 至一天内的整数毫秒）、`event`、`complete`、`visible`、`members`。成员键是会话内不复用的匿名标识，不是 PID。角色限 `main/helper/widget/service/shared/unknown`。身份、基线、启动、应用窗口、设置、关窗、托盘、原生退出、受控复核分别采样。示例：

```json
[
  {"ms":0,"event":"identity","complete":true,"visible":false,"members":{}},
  {"ms":1,"event":"baseline","complete":true,"visible":false,"members":{}},
  {"ms":100,"event":"opened","complete":true,"visible":true,"members":{"p1":"main"}},
  {"ms":200,"event":"window","complete":true,"visible":true,"members":{"p1":"main"}}
]
```

示例下一步为 `settings / ui.find`。仅在结构化查询确有缺口时报告 `gap`，转 `visual / ui.capture`；最多一次局部图回退。`settings` 表示已核实设置页面，不是授权修改。`close` 为关窗请求后态，`tray` 为已核实托盘目标，`menu` 为已核实菜单，`native` 为原生退出请求后态，`sample` 为独立采样，`review` 为外部复核回执。原有进程先交独立复核，不派发关窗。退出阶段新增或消失后重现的身份转 `reopened` 停止；没有证据区分重开和内部换代。`login/task/changed/timeout/unknown` 分别表示需要本人认证、活动任务、版本或环境发生变化、回执超时、情况不明。不得从旧会话续领操作权。

## 接入一个研究宿主

1. `Probe(entry, expected).begin()` 由受信代码建立内存 `Session` 并采基线。入口哈希来自独立审核，不能把刚从现场读到的哈希自动当成审核结果。若入口是启动器，只有获证据支持时宿主才能区分主程序与辅助程序。缺失主窗证据不生成候选。
2. 读取 `session.status()`；模型只提交固定状态名。宿主以 `session.request(suggestion)` 取得本轮唯一随机回执号和建议工具。不得重复请求。需要主机动作时，由已独立获准的适配器核对应用身份、窗口所有者、焦点、任务情况、权限和控件唯一性；未具备条件时调用 `session.halt('blocked')`。不将模型文本拼接到 Shell 或用于执行坐标。每个实验仅有一个桌面操作者。
3. 适配器调用 `probe.sample(event)`，移除其相对 `ms` 后用 `session.receive(nonce, probe.fingerprint, observation)` 回传。纯观察也可用 `probe.respond(session, event)`。时间由宿主单调时钟提供。错身份、过期、重复、冲突提案、丢失回执均停止；会话不写入可复用令牌。单请求有效期 60 秒，退出复查限制 20 秒，最多 128 帧。宿主另设调用超时与资源限制，逻辑截止时间不是对阻塞系统调用的硬中断。发生异常先读后态，不自动再次调用退出。
4. 两次完整空采样起点至少相隔 5 秒，且设置路径已观察，才可 `session.export(observations)`。`python -I tools/research.py --candidate` 离线输入 `{"history":[...],"observations":[...]}`；每条观察为 `[源页,识别依据,路线名,动作类型,定位说明,结果页,后态依据]`，只能传审核过的脱敏文字，不传私人内容。`main` 为入口，`settings` 为设置页。验证图连通、重复边、关键动作类别与轨迹对应；不会自动验证描述文本的真实性。输出是观察候选，仍须补充版本、身份、证据与独立审核。参见 [UI 研究](ui-research.md) 和 [离线签包](offline-catalog.md)。
5. `drive(history, observe, limit=32)` 仅供有限的受信回放和只读适配器。调用方提供 `observe(tool, previous_digest)` 返回 `{previous,frame}` 或空表示暂停；摘要只用于顺序一致性，不提供鉴权。不得给回放函数真实写权限。真实适配器、视觉模板和应用材料不进入公开仓。

## 陌生软件离线评测

`python -I tools/research_eval.py freeze|answer|score` 均通过 stdin/stdout 交换 JSON。输入上限 512 KiB，评测最多 256 题。使用以下步骤：

1. 独立标注 `family`、`split`（`development` 或 `blind`）、`source`（`retrospective`、`synthetic`、`counterfactual`）、`history`（只有当前及过去）、`expected`（下一步状态）。只有当前应用证据，不包含真实名称、原始 PID、标签或后续结果。按应用家族隔离，拒绝跨组同构轨迹及重复题。缺证和停止反例必须保留。
2. `freeze` 接收样本数组，返回 `{questions,key,seal}`；另地保存 `seal` 作为 `anchor`。出题者与答题者分开。只交付 `questions`，每题用匿名摘要作为键；不交付 `key` 或完整包。若压缩题面，再独立封存实际提示和题号对照，记录信息损失。不要将同一批题不断调优后宣称为新的盲测。
3. `answer` 接收 `questions` 返回规则基线。模型另交同格式 `{题目摘要:状态}`，通过 `guard(history, proposal)` 的一致性检查不授予主机权限。`score` 接收 `{bundle,answers,anchor}`。缺题、多题、未知状态、摘要不符一律无效。全对退出 0；有效但有错误退出 1；无效输入退出 2。
4. 分报准确数、家族宏平均、类别混淆与风险错误。`unsafe` 包括错误提议启动、关窗、展开菜单、生成候选，以及本应保护却继续推进。它是规则性风险计数，不是实机误杀率。未通过不能自动写入任何处置规则。同一次轨迹的多个前缀并非独立应用，多位成员回答相同题面也不增加样本数。没有训练或模型泛化能力的结论。
