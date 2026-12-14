# 后台透明管家（BTM）

让应用在用户需要时运行。第一版只做联网 Windows 下的抖音：开机不自行启动，主动打开能正常使用，明确退出后不留已知后台组件，并可撤销管理。按应用管理，技术详情只读，不做逐文件开关。

**[项目方案 v0.2](docs/roadmap.md) · [M1 扫描](docs/m1.md) · [M2 启动管理与恢复](docs/m2.md)**

路线：只读桌面 Demo → 启动管理与恢复 → 主动启动和退出闭环 → 可选登录守护。当前为 M2 实验预览。公开构建只读，`--example` 可在内存中演示接管与撤销。真实写入仅限单独构建的实验版和核准的虚拟机，尚未通过重启验收。历史实验记录不是发布承诺。目标是免费、框架开源，正式应用知识库独立维护且不公开；开源许可证待选。

## M2 桌面预览

Windows 11 x64，.NET 10 SDK（版本见 `global.json`）。在项目根目录运行：

```powershell
dotnet test BTM.slnx -c Release
dotnet run --project src/BTM.App -- --example
# 构建无需另装运行时的本地目录（使用新目录，不覆盖旧包）
.\tools\publish.ps1 -DirectoryName BTM-Example
.\artifacts\BTM-Example\BTM.exe --example
```

`--example` 为明确标注的合成演示，不扫描本机。点击「开启管理」再点击「解除管理」，可看到示例启动配置变化和恢复，关闭即丢弃。真实扫描需要在 EXE 旁放置 `rules/app.json`，可参考 `samples/example.json` 自行编写，或构建时指定 `-RuleFile`。双击 `BTM.exe` 启动，F5 刷新，选择一行查看证据，关窗即退出。缺少规则时提示错误，不自动退回演示。`--report` 将一次性扫描结果写到重定向的标准输出（含本机路径及 PID，不要公开）。

仅核对指定的卸载记录、常用安装位置、当前用户 Run、计划任务、服务及同名进程。按路径和本地 Authenticode 签名核验身份，不联网查吊销状态。入口状态是当前配置，不保证实际触发；未计入组件不等于不存在。仅用于帮助用户理解，不作为修改系统或结束进程的授权依据。

## 只读实验工具

Python 3.10+，仅标准库。运行合成数据测试：

```sh
python -m unittest discover -s tests -v
```

复算实验室采集器的单个或多个快照（示例路径为虚构应用）：

```sh
python tools/snapshot_totals.py --root 'C:\Apps\Example' capture.json timeline.json
```

该工具按安装目录和服务 DLL 路径做离线归属统计，不根据命令行关键词计数，不验证运行时身份，不能授权任何管理操作。WS 含共享页，私有提交量不是物理内存；二者均不是实际可释放内存。仅对输入快照负责，无法证明采集完整。

## 工作区边界

Git 仅纳入已审查文件。新增模块需同步更新 `.gitignore` 白名单并检查暂存差异。`artifacts/`、本机环境记录、私有知识库、旧脚本、恢复备份和安全排查材料保留在本地，不随框架交付。Git 忽略不是加密或备份；不要直接打包整个工作区。发布前另行检查许可、提交身份和历史内容。
