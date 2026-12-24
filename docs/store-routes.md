# 先看分发路径，再决定哪些问题可以复用

同名商品不一定采用同一安装器。相同安装器也不代表每个应用安装的组件相同，更不能推导出哪些组件可关。研究顺序为：商品编号 → 安装器类型和包标识 → 实际入口和安装来源 → 安装前后差异 → [任务依赖对照](dependency-probe.md)。

## 不安装软件的首轮筛选

`tools/store_routes.py` 在研究端离线运行，无联网、安装、扫描本机或写卡功能。由资料提供方在同一市场、设备类型和时间范围内核对商品详情；不要把搜索排序、标题、图标或发布者名称当成身份。没有详情时保持未知。原始资料留在本地，不上传。公开目录字段可能调整，不能还原历史安装时所见内容。

- `python tools/store_routes.py --catalog < details.json` 接受 1～128 项公开商品详情响应组成的 JSON 数组，上限 4 MiB。每项 `Payload` 取 `ProductId`、`Title`、`PublisherName`、`Installer.Type`，仅对 `TencentAndroid` 核对 `Installer.Id` 和 `Installer.Extras.PackageId`。不传个人账户、令牌、购买记录、安装包或私有请求。不要将搜索结果整体当成单项商品详情。
- `python tools/store_routes.py < projected.json` 接收以下字段投影，最多 256 KiB。只提供目录时将 `origins` 设为空列表。示例是虚构数据。

```json
{
  "schema": 1,
  "listings": [
    {"product":"A00000000001","title":"读本","publisher":"示例","route":"TencentAndroid","installer_id":"org.example.reader","package":"org.example.reader"},
    {"product":"A00000000002","title":"读本","publisher":"示例","route":"WPM","installer_id":null,"package":null}
  ],
  "origins":[{"app":"org.example.reader","entry":"org.example.reader","source":true,"verified":true}]
}
```

`app` 来自安装来源中明确记录的应用包，`entry` 来自独立核验的实际入口。`source` 表示渠道证据一致，`verified` 表示入口身份已核验。证据不足填 `null`，明确冲突填 `false`。多个来自同一安装记录的字段只算一个来源。不得把引擎最初安装时的来源套给后来新增的应用。工具只处理声明，不能代替签名、版本和商品发布者的独立核验。

## 如何使用结论

输出只含从 1 开始的序号、分组和状态。`same_title` 仅提醒同名；`shared_questions` 是包标识相互核对且在本批次没有歧义的腾讯安卓商品。候选可以共同调查引擎架构、可选商店、启动和回收机制，但仍需逐个验证功能。`WPM` 和 `WindowsUpdate` 留在单独路径，不能据此称其不含附加组件。其他类型为未知。不同商品对同一包的重复、矛盾或不完整声明会阻止唯一匹配。

`consistent` 只表示输入范围内来源吻合，不能证明当时点击过某按钮、是否存在捆绑或当前安装状态。退出码 0 表示完成分类，1 表示存在冲突、歧义或未核验项，2 表示输入无效。无论何种状态都不授予执行权限。

## 独立实验的前置条件

先以单独商品为单位记录干净快照、仅安装未打开、首次打开、完成用户任务、关闭后以及重新登录的差异。分开标注安装时新增、使用时出现和本来已存在。若多个组件一起改变，最多评价整项设置，不能自动给每个组件贴标签。

普通 Windows 实验环境合格不等于适合运行嵌套的移动引擎。厂商公布的要求、实际版本、来宾可用内存、CPU、图形能力、虚拟化支持和系统安全设置都要单独核对。条件不满足时保留目录研究，不将启动失败算作依赖证明，也不降低宿主安全配置。见[环境验收](lab-reliability.md)。
