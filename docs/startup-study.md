# 登录来源、再现与低成本观察

这是研发与现场核验工具，不是常驻启动管理器。**有登记、实际启动、退出后再出现以及由哪个来源触发，是四个不同问题。** 关闭窗口不一定退出；新出现的实例不继承任何旧审批。以下命令不会登录、重启、打开目标应用、执行登记命令或改写自启动。均需已绑定离线包的构建，未绑定时不加载外部档案。

## 先预览，再核验

- `BTM.exe --catalog-glance` 校验构建绑定的签名包，一轮枚举进程路径，按相对目录和映像建立提示。未取得路径时只记同名疑点。同一目录布局在不同盘上也可能命中，不能据此判断安装归属。`Verified=false`、`Count=null`、`ActionAuthorized=false`；退出码 0 只表示预览完成，零提示不代表已退出。
- `BTM.exe --catalog-quick` 先显示预览，选择一行后「核验选中」。只对选定对象做完整文件身份与实例检查，其余行仍为无权提示；「快速预览」会丢弃当前核验，跟踪场景不要用它代替选中项复查。不会跨刷新缓存可执行结论。原 `--catalog` 和 `--catalog-check` 保持完整核验。若需要同时比较多款，使用完整模式。
- 已核验行的 `LoginHint` 只比较当前用户 Run 中直接命中档案映像的字符串，提示有无参数、是否另有系统偏好或有多条登记。不会读取或展开命令参数作为操作。未匹配不代表禁止自启动。登记命中本身不是文件签名核验；非运行的辅助映像还须单独核对。
- `BTM.exe --catalog-watch <档案ID> <5~300秒>` 仅从完整空基线开始，约每秒采集一次指定目录路径提示。首次提示或到期后重做身份和路径核验并退出。`appeared` 表示末次复核当前有实例，不证明是软件主动启动；`no-confirmed-arrival` 仅表示采样窗口内没有确认出现，不能排除采样间短命实例。`unconfirmed-hint` 包括外卷同名等；`baseline-required` 或 `incomplete` 不可按空处理。观察预算不限制底层系统调用时长。不会在后台反复追清。

## 只读来源调查

在普通用户 x64 Windows、Python 3.12+、系统 Windows PowerShell 下运行：

```text
python -I tools/startup_study.py <受审edition.json> <已独立核对的包SHA256> <盘符字母> <档案ID> ...
```

只使用与受信客户端核对过的包和独立保管的摘要，不能从待检查文件现算现信。此工具不负责验签。覆盖当前用户 Run/RunOnce、机器两视图、相应 Run 的 StartupApproved 参考信息、可读服务和直接执行的计划任务。只统计本地固定盘启动文件夹的未解析条目，不打开快捷方式。不会保存或输出原始命令、参数、用户名和任务名称。PowerShell 子进程返回本机内存中的必要系统字段，只将关联摘要写至 stdout。`image` 是对应档案中从 0 开始的映像序号，目录内未列出的目标仅记 `directory-only`。需要在独占现场核实版本、发布者和实际归属。

解析仅处理无歧义的本机绝对路径。包装器、变量、未引号包围的含空格路径、其他用户及目录外的更新服务都可能漏查。`unparsed` 是未识别的直接命令数，不是目标软件的条数；可解析的包装器也不会递归展开。系统偏好二进制仅作为提示，不声称是稳定 API。禁用任务、手动服务等登记与当前运行状态分别记录。读取失败时保留，不能推导故障或清理成功。参考：[Run 与 RunOnce](https://learn.microsoft.com/windows/win32/setupapi/run-and-runonce-registry-keys)、[任务触发器](https://learn.microsoft.com/windows/win32/taskschd/trigger-types)、[Autoruns](https://learn.microsoft.com/sysinternals/downloads/autoruns)。

## 研究设置与恢复

`BTM.exe --catalog-suggest <档案ID> Settings|General|LoginPreference|Exit` 面向已由操作者带到前台的真实窗口。两次读取 UIA 公开标签与容器，排除密码、编辑、文档和其他进程，不输出控件树、坐标或句柄。只返回允许表内的标签、状态和下一步工具建议。`gap` 只表示需要受控人工核实，绝不自动截图；`review/ambiguous/unconfirmed` 停手。窗口样式和结构只是弱证据，不产生点击权。系统 UIA 调用可能阻塞，工具设 9 秒等待预算。调用者仍需检查实际窗口与后态。应用适配先用结构化语义，再考虑局部视觉，不将业务文本交给模型。

`PreferenceTrial.Review` 对照独立的设置外观、登录登记指纹、版本与用户身份、系统偏好和采样完整性。真实操作需重新授权，优先应用内设置。`dotnet run --project tests/BTM.FieldLab -c Release -- --login-trial` 在独占临时目录内用两个惰性文件模拟限制和恢复，检查冲突和至少五秒间隔的复查；不创建真实 Run 值或执行文件内容。通过只证明观察判据和模拟恢复，不证明实际登录后的效果。生产 `LoginBatch` 仍然拒绝带参数、无引号及超出既有授权的登记。
