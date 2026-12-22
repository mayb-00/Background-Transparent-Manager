# 澄境 · 光学玻璃设计研究

这是独立离线原型的设计预览，不是当前 Windows 客户端。应用名称、趋势、偏好和观察记录均为虚构示例。原型不读取系统状态，也不执行管理操作。

## 浅色总览

![浅色总览，右侧玻璃环围绕浅色核心，左侧直接展示正在运行的应用数，下方区分前台、仅后台和未运行。](images/optics-day.webp)

先回答「有几款在运行，其中几款只在后台」，再显示应用、进程和私有内存。启动限制是否正常是另一个问题。玻璃集中在主视觉和导航，表格文字不覆盖折射高光。

## 深色总览

![深色总览，深蓝色基底与单独布光的玻璃主体。](images/optics-night.webp)

同一构图重新布光，而不是反转浅色。主题变化不改变操作位置或状态含义。图表展示模拟历史；正式实现须区分瞬时快照、缺测和有时间范围的历史，不为填充界面生成趋势。

## 行为知识库

![四款虚构应用的知识卡，分别展示版本、观察次数和建议。](images/optics-book.webp)

每张卡片独立说明版本与观察结果。看到组件仍在运行，可能只是同步尚未结束。观察建议不是处置许可。原型的安静模式开关只演示交互，正式产品必须保留逐应用核验、授权范围说明与撤回。

## 制作与参考

- Blender 4.5 LTS / Cycles：原创玻璃环、核心和四枚虚构应用图标；Krita 5.3：分层合成工程和输出核对。三维渲染在设计阶段完成，预览使用静态资源。
- 材质与信息层级参考：[Apple 设计介绍](https://www.apple.com/newsroom/2025/06/apple-introduces-a-delightful-and-elegant-new-software-design/)、[Microsoft Acrylic](https://learn.microsoft.com/en-us/windows/apps/design/style/acrylic)、[Mica](https://learn.microsoft.com/en-us/windows/apps/design/style/mica)、[Blender Fresnel](https://docs.blender.org/manual/en/4.5/render/shader_nodes/input/fresnel.html)、[W3C 文字对比度](https://www.w3.org/WAI/WCAG22/Understanding/contrast-minimum.html)。参考不代表通过完整无障碍验收。
- 棚拍环境：[Poly Haven](https://polyhaven.com/hdris/studio)（CC0）。功能线形图标：[Lucide](https://lucide.dev/) 0.545.0（[ISC / MIT 声明](lucide-notice.txt)）。未发布参考图库、第三方软件或本机工程。
