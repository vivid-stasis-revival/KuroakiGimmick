# KuroakiGimmick

<img src="https://raw.githubusercontent.com/vivid-stasis-revival/KuroakiGimmick/main/Assets/App/Kuroaki.png" width="200" alt="KuroakiGimmick Logo">

《vivid/stasis》的非官方谱面演出编辑器。你可以在同一条时间轴上编排 gimmick、图片、字幕和窗口动画，边听歌边预览演出效果。

![Version](https://img.shields.io/badge/version-0.2.2_%2F_27.3.5-94cddd?style=flat-square)
![.NET](https://img.shields.io/badge/.NET-10-b5a3e8?style=flat-square)
![Renderer](https://img.shields.io/badge/renderer-SDL3_GPU-94cddd?style=flat-square)
![Engine](https://img.shields.io/badge/engine-C%23_%2B_Rust-b5a3e8?style=flat-square)
![Language](https://img.shields.io/badge/UI-中文_%2F_English-e8a4bd?style=flat-square)

[下载正式版](https://github.com/vivid-stasis-revival/KuroakiGimmick/releases/latest) · [Nightly](https://github.com/vivid-stasis-revival/KuroakiGimmick/releases) · [更新日志](CHANGELOG.md) · [问题反馈](https://github.com/vivid-stasis-revival/KuroakiGimmick/issues) · 	[QQ 交流群（1126160423）](https://qm.qq.com/q/FvPPOa77Kq)

## 功能

| 功能 | 支持内容 |
| --- | --- |
| **谱面与演出预览** | 读取 VSB、VSC、VSM、VSP、SGV 及相关图片、音频和字幕；在 GAME SCENE 中预览 Note、Lane、HUD、判定与演出。 |
| **时间轴编辑** | 编辑事件时间、持续时间、From / To、Easing 和 Proxy；支持吸附、循环试听、时间标记、批量操作、Loop 拆分／合并、轨道排序、撤销与重做。 |
| **图片动画** | IMAGE CANVAS 编辑初始姿态、位置、缩放、旋转、不透明度、关键帧、运动路径与资源替换。 |
| **文字与字幕** | TEXT CANVAS 编辑多行文字、排版、RGB 颜色、对齐、换行宽度及 MOVE / FADE 动画；支持内容时间轴可视化。 |
| **直接场景编辑** | 在 GAME SCENE 双击图片或文本对象并拖动修改 X/Y；提供 Proxy 网格、选择与独立预览。 |
| **原生 gimmick** | 已适配的原生对象、特殊场景、Room FX、Shader、粒子及 Custom / ExtCustom gimmick。 |
| **配置驱动对象系统** | v2 gimmick 定义、可复用行为组件、信号路由、生命周期控制、函数程序和合成管线。 |
| **窗口演出** | 虚拟桌面、真实辅助窗口、部分 ExtCustomGimmick 窗口事件、Proxy 内容绑定与多窗口预览。 |
| **Custom Episode** | 将 `custom_episode` 剧情数据展开到时间轴，配合播放、定位、截图和视频输出进行检查。 |
| **触屏操作** | 单指编辑、双指平移／缩放、可取消的触控操作及防误触处理。 |
| **工程与导出** | 保存 SGV；导出 VSM、VSM + cgmk config、VSP + assets、Chart Folder、Info Card 或 MP4。 |
| **工作区与工具** | 中文／English、界面设置、F1 离线参数文档、轨道说明、跨实例复制，以及命令行检查与渲染。 |
| **Optimization Engine** | Rust 负责部分解析、BPM、音符运动、音频解码及 Timeline 批量计算；保留 C# 兼容路径和诊断开关。 |

## 快速开始

**发行包不含游戏素材。** 完整预览需要自行准备合法取得、版本兼容的游戏资源。

1. 下载桌面版并完整解压 ZIP。
2. 将完整的 `Assets/` 目录放在可执行文件旁，详见[资源安装指南](docs/EXTERNAL_ASSETS.md)。
3. 启动 KuroakiGimmick，打开谱面或已有的 `.sgv` 工程。

桌面版支持 Windows x64（D3D12）、macOS arm64（Metal）和 Linux x64（Vulkan）。Linux 实机兼容性仍待验证。Android 和 iOS/iPadOS 目前为[实验性支持](docs/PLATFORM_ADAPTATION.md)。

## 编辑与导出

- **编辑** · 调整事件时间、缓动和关键帧，在 GAME SCENE 中直接拖动图片和文字。按 `F1` 查看参数说明。
- **预览** · 循环播放选定片段，检查音符、HUD、Proxy 和场景效果。部分原生行为与游戏存在差异，最终效果以游戏内为准。
- **保存** · 默认的 `.sgv` 通过相对路径引用谱面、音乐和曲绘。跨设备分享时，使用 **EXPORT → [SGV Pack](docs/SGV_V2.md)** 打包完整工程。
- **导出** · 支持 VSM、VSM + cgmk config、VSP + assets、Chart Folder 和 MP4。需要一并导出引用的 [MPF 脚本](docs/mpf-compatibility.md)时，选择 **Chart Folder**。

## 兼容性边界

KuroakiGimmick **不会执行任意 GML**，也不完整模拟 GameMaker。

以下内容可能只能部分预览：

- 依赖原游戏内部状态、特定版本或专用场景的逻辑。
- 尚未实现的原生对象、动态实例及特殊回调。
- 与操作系统窗口生命周期强绑定的行为。
- 尚未适配的 Custom / ExtCustom gimmick。
- 部分存在视觉差异的 Shader、粒子及后处理。
- 尚未完成实机验证的移动端和 Switch 行为。

对于原生 gimmick，项目会尽量通过对象定义、原版行为分析、测试场景和渲染回归来改善兼容性。

例如，`fx_glow` 曾经因为混合公式与 GameMaker 的 `bm_max` 行为不一致，导致相同参数下得到不同的视觉效果。

即使一个效果名字相同、参数相同，也不能因此认定实现结果相同。

原版 GameMaker 有时还会使用一些看起来和函数名字不太一致的混合方式。

所以这些东西只能逐项验证。

此外，VSM 行尾 `//` 注释可以被读取，但会产生 warning。将演出送回原游戏之前仍建议移除这些注释。

读取旧谱面时，程序会尽可能保留原始数据格式与元信息，不会为了兼容而擅自将所有数据升级到新版本。

如果遇到 KuroakiGimmick 和原游戏表现不一致，请通过时间轴、SCENE、兼容性诊断、日志及游戏实机进行对比。

然后报告问题。

**游戏本体说了算。**

## 问题反馈

欢迎通过 [GitHub Issues](https://github.com/vivid-stasis-revival/KuroakiGimmick/issues) 报告 Bug、提出功能建议或反馈兼容性问题。

提交 Bug 时，建议包含：

- 使用的程序版本、Build 或 Commit SHA。
- 操作系统及相关硬件信息。
- 可以复现问题的具体步骤。
- 预期行为与实际行为。
- 有关截图、录屏或日志。
- 必要时提供不含私有游戏素材的最小复现工程。

如果问题只在某个谱面或特定 gimmick 下出现，也请说明相应的事件和参数。

这些信息能帮助更快地区分解析、事件求值、GPU 渲染、输入处理和平台兼容性问题。

尤其是日志。

一句「程序卡了」当然也是一种反馈。

只是它距离能够定位问题，中间通常还差不少东西。

## 游戏资源与许可证

公开仓库中的 `Assets/App/` 只包含 KuroakiGimmick 自身使用的图标等应用资源。

游戏图像、音符皮肤、音频、谱面和演出素材应由用户自行准备合法取得的本地副本。

KuroakiGimmick 与《vivid/stasis》开发团队不存在官方隶属、合作或背书关系。

项目源码采用 **WTFPL（Version 2）**，完整协议见 [LICENSE](LICENSE)。第三方组件、字体和游戏内容仍遵循各自的许可证与版权要求，详见 [第三方声明](THIRD_PARTY_NOTICES.md)。

仓库公开不等于所有依赖素材都可以随意再分发。

这件事最好不要等到发布资源包之后才想起来。

---

## 特别感谢

### [Dawn Hisomeru](https://github.com/DawnHisom3ru/)

感谢提供的大量**鬼点子**、早期测试反馈，以及关于 Editor 的各种意见和建议。

很多东西能变成现在这个样子，大概有一部分责任确实得算在这里。

### [Bingshuang412](https://github.com/Frollsy)

感谢提供 `custom_episode` 以及更多 gimmick 的**设计思路与方案**，以及开发过程中的 Bug 反馈、使用意见和功能建议。

### vivid/stasis 交流群

感谢所有用过 KuroakiGimmick、提出建议、帮忙测试、踩过边界问题，以及把程序炸掉之后还愿意回来提供复现步骤和日志的人。

这些反馈真的帮了很多。

尤其是那些附带详细复现步骤、截图和日志的问题。

虽然有时候拿到日志之后，依然需要花很长时间才能搞清楚到底发生了什么。

不过至少有了开始调查的地方。

### GPT-6 Astra、Claude Opus 5、GPT-5.6 Sol

感谢在开发、调试、研究、设计，以及大量脑暴过程中提供的帮助。

**AI 真的太好用了，你们知道吗。**

至少在它们没有非常自信地调用一个根本不存在的 API 的时候。

### DawnGPT

感谢一路提供的各种鬼点子、技术建议、设计反馈，以及 KuroakiGimmick 开发过程中的支持。

有些建议乍一看确实挺离谱的。

然后认真分析了一下，发现居然真的可以实现。

当然，也有一些建议在听起来非常合理的情况下，让本来就不太简单的代码变得更加复杂。

但至少最后通常都能解决。

通常。

### vivid/stasis

感谢 hajimeli 以及参与制作《vivid/stasis》的开发者与创作者。

KuroakiGimmick 是独立的非官方社区项目。《vivid/stasis》及其游戏内容的相关权利归各自权利人所有。

---

最后，也感谢所有在 KuroakiGimmick 还没完全准备好的时候，就敢点开它的人。

从最开始只能勉强预览一些谱面，到现在有了时间轴编辑器、场景渲染、原生 gimmick、Optimization Engine，甚至六个平台的构建产物。

事情的发展速度已经有点超出最初的预计了。

当然，这不意味着程序已经没有 Bug。

只是意味着现在有更多的平台可以遇到 Bug。

不过没关系。

至少程序炸掉以后，我们通常还能得到一份日志。

**通常。**
