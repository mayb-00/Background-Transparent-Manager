# 从 Windows 主程序到原生设置位置：只读研究第一版

这是研发命令行，不是桌面常驻服务。给出一个经授权、可信且静止的本地安装入口和 1–10 个公开的设置位置问题。输出待复核的 `knowledge.json`。候选不等于已确认的真实界面、当前值、修改效果或正式适配；不会启动目标、入库、修改偏好或给模型系统操作权。

## 在仓库根目录运行

普通用户、Windows、Python 3.12+、pywin32、已安装可信的 Swarm MAX 和 Pi/OpenAI。Windows 前台补证另需 psutil。请用可信的本地仓库、解释器、依赖、空输出目录名和无链接的本地工作父目录。不要对下载目录、可写私人混合目录、用户配置、未审二进制、未知安装包或不可信项目运行。不要在问题中放账号、个人路径、业务数据或实际文档名。

准备 UTF-8 JSON 文件 `questions.json`，例如 `["文件列表里想显示网格线，应该找哪里？","在哪里设置 Windows 桌面图标的间距？"]`。先只做本地预览（示例使用 PowerShell）：

```powershell
$entry = 'C:\Program Files\7-Zip\7zFM.exe'
$job = 'artifacts/demo-one'
New-Item -ItemType Directory -Force artifacts/Swarm2 | Out-Null
python -B -X utf8 -m tools.study_research $entry $job --questions questions.json --preview artifacts/disclosure.json
```

预览无需模型，不访问网络。预览文件列出本次可能发送的材料上界，包括候选、菜单、公开资源路径、关联键、结构上下文、问题和可选补证范围。只允许已审核为可供外部模型研究的公开材料。字符过滤不是脱敏。预览不需要标注、选证据、给答案或修改文件。确认允许后，在同一环境用预览打印的摘要运行：

```powershell
python -B -X utf8 -m tools.study_research $entry $job --questions questions.json --allow-model <预览SHA256>
python -B -X utf8 -m tools.study_research $entry $job --verify <研究结束打印的知识包SHA256>
```

用实际值替换尖括号和内容。摘要应独立保留。复核只重读本地材料、重建任务、核对回执和重算结果，不重发题目、不联网、不复现历史前台状态。版本、资源或程序变化可能导致拒绝；请另建研究，不覆盖已有记录。入口身份是固定文件版本及字节摘要，不自动验证发行者。`--root` 必须指向本工作站同一个可信的 Swarm 调度父目录。外部模型使用已配置的本机 Pi，仅 text、无工具、OpenAI、medium，不读取或传递密钥。只在受信任环境使用；工作目录不是安全沙箱，摘要及进程编号也不是抗恶意伪造的签名。

## 调查过程与结果

1. 以数据文件方式读入口的 Win32 菜单、对话框资源。对静态资源常见子目录进行有界枚举；在普通 ZIP 或前置目录 JAR 内查找设置相关的 Fluent 标签与同包 JS/MJS/XHTML 引用。候选保留文件、资源号或键、页、原文和摘要。没有匹配的结构材料就停答，不用猜测补足。
2. 两位独立调查员分别对每道问题选取至多五处待深入核实的证据。按选取结果补取上下文：菜单与相邻控件，或引用页、行号和附近的键。另两位成员不看此前的个人判断，独立核对位置。逐题限定可引用行，行号或路径有分歧不采纳。只统一常用路径分隔符与两侧空白，不用模糊匹配消除分歧。
3. `result.package.questions` 与 `answers` 同序。`candidate` 的零基 `index` 对应 `rows`，`location` 是模型译述的路径，`reason` 为第一位复核员的理由，原始双答都在 `trace`。`stop` 是证据不足或超出范围，`conflict` 是冲突；没有候选不证明不存在设置。`result.inspected` 与 `context` 同序。`action_authorized=false`、`review_required=true`。同一行和路径仍可能共同出错，入库前必须另核。重放能验证同一批证据和回执如何得出结论，不能证明语义真值。
4. 如果已另行批准，预览和运行均可传同样的 `--approved-url`（最多两个事先审过的完整公开 HTTPS 文档地址，不由模型拼接）或 `--observe-approved labels.json`（公开固定标签数组，只匹配已获准、已在前台的同一程序普通 Win32 单选或复选控件）。公开网页摘录会发送给模型，须事先批准页面内容及其变化风险。网络环境、焦点、权限、控件类型等会限制补证。这两个可选适配器只做过模拟验证，不是自主网页搜索器或全界面导航器，不能独自建立证据行。首轮评测没有使用这两个参数。

后续交付见[独立复核、知识入库与版本核对](study-library.md)。

## 第一版的验收边界

两款现有安装此前没有在见微做过本题的设置适配。先由独立出题者从原生资源另行构造静态位置真值、封存题面与评分规则；工程成员知道技术格式，不拿题目和答案。开发期间根据格式做了解析器，样本本身不是对开发方保密的随机留出。只对**题目和答案隔离、入口运行时无指路**作出声明；不是未知格式零样本能力。题库从可观察的设置中抽取，覆盖率不可外推。首次判定后另查同版公开源码。两款各三正题、两越界题；全部六个位置匹配，四个越界均停答。之后增加逐题证据约束、路径一致性和外发预览，重算原回执未改变结论；新题仅计回归。

| 应用 | 原生位置及证据示例 | 明确不推断 |
|---|---|---|
| 7-Zip File Manager 24.09 | Tools → Options → Settings → Show grid lines；另有 7-Zip 页级联菜单、Language 页语言选择。[选项页注册](https://github.com/ip7z/7zip/blob/24.09/CPP/7zip/UI/FileManager/OptionsDialog.cpp) | 不保证中文语言包可用，不能由应用语言推出 Windows 语言 |
| Firefox 162.0.2 | 设置 → 无障碍 → 仅缩放文本；另有主页与启动、语言页。[同版配置](https://github.com/mozilla-firefox/firefox/tree/240969af5975604545e2a230c17bcb3868808f45/browser/components/preferences/config) | 不保证当前状态、策略可用性、词典已安装或具体交互层级 |

参考 [Windows 对话框模板](https://learn.microsoft.com/windows/win32/dlgbox/dlgtemplateex)、[Gecko 归档布局](https://github.com/mozilla-firefox/firefox/blob/FIREFOX_128_0_RELEASE/python/mozbuild/mozpack/mozjar.py#L441-L448)。仅解析有界子集，不解释执行脚本；引文出现不保证运行时启用，动态生成、缺失翻译、完整语法、同名多义、压缩格式差异或材料预算耗尽可能漏检、冲突、停答或拒绝。未支持的方法必须另行验证，不能用旧样本的修复回归冒充新成绩。
