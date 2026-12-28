# 更新日志

版本以 `KuroakiGimmick.csproj` 为准。16.2 及更早的开发记录可通过 Git 历史查看。

## v0.2.2 / 27.3.5

- 更新 KenomaGMK 至 `f36084b`，改进 CGMK 1.15 的时间轴、VSP 遮罩与混合模式兼容性。
- 修正曲绘半透明合成、Glow 历史回放、房间滤镜时钟及扭曲采样，统一预览与并行导出的渲染行为。
- 对齐 6222 的背景遮挡、Proxy 透明度与无残影时的帧内采样，修正音符半像素定位和判定粒子的衰减与绘制顺序。
- 统一场景合成、轨道与音符绘制、HUD、剧情叠层和 SDL3 批次提交，修正曲绘与特效的绘制顺序。
- 新增 CGMK Proxy 合成兼容选项，默认采用 Draw_74，也可切换为独立合成器。

## v0.2.2 / 27.3.4

- 将判定表现与粒子系统、轨道光效、Playfield 层级与 Gimmick 渲染决策以及 Native Feedback 跨帧回放状态完整迁入共享引擎 KenomaGMK（`d3b67b9`），宿主仅保留资源管理、批处理与 GPU 提交。
- 精简 CLI `--help` 输出，隐藏内部测试、冒烟检查与夹具命令说明。

## v0.2.1 / 27.3.3

- 安全更新：使用 .NET 10.0.16 重新构建，修复 JSON 和 ZIP 处理的拒绝服务问题（CVE-2026-136570、CVE-2026-133285）。
- 桌面发布包更新至 FFmpeg 9.1（CVE-2026-154752）。请替换完整安装包；如通过 KUROAKI_FFMPEG 指定了外部程序，也需单独更新。

## v0.2.1 / 27.3.2

- 支持 CGM Legacy200：界面（`uimode`）、4 号音符皮肤（`changeskin`）和背景粒子（`bgparticles200`）可独立切换，支持倒拖与导出。[可选素材安装](README.md#cgm-legacy200可选)。
- 更新 KenomaGMK 至 `ec48fde`。修复原版演出在变速点选错 BPM 导致的动画时长偏差，以及 Extendnova、Libertia 等场景的 CG 噪声采样。
- 修正 Story / Rhythm 切换、判定与 HUD 显示、Angelstar 棋盘效果和 STARCRASHERS 高清场景。预览分辨率随实际面板大小调整，分开标明高清 CG、场景和预览尺寸。
- 新建字幕可绑定已有动画，支持修复失去关联的字幕轨道。
- 从本地 Assets 打包 KenomaGMK 时包含曲目 ID 索引和音符裁剪、原点数据。游戏素材仍需单独准备。

## KuroakiGimmick 27.3.1 — 生日快乐Kuroaki。

- 默认使用轻量 SGV，内置 VSM、VSP、CMPF 及图片资源，不再生成 .kuroaki 文件夹。
- 支持图片复用、导出自动去重及同名冲突处理。
- 支持覆盖原始 VSM，自动备份。
- 支持 OBJ 切换及自定义 Gimmick 名称。
- 优化 EnhanceAuto
- 修复自定义难度等级、Image Canvas、星星特效及 Times 渲染问题。
- 更新 KenomaGMK。

## v0.2.1 / 27.3

- 新增可选的 **EnhanceAuto**。按 6222 的判定窗口安排四键输入，处理宽键、长条和地雷冲突。设置页显示五档判定统计，`--inspect --enhance-auto` 可定位降档音符。默认仍使用全完美预览。
- 支持在 `Assets/HitSound` 中添加 Ogg / WAV 打击音，附带原创合成示例 `Note 1.ogg`。打击音量、长条节拍音和轨道光柱透明度可单独设置，预览与视频导出使用同一份按键时间表。
- VSC、VSB 及 SGV 工程支持负长度 Hold。保留原始头尾和反向条身，在第一列时间按一次结算头尾，不再提前触发尾判或丢弃音符。
- KenomaGMK 支持 CGMK `resetscrollspeed`，统一编译时间轴和逐步执行时的滚速重置行为。
- 修复 iOS 导出把系统 `/var` 路径误判为链接的问题，保留对源文件覆盖和链接重定向的检查。移动端版本显示不再附加提交哈希。
- 同步公共渲染管线，调整谱面图层、背景合成、字幕与命中特效的绘制顺序。

## v0.2.0 / 27.2

- 修复 `fx_red` 跟随 `curcolor` 动态染色时音符保持白色的问题：传入 `0..255` 范围的 `g_TintCol` 与原版保持一致。
- 修复 `Angelstar` 等在开启 `barrel`/`abx`/`aby` 时后处理呈现分辨率回退到 `320x180` 的问题；修复 `Astellion` `holdoverlay` 因 `framesPerSecond: 1` 轮播导致的每秒闪烁。
- 修复 `uhnoise` 渲染差异（更新 `sp_noise2` 为原版 Texture Page 资源）；新增图片画布实时逻辑坐标显示与 `Ctrl/Cmd+Shift+C` 复制鼠标坐标快捷键；重叠片段自动分行默认改为关闭。

## v0.2.0 / 27.1

- 修复 Renatus 等谱面的粒子光晕透出曲绘暗纹：未设置 `JACKET_GLOW` 时按 6222 原版先做曲绘乘色，再生成背景辉光；显式配置仍生效。
- SAVE / SAVE AS 默认写入可继续编辑的 `.sgv.json` 和配套的演出源，不覆盖原谱。EXPORT → SGV Pack 可单独导出包含已应用改动的可移植 `.sgv`，不会切换工程或清除未保存标记。
- SGV 打包进度改在左下角显示。保存时可以继续编辑、播放和撤销；磁盘写入点击保存时的快照，之后的修改留待下次保存。
- 最近打开列表和原生菜单从 `.sgv`、`.sgv.json` 读取曲名、曲师、难度与等级。
- 对齐 6222 原生房间的 Glow、Posterize 与对象 shader 顺序；CGMK 公共量化和回退量化仍在场景 shader 后执行。修复无私有曲绘资源时的 CI 透视回归。

## v0.2.0 / 27.0.2

- 修正以 `!` 开头的演出名被当成音乐控制别名的问题：保留源码，不执行跳拍、变速或创建轨道。
- 时间轴 SOURCE 支持直接编辑 CGMK 配置 JSON，与 VSM/VSP 一起应用、撤销和导出；ADD GIMMICK 列表新增可拖动滚动条。
- 自定义 proxy 支持 `NEW_PRTRX_CALCULATION` 的角度制透视和 `prtrD` 物距；修正添加窗口把 `prtrX`、`prtrY`、`prsy` 错判为 GLOBAL 的问题。`slash_anycol` 采用 RGB，不再读取已移除的 `col_convertion`。
- 纳入 iOS 着色器符号导出、启动时 ZIP 导入修复，以及 macOS NativeAOT 打包的 SDK 选择修复。

## v0.2.0 / 27.0.1

- Android 和 iOS 在没有预烘焙包时可直接从 GLSL 编译着色器；修复内置渲染器启动时因缺少 `.kgms` 而退出，自定义歌曲不再需要先在桌面烘焙。

- 新工程使用单文件 `.sgv`。打开旧工程后可以迁移 `.kuroaki/projects/` 的编辑源，保存后可独立搬移、重开和导出。
- MPF 编辑使用私有工作文件。工程保存支持后台压缩、取消、读回验证和历史备份。设置新增「极限工程压缩」。
- 新增 SGV 生命周期、资源选择、USTAR/PAX 安全边界和超大文件流式回归。见[格式说明](docs/SGV_V2.md)。

## v0.2.0 / 27.0

- 内置 Shader 与图形管线改为启动预热：Canvas、场景、RoomFX、烟花、Greenleft、Proxy Guides 与编辑器时间轴在构造期创建固定 Shader；Basic 与实例化音符按 RGBA8/交换链格式预热实际混合组合。动态对象 Shader 仍按需创建并单独分类。
- 桌面、Shader Baker、测试、公共 KenomaGMK 库与辅助工具统一升级到 .NET 10（`net10.0`）；Android/iOS 保持 `net10.0-android` / `net10.0-ios`。
- CI 不再构建或发布 Nintendo Switch NRO；`platform/switch` 代码保留，供手动构建与后续运行库验证。
- 恢复窗口设备的 `SDL_SetGPUAllowedFramesInFlight(Handle, 2)`，保持双帧在途、输入延迟与 GPU 排队行为。
- 发布包的 `ThirdParty` 只复制分发文件，排除 `KenomaGMK` 子模块源码及 `bin/obj/target/.git`；桌面资源包新增 `desktop` 模式，可烘焙 `KenomaShaders`。
- 启动完成后通过实际计数确认内置 Shader 转换、GPU Shader 创建与管线创建均为 0；KG macOS ARM64 NativeAOT 成品已实际运行并完成 45 秒场景快照对照。
- 应用版本为 `v0.2.0 / 27.0`，构建序号 `2700`，同步桌面及移动端版本信息。
- 已知：完整 Regression 仍在既有的编辑器备份路径断言处中断，与本次 Shader 改动无关；Android 本轮产物未签名，iOS 为 ad-hoc 测试包。

## v0.1.5 / 18.5

- 对齐 Custom Gimmicks 1.14.2（上游 `3f298e9`）：MPF 支持 `struct_create/get/set/exists/get_names`、结构体引用与缺失字段的 `undefined`；`array_push` 原地修改并返回 `undefined`，`get_game_var_instance` 必须填写实例编号。
- 修复添加 `changeskin` 没有启用 `ENABLE_SKIN_CHANGE`：配置与事件一起撤销/重做；事件面板可开关已有谱面的换肤。预览读取未保存配置，保存重开优先使用工程指定的 CGMK 配置，VSM + config 和 Chart Folder 导出保留开关。
- 旧式字幕 `textcolhex` 按 1.14.2 使用 RGB，不再受已移除的 `col_convertion` 影响。补充脚本重建重置、文件重载及换肤保存/导出回归。
- Release 构建、202 项 MPF/CGMK 专项检查及 SDL/Metal 界面与字幕像素检查通过；未进行游戏本体实测。旧全量回归中的备份路径断言在未修改的 18.4 源码上同样失败。
- 应用版本为 `v0.1.5 / 18.5`，构建序号 `1850`，同步桌面及移动端版本信息。

## v0.1.5 / 18.4

- 补齐 MPF 的 `song_speed`、`cpos`、`op_autoplay` 和 `gamefps` 读取；执行预算随预览帧推进补充，避免长时间运行误报，同时保留死循环保护。
- 修正图片时间偏移和缩放的计算，避免图片之间相互影响；支持 `imgxb`/`imgyb`，修正 `imgscaleytime` 计算优先级。
- 接入 `!jumpto_beat`、`!playspeed` 兼容别名，保留源文件写法，遵守音乐控制配置开关，并复用播放及导出路线。
- 汇总 CGMK 1.14.1 适配、Rust 警告清理、编辑器预览工具栏边界修复、统计卡背景按原生像素分辨率绘制，以及 Android 文件导入和 iOS 原生文件选择器修复。
- 更新 tips；项目许可证改为 WTFPL，保留第三方许可声明。
- 本地 155 项回归检查通过；Metal GPU 同刻截图验证图片位置修复。离线预览仍不模拟真实玩家输入和判定，移动端及 Switch 真机验证边界保持不变。
- 应用版本为 `v0.1.5 / 18.4`，构建序号 `1840`，同步桌面及移动端版本信息。

## v0.1.5 / 18.3.2

- 优化大谱面的加载与内存：VSM 分块读取、原生输入快照、紧凑区间索引、批量编辑查询缓存和清洁快照比较，减少整文件副本及重复扫描。
- VSC 对重复行共享解析结果；经过全文字节验证的重复区块使用紧凑序列传输和批量展开，保留全部记录、同刻顺序、长条和扩展字段。macOS 在支持时使用独立克隆快照，其他磁盘保留分块复制回退。
- **设置 → Video 新增默认开启的 STACK LIMIT**：范围 **16–1024 层**，默认 **256**；普通点击加减 **64**，按住任一 Shift 点击加减 **16**。立即生效并保存，恢复默认重新开启并设为 256。
- 极端重复堆叠的预览音符、命中特效、长条节拍特效和编辑器时间轴按所选层数绘制；修改层数无需重扫整张谱面。源音符、计分及完整精度导出保留全部记录，深层透明叠加的预览细节可能不同。
- 计分数据直接构建最终数组，减少中间副本；FPS 显示按实际经过时间平滑，避免长时间卡顿后仍保留过高的旧读数。
- 增加解析等价性、可调层数、设置持久化和 GPU 预览验证。1 GiB 重复谱面（三轮本机对照）的解析中位数从 5.19 秒降至 1.74 秒；这是特定重复输入的结果，完整打开仍包含索引、计分及资源加载。详见 `docs/PERIODIC_VSC_PERFORMANCE.md` 和 `docs/DENSE_PREVIEW_PERFORMANCE.md`。
- 应用版本为 `v0.1.5 / 18.3.2`，构建序号 `1832`。

## v0.1.5 / 18.3.1

- **桌面视频导出默认使用最多可用 CPU 逻辑核心数的并行渲染线程**（最低 1）；线程上限从「CPU 逻辑核心数减 2」调整为全部可用逻辑核心。设置中的减号仍可降至单线程，`--render-workers N` 可手动覆盖。已保存的用户线程设置继续保留；全新设置及“恢复默认设置”采用最大值。
- Windows x64、macOS ARM64、Linux x64 的 CI Release ZIP 自带 SHA-256 校验的 FFmpeg 可执行程序；保留现有独立进程视频编码与音频解码，不改为 libav DLL/dylib 调用。CI 对 libx264 + AAC 执行真实 MP4 编码测试，随包附带二进制来源与 GPL 许可文本；移动端和 Switch 不变。
- 添加无窗口渲染线程默认值/设置持久化回归检查 `--render-workers-default-test`，在桌面 NativeAOT 发行产物中运行。最大并行数会增加 GPU 上下文、显存和 CPU 占用，遇到瓶颈可手动降低。
- 应用版本为 `v0.1.5 / 18.3.1`，构建序号 `1831`。

## v0.1.5 / 18.2.1

- 导出期间 FPS 面板显示实际平均导出吞吐量（送入编码器的帧数／实际耗时），不再混用受窗口垂直同步影响的预览刷新率。
- 桌面端“设置 → 导出”新增可调渲染线程，上限为 CPU 逻辑核心数减 2（上限最低 1，默认 1），CLI 支持 `--render-workers`。每线程独立 GPU 设备和场景状态，按序输出、有界缓存；保留未保存编辑与反馈效果，取消或失败时清理工作线程和临时视频。增加 `--parallel-export-test` GPU 回归。
- 桌面端在“设置 → 编辑器”新增默认关闭的“解除谱面大小限制（不推荐）”：使用中英文风险消息框，必须勾选确认后才能开启；统一解除谱面、VSM/VSP、编辑源码、相关资源及 Rust 数据包的人为大小保护。移动端和 Switch 不显示此项且始终保留限制，格式/溢出与运行时可表示性校验不受影响。
- 普通 gimmick 可按全局/Proxy 合并轨道，同拍、同时长、同缓动事件作为组块编辑；可展开原通道或切换逐条事件视图，原始事件顺序与内容保留。
- Global 组默认展开，子轨道沿用原先核心轨道/文档顺序，并支持组内独立拖动排序；手动顺序随工程保存，支持撤销/重做，不改变源事件顺序。
- 展开 GMK 分组时默认隐藏标题行的汇总片段，保留标题与折叠按钮；可在“设置 → 编辑器”开启汇总显示，折叠时始终显示汇总。
- 新增 VSM/VSP 多行源码编辑器：独立草稿、光标选择、复制粘贴、草稿撤销/重做；应用两份源码是一项可撤销操作，取消不修改工程。
- 修复 #50：fish 在最终呈现/视频输出分辨率执行，保留低分辨率源画面的像素风格，避免把扭曲后的曲线再次按低分辨率放大。
- 流速使用游戏设置单位：默认 10.0，范围 1.0–20.0；点击 ± 每次调整 1.0，Shift＋点击调整 0.1。调整时直接更新轨道，保留播放和编辑状态。
- 侧栏新增即时整段时间轴偏移：正值延后画面，不重建会话；保存工程、预览和视频导出共用该偏移。
- 修复设置页工作流卡片高度不足、性能标签被按钮遮挡的问题，调整中英文布局。
- 多个图片 gimmick 可共享同一图像，包括重复导入的相同内容暂存副本；保存/导出保留所有引用，仅输出一份同名图片。导入暂存也保留原文件名及扩展名大小写，不添加文件名前缀或 SHA。
- 启动缺少必需素材时显示 `WHERE R U` 中英文警告，确认后退出；修复六处 C# 编译警告。
- 新增 fish GPU、共享图片导入/保存/导出和即时流速回归检查。

- 应用版本为 `v0.1.5 / 18.2.1`，构建序号 `1821`。

## v0.1.5 / 18.2

- 触屏编辑：单指沿用鼠标式编辑，双指支持时间线／图片平移与缩放、文字缩放，并过滤 SDL 重复生成的鼠标事件。双指手势结束前，剩余手指不会重新触发编辑。
- 修复双击空白时间线后加入第二指仍误插入片段的问题：触屏双击延迟到抬指提交；第二指、移动、失焦或系统取消会丢弃待提交操作，保留文档及撤销／重做历史，文档替换或修改后不会提交旧操作。普通鼠标双击仍在按下时插入。
- 导入 Android、iOS/iPad 与 Switch 平台入口和资源安装流程；私有游戏素材不随仓库或构建包分发，需用户自行安装。Switch 使用固定版本 NroForge 构建 NRO。
- Actions 自动构建 Windows x64、macOS arm64、Linux x64、签名 Android arm64 APK、未签名 iOS arm64 IPA 与 Switch NRO；六个平台全部成功后才发布默认分支版本。
- 保留 18.1.1 的 v2 原生对象定义、行为与渲染支持，修复旧 Nightly 搭配 18.1.1 素材时拒绝对象定义的问题；发布包执行 v1/v2 定义兼容性检查。
- 新增 `--smoke-touch-ui`，覆盖双指取消、两种抬指顺序、移动／失焦／系统取消、文档变化、撤销历史及鼠标双击回归。触控验证使用合成 SDL 事件；iPad／Android 真机多点触控和 Switch 实机验证仍待完成，移动端／Switch 属实验性支持。
- 应用版本为 `v0.1.5 / 18.2`，构建序号 `1820`。

## v0.1.5 / 18.0.1

- 热修复：文档代码块未填写语言名时使用空标签，修复打开 F1 默认首页时的空引用崩溃；回归检查覆盖真实 JSON 反序列化的缺失／空值字段。
- 修复 F1 文档把 Markdown 表格、反引号和粗体标记直接当正文显示的问题：识别被拆为多个段落的官方效果索引表，按行内代码、粗体、强调及删除线排版；保留代码中的运算符、转义和原始标识符。
- 多列表格为长说明预留更多宽度，窄窗口按字段堆叠显示；代码与长标识符按字素安全折行。表格条目跳转、页面目录和代码原文复制继续有效。
- PR 网格开启时可双击轨道参考区域选中 Proxy；普通双击保留图片／文字优先级，Shift＋双击可穿透选中 Proxy。按显示帧、绘制层级与遮盖求值，隐藏、完全遮盖和退化的轨道不参与命中。
- 增加 `--reference-layout-test` 和 `--proxy-pick-test` 无窗口检查，分别验证文档库的多种宽度布局与 Proxy 命中／输入优先级。
- 应用版本为 `v0.1.5 / 18.0.1`，构建序号 `1801`。

## v0.1.5 / 18.0

- CI 修正：Rust Engine 检查只构建 Windows/macOS；CPU 回归使用不依赖本地曲绘目录的 fixture，并规范化 Windows 暂存图片路径。NativeAOT 发布包已包含 Rust 动态库，现补齐引擎指南、依赖许可证及明确的打包摘要。
- 修复 Rust/C# 的 VSM 行尾 `//` 注释解析：元数据、事件、mpf 标记与函数均可读取，保留源行并给出一致 warning；进入原游戏前仍应删除注释。
- VSC/VSB 在分配输入缓冲区前检查 128 MiB 文件限制；Rust 解码没有扩展字段的音符复用 `Note.EmptyExtra`，恢复大谱面空字典共享。
- 移除托管 BPM 包解码残留的 2,000,001 段限制，按包字节数检查数量；Rust BPM 输出仍遵守 512 MiB 包预算。
- 对齐 README、当前引擎/ABI 文档和默认 `auto` 说明，补全 CLI 引擎开关及四项自测；添加 Symphonia 依赖/许可证说明，发布包附带引擎指南。
- 增加行尾注释、换行格式、提前拒绝超大文件和超过两百万 BPM 变速点的回归；CI 在放置原生库后运行完整 CPU 回归，Windows 构建脚本补齐 Timeline 自测。
- 修复 Release 发布链路：`publish-mac.sh`、`publish-win.sh`、`publish-aot-mac.sh`、`publish-aot-win.sh` 和 `publish-windows.ps1` 现在对目标 RID 编译并打包 Rust Optimization Engine 动态库。
- NativeAOT GitHub Actions 现在安装 Rust 工具链、运行 Cargo 单测、打包原生库，并对发布的可执行文件执行 RustBridge / Engine / Timeline / Audio 无 SDL 测试。
- 缺少匹配架构的 Rust 库、链接工具链或构建失败时立即中止发布；修复版 Release 会将已有同名发布标签指向最新修复提交。

- 将设置窗口改为贴边双列卡片概览与可点击侧栏分组：General、Audio & Sync、Display、VS UI、Performance、Export；点击后切换为对应页面，不再只是装饰性高亮。
- 完整保留声音延迟、音量、字体、判定线对齐、分辨率、工作流、VS UI、导出、重置与用户偏好持久化。Performance 页集成 Optimization (Rust) / Compatibility (C#)、NVorbis、并行加载、PCM 缓存及性能重置。
- RustBridge 集成：VSC/VSB/VSM 解析、BPM、Note Motion、Symphonia 音频解码、两级 PCM 缓存、并行加载和 Timeline 基础轨道批量求值；保留 C# 兼容回退及 verify/self-test 流程。
- 移除 Rust/C# 解析器固定的 2,000,000 Note 上限；保留文件大小、包长度、数据校验及内存安全边界。
- 更新 CI 与自测以覆盖原生解析器、音频和 Timeline；版本号 `v0.1.5 / 18.0`，构建序号 `1800`。

## 未发布

- 修复 Base/Custom Proxy 在原位置残留底部灰条：Proxy 保留原版 y=0..165 的默认裁剪，灰色判定背景随裁剪区域变换，裁剪外的底部 15 像素不再固定显示；无 Proxy 时仍绘制完整背景，歌曲信息底栏由固定 HUD 绘制，显式裁剪继续生效。
- 修复 #42：添加 gimmick 页面的搜索框遵循 Inline/Modal 设置，点击和 Ctrl/Cmd+F 共用输入方式；Inline 搜索支持实时筛选、Enter 提交和 Esc 取消，覆盖层不再吞掉文本输入。
- 实现 #43：时间轴可拖动左侧轨道名称或三线手柄调整行顺序，靠近列表上下边缘时自动滚动，Esc/失去焦点取消。图片与文字组连同展开的原始通道一起移动；顺序保存在 SGV 工程中，支持单步撤销/重做，不改 VSM 事件顺序。

## v0.1.4 / 17.7.1

- 适配 Lorelei 的蓝色/红色正向与反向侧条：`lr_sides_blue`、`lr_sides_red`、`lr_sides_rev_blue`、`lr_sides_rev_red`。按原始实例的减速、镜像、帧号和淡出公式绘制，支持 Custom、Distorted Fate 与 First Breath；保留 First Breath 原版没有反向蓝色回调的行为。事件按起点触发，不将 duration 或端点误当作动画控制。
- 支持 `df_countdown` 的两位小数顶部读数与 COUNTDOWN 标题；倒计时独立于 DF 网格/侧线配置，支持任意定位与倒拖，到零后恢复普通 HUD 读数。mod 选择器补上侧条和倒计时说明。
- 修正 combo、分数、准确率及倒计时的比例精灵字模排版：绘制和度量共用裁剪后的字宽，去掉逐帧水平留白造成的间距与居中偏移；倒计时标题与判定在命中弹动时保持间隔。
- 修复轨道及灰色判定背景被误裁在 y=165 的问题，恢复原始背景到 y=180；音符继续使用游玩区裁剪。`uialpha=0` 时不再少掉底部 15 个逻辑像素。
- 修正 acc/combo/timer 两侧菱形粒子的显隐：生成由 `hide_combo` 控制，不再受 `uialpha` 门控；已经生成的粒子按自身寿命淡出。
- 增加 Lorelei 运动、对象作用域、回调寿命、倒计时与反向定位回归验证；使用本地 Renatus 谱面验证正反向侧条、HUD 排版、底部灰色区域及菱形粒子。
- 侧条使用本地 `Assets/CustomGimmicks/sp_lorelei_sidething_0.png` / `_1.png`；First Breath 使用 `sp_firstbreath_sidething_0.png` / `_1.png`，均为 120×180、原点 (60,90)。这些原始游戏资源仍需用户自行准备，不随源码仓库或 Actions 发布包分发。
- 正式版本更新为 `v0.1.4 / 17.7.1`，构建序号为 `1771`；由现有 NativeAOT Actions 发布 Windows x64 和 macOS arm64 正式 Release。

- #36：按提供的 `lr_extra_gimmicks` 源码核对回调语义，补上 `lr_slash` / `lr_slash_color` 的零权重；颜色按 GameMaker 的 BGR 低 24 位解码，修正带符号或含高位颜色被钳为黑白的问题。增加条数、颜色继承、同拍顺序、区间展开与对象作用域回归验证。
- 修复 #39：图片与文本编辑的 Opacity 标签和 0% 提示统一使用“不透明度”。
- 修复 #40：保留 `.kuroaki` 原路径，Windows 保存时设置隐藏属性（也适用于已有目录）；Chart Folder 改为只导出当前谱面及必要依赖，排除备份、工作副本、其它难度与未引用文件。

- 修复 #31：`obj_base_gimmick` 与 `obj_custom_gimmick` 都恢复公共 `o_csm_particle_system` 背景粒子；粒子位移表、ambient dust 与 side burst 的启用条件拆开，特殊原生对象仍由 profile 的 `AmbientParticles` 显式控制。
- 修复 #32：`xoffsetindN` / `yoffsetindN` / `notealpindN` 以及逐轨 boost 不再被 `obj_custom_gimmick` 的渲染分支错误门控；base/custom 共用逐帧 lane cache，候选裁剪与最终 Note 坐标使用同一组逐轨参数。
- 修复 #33：非零 duration 的 `slash_anycol` 按本体语义在区间内以 60 Hz 持续生成新 slash；时间轴只保存生成区间，渲染时按需展开最近 1 秒存活实例，避免长区间预分配海量 callback，并按每条 slash 的出生时刻采样颜色。

- #27：欢迎页从 `Assets/tips.json` 读取趣味 tips，每次打开随机选一条；空数组不显示，缺失/损坏时安全回退，内容由维护者填写。
- #28：`+ CONTENT CUE HERE` 使用当前插入拍（播放头或活动标记），新增后切换 Inspector 目标，保留一步撤销/重做。
- #29：普通音符共享只读空扩展字段；已排序谱面跳过重复排序；磁吸改用可演奏音符索引。长条 tick 改为紧凑时间序列，命中特效仅生成当前存活窗口，滚动分数使用有界检查点与精确追赶区间跳跃，判定/连击计数支持 64 位。
- #30：绘制前按时间及结束区间筛选候选，远处谱尾叠键不再逐帧参与位置计算；保留跨区间 hold、drawuntil、freeze、倒滚、wave 和逐轨 boost 的可见性语义。
- 新增独立回归运行器 `dotnet run --project tests/Regression -c Release -- --scale`，覆盖旧计分算法对照、可见候选、磁吸、tips 及百万音符/超长 hold 规模场景。

## v0.1.4 / 17.7

- 修复 #25：没有显式 Proxy 声明/Proxy 级 gimmick 时，不再因为 K/G 的内部默认值而凭空导出 `!proxies:1`；只有源数据本身声明过 Proxy，或作者实际创建 Proxy 事件时才写入该头，避免 `pra` 默认透明导致原本正常的轨道在游戏中消失。
- 实现 #20：GAME SCENE 支持直接操作图片/文本 gimmick。双击最终预览中的对象即可选择，随后直接拖动 X/Y；图片与文本沿用各自现有编辑模型，拖拽松手只提交一个 Undo 事务。选择框作为作者层覆盖在最终后处理之后，不会因为 `uialpha`、Proxy 或屏幕 FX 而失去可操作性。
- 实现 #22：新增 **VSP + assets** 独立导出。只输出当前 VSP 与实际引用的图片资源，自动重写为可移动的相对路径，并复用原始文件名/`Assets/` 放置设置；不再需要为了拿 VSP 图片顺手复制整个 Chart Folder。
- 对齐 Custom Songs Mod 3.4.0：VSC 接受第五列 `modExtra`（`key:value|...`），以不透明键值元数据保留而不擅自执行第三方 mod 语义；`GLOBAL.vsm` 继续作为难度 VSM 缺失时的共享回落。VSC 格式严格跟随源工程：只有源文件实际出现第五列才标记为 CSM 3.4；旧式 VSC 保持 Legacy。Chart Folder 对两种格式都逐字节复制源 VSC，绝不因为 K/G 支持 3.4 就自动给旧谱补第五列。
- 支持 CSM 3.4.0 的 `jacket_animated`：主曲、BACKSTAGE/ENCORE 与 SHATTER 都读取该标记。BACKSTAGE 的 `audio_id` / `jacket` 缺项回落主曲，`preview_id` 缺项则按 CSM 规则回落到该 BACKSTAGE 实际使用的音频；SHATTER 作为独立 song entry，只读取 `shatterinfo.json` 的资源字段，缺项时由目录默认的 `music.ogg` / `jacket.*` 接管，不会错误继承 `info.json` 的主曲资源。横向方形帧条在场景 jacket 乘色中按帧播放，信息卡片使用第 0 帧而不再把整条 sprite sheet 拉成超宽图片。
- 修正 NativeAOT Release artifact 传递：最终发布 ZIP 放在普通 Actions artifact 外壳内，下载阶段只解 transport 层，Windows/macOS ZIP 保持原样交给 GitHub Release。
- 正式版本更新为 `v0.1.4 / 17.7`。commit message 含 `release: v0.1.4 / 17.7` 时由 Actions 发布正式 Release；普通代码提交仍发布 `Nightly / <short SHA>` Pre-release。

## v0.1.4 / 17.6.2

- 修复 M 键静音状态：静音不再把项目音量改成 0，取消静音会精确恢复此前设定的音量，而不是固定跳回 80%。
- 修复预览语义：`changeskin` 改为离散的即时皮肤切换，不再把 `from → to` 当连续关键帧穿过中间皮肤；音符纵向运动统一到单一 NoteMotion 公式，`velocity` 按 `scrollspeed × scrollindN × velocity` 作用于完整滚动项，并补上回归检查，避免普通谱面与 Custom 预览再次分叉。
- 修复 HUD 可见性：`uialpha=0` 时底部黑栏完全消失，不再遮挡文本/图片 gimmick；`hide_combo` 同时隐藏 combo、判定信息与新生成的 combo 钻尘。
- 构建版本改由 `KuroakiGimmick.csproj` 的 `Version / BuildNumber / BuildSerial` 驱动；运行时正式版显示 `v0.1.4 / 17.6.2`，CI Nightly 可注入 `Nightly / <commit SHA>`。managed / NativeAOT / Windows 打包脚本也改为读取同一份版本元数据，不再残留旧版硬编码。
- GitHub Actions 只在代码/资源/打包输入发生变化时构建；普通文档类 commit 不发布。代码 commit 自动发布 `Nightly / <short SHA>` Pre-release；commit message 中包含 `release: v0.1.4 / 17.6.2` 时发布正式 Release。

- 统一 VSM 作者数值的 canonical 格式：编辑器、拖拽、保存与导出不再写出二进制浮点尾巴；文本/图片事件匹配改用容差比较。`fx_red` 的 0.5 布尔边界同样容忍 tween 误差，`fx_underwater` / `fx_chroma_distort` 低于 0.01 时给出警告并在预览与成品 VSM 中钳到安全值，避免原游戏黑屏。
- 新增“允许导出覆盖文件”设置，默认关闭并跨启动保存，适用于视频、谱面、配置、谱面文件夹、信息卡片、截图及报告；命令行可用 `--overwrite` 开启。文件夹只替换同名文件，保留其他文件；输出先暂存，谱面批量替换失败时恢复旧文件。
- 支持 Custom Gimmicks 的 `apocalypse_sidething`（减速、淡出及双色拖尾）和 `astellion_sidething`（侧条及两枚彩色扩散粒子），按事件起点触发，拖动时间轴与导出使用同一套确定性动画。
- 将裸写的 `imgalp` 标记为原版未注册的忽略项；具名 `imgalp_<图片 ID>` 保持原有行为。
- Astellion 侧边效果需要本地 `Assets/CustomGimmicks/sp_sidebar4_0.png` 和 `sp_ast_particle_0.png`；游戏素材仍不随源码仓库分发。

## v0.1.4 / 17.6.1

- 修复基础 gimmick 的 Proxy HUD 合成顺序：先采样包含 PAUSE 的完整画面，再应用裁剪、位移和透明度。
- 修复 Editor 设置按钮打开后不显示面板的问题。
- 按导出类型记住上次选择的目录，重启后仍可复用；目录失效时回退到默认位置。

## v0.1.4 / 17.6

- 修复 Custom 字幕绘制层级：旧式和具名 text 按原版 depth -10 绘制，`cover1/2/3` 能正确遮住字幕。预览与视频导出共用此顺序，字幕与遮罩一起参与 Proxy 采样。
- 新增 GPU 像素回归，覆盖三种 cover、透明度动画、倒拖及 Proxy 移动。

## v0.1.4 / 17.5

### 谱面内剧情（Custom Episodes 的 `custom_episode`）

- 谱面里写 `beat,0,linear,_,_,custom_episode,-1` 即可在演奏中浮出对白框。现在 viewer 会按歌曲时间把同目录的 `story.json` 演出来，`!story:` 可指向别处共用一份剧本。
- 时刻表是一次性前缀和展开的闭式结果，不依赖"上一帧演到哪儿"，所以拖时间轴、倒放和导出得到同一画面。每句占用"打字时间 + 停留时间"：打字机每秒 `100 × speed` 个字，停留取显式 `dwell`，否则是 `chart_dwell` 加一份按字数的估算，两者分开累加——与模组的 `mod_cs_chart_step` 逐项对齐。
- 谱面内的常量与剧情房间不同，照模组取：文字框停在 **132**（剧情房间是 122），退场从停稳位置滑回、用 0.8 秒，`speed` 缺省 **0.5**（谱面房间可跑到 1000 fps，沿用原版速度会快得看不见打字过程）。
- **不支持的指令在试玩前就报出来。** `portrait`、`bg`、`cg`、`flash`、`fade`、`fullscreen` 这些属于剧情房间的步骤在谱面内会被游戏静默跳过，日志写在存档目录且作者关不掉；现在逐种转成诊断。剧本缺失或损坏同样报错而不是什么都不发生。
- `custom_episode` 登记进 `ModCatalog.Supported`，不再被报成 Unsupported mod。权重另立 `ModWeights.External`——`ModWeights.Global` 是原版 `mod_setup` 的镜像，模组运行时注册的名字混进去就再也没法拿它和源码对照。权重 0 取自 `addGlobalMod` 的第二个参数，所以触发剧情不计入 GIMMICK 统计。
- 文字框绘制与原生 sequence 剧情共用同一段代码，避免两条来源在版式上慢慢分叉。
- 时间轴上 `custom_episode` 常驻最后一行：整首歌通常只有一两个触发点却要占满一整条轨，夹在 SV / 图片 / 窗口那些逐条对齐着看的轨中间等于把它们劈成两截。同目录有剧本时哪怕还没写下触发也留着这一行，可以直接在轨上插入；剧本不在而谱面里已经写了触发时同样留着，否则那条事件会连同"剧本找不到"的诊断一起消失，变得既看不见也删不掉。
- **琥珀色的剧情区间可以点了。** 此前只有零时长的触发片段那 9 像素能选中，作者想选的"这一段"却几乎必然点在区间上：单击什么都不发生，双击还会被轨道的"空白处双击插入"接走，在已经有剧情的地方又叠出一条触发。现在区间按帧登记命中矩形并归属到拥有它的触发，单击选中该触发，双击不再插入。片段本身仍然优先，拖拽也仍然只从片段上开始。

### SHATTER 的等级与谱师（修复）

- `shatterinfo.json` 此前根本不读。歌曲信息文件只有 `info.json` 与它两种：其余难度的等级与谱师都写在 `info.json` 带 `_N` 后缀的槽位字段里，没有各自的文件；SHATTER 的写在 `shatterinfo.json` 里，字段是单数的 `difficulty_number` / `note_designer`，所以 `info.json` 的第 5 槽几乎总是空的——等级与谱师一路显示为空，信息卡片的难度徽章也就一直是块空底板。
- 手头 206 个谱包里有 18 个带 `shatterinfo.json`，其中 13 个**连 `info.json` 都没有**：曲名、曲师、BPM、封面作者整首歌的信息都在这一份文件里。此前这类歌开出来标题就是难度名 `SHATTER`、曲师为空、BPM 退回默认值。现在 `info.json` 缺失（或损坏）时由 `shatterinfo.json` 顶上全曲字段。
- 全曲字段里 `shatterinfo.json` 排在 `info.json` 之后：它写的往往是"曲名 [Shatter]"这种带难度后缀的变体，`info.json` 写了曲名就该听 `info.json` 的。等级与谱师反过来以 `shatterinfo.json` 为准，那才是这个难度自己的数据。
- 认谱面文件名不认文件内容，`difficulty_name` 只是显示用的标签：真有谱包在里面写着 `EVIL`，那条谱面仍旧是 `SHATTER.vsc`，等级与谱师仍旧归 SHATTER，只有界面上的难度名跟着改。
- `shatterinfo.json` 与 `info.json` 共用同一套读取约束（4 MiB 上限、根必须是对象、解析失败只上报诊断），损坏时只丢它自己那一份，主曲照常显示。
- 直接打开或拖入 `shatterinfo.json` 打开的是同目录的 SHATTER 谱面，因为它只描述这一个难度。打开目录或 `info.json` 仍按原来的难度优先级（ENCORE → FINALE → MIDDLE → OPENING）选谱面，SHATTER 接在这四个之后。
- 顺带修好难度徽章：认不出的等级（有谱包把 SHATTER 的难度写成 `17+++`）此前是先把 LEVEL 底板画下去、再发现数字没有对应帧，于是调用方退回来的文字压在 LEVEL 字样上糊成一团。现在帧号先定下来再落笔，画不出就整块让位给文字。

### 界面字体改为运行时栅格化

- 整套交互界面——viewer、editor、文档与信息卡片——改用随程序集内嵌的 **Noto Sans SC** 真字体，由 `StbTrueTypeSharp` 在绘制时按目标的物理像素密度现场栅格化。此前界面同时拼用四套预烘焙位图图集：DejaVu Sans / Sans Mono（英文）、IBM Plex Sans SC 生成的 Kuroaki UI Sans（中文）、Noto Sans CJK SC（帮助文档）与 Noto Sans Mono CJK SC（统一卡片）。
- **不再存在"图集没烘到这个字"这回事。** 新增界面文案不需要重新生成任何资源，也不需要本地安装字体；此前每次加中文都要重跑烘焙脚本，漏字只能等它在界面上显示成空白才发现。
- **高分辨率导出真正变清晰。** 4K 信息卡片此前是把 64px em 的图集放大 3 倍采样，实测标题笔画的边缘过渡宽度 3.86 像素；现在按 3 倍像素密度直接栅格化，同一位置 1.08 像素。1× 下也从 1.33 降到 0.97。
- 字形缓存是内部实现：用到哪个字补哪个字，按（码位、栅格尺寸、字重）缓存进一张 2048² 动态图集，装满时整体作废重建。重排只在帧首发生，不会移动本帧已提交的字形。
- 排版基线取 OS/2 的 typo 升部（0.88 em）而不是 hhea 的行高升部（Noto Sans SC 上是 1.16 em），与界面既有的 0.89 em 版式约定一致，241 处文字调用不必重新标定。同时去掉了旧图集时代 `(-2, -3) * scale` 的留白补偿魔法偏移。
- 等宽请求的语义改为"不比数字格宽窄"：数字列严格对齐（信息卡片统计面板靠它右对齐），而整格一个 em 的汉字保留自身宽度。此前的实现把格宽一刀切地加给所有字形，汉字会叠在一起。
- 信息卡片标题的自动缩字号此前按 Regular 量宽却按 SemiBold 绘制，两者不一致；换字体后标题末字被裁掉才暴露出来，现已按实际字重量宽。
- 字体按 SIL OFL 1.1 发行，全文见 `ThirdParty/NotoSansSC-OFL.txt`。其保留字体名是 `Source`（字族源自 Adobe Source Han Sans），本项目未使用该名称。`check-help-typography.py` 的"源码树不得含字体二进制"收窄为"字体二进制只能出现在已声明许可的 `Resources/Fonts/`"。
- 场景歌词与游戏 HUD 不受影响：它们继续使用目标游戏自己的字集与精灵字，以保证预览与游戏一致。

### BACKSTAGE 的封面与音频（修复）

- `info.json` 的 `enc_data` 此前只用于覆盖曲名与曲师，`jacket` 与 `audio_id` 两项根本没有读取。结果是 ENCORE 难度拿到主曲的 `jacket.png` 与 `music.ogg`，而不是 `enc_data` 指明的那一套；由于打开歌曲目录时 ENCORE 的候选优先级最高，一进去就会踩到。
- 新增 `SongInfo`：把 `info.json` 建模成带 encore 语义的类型，`Effective(难度)` 逐字段覆盖并对缺项回落主曲。只写了 `audio_id` / `jacket` 的部分 `enc_data` 因此仍保留主曲的曲名与 BPM。
- `hide_backstage` 为真才显示 ENCORE，缺省显示 BACKSTAGE。等级与谱师取主曲的第 4 槽；缺 `difficulty_display_N` 时按 `difficulty_constant_N` 生成（17.1 → "17"）。
- 只有 `info.json` 明确写出文件名时才覆盖，没写就沿用原有的同目录候选顺序，不新增猜测。

### 难度切换

- 歌曲目录带 `info.json` 或 `shatterinfo.json` 且存在多个难度时，左栏 `01 / SOURCES` 出现一排难度方块，显示各自的等级；带 `enc_data` 的 ENCORE 显示为 BACKSTAGE，只有信息槽而没有谱面文件的难度置灰。
- 切换等价于打开目标谱面：音频、封面、VSM 与 BPM 全部重新解析，因此 BACKSTAGE 会换成 `enc_data` 的那一套。`CHART` 行同时显示当前难度与等级。
- 打开 `.sgv.json` 工程时不提供切换：工程钉住了自己的图片、字幕与标记，换难度等于丢掉它们。
- `info.json` / `song.json` 现在可以直接作为文件打开或拖入，等同于打开它所在的歌曲目录；`shatterinfo.json` 也可以，打开的是 SHATTER 谱面。

### 编辑器剪贴板

- `Ctrl/⌘ + C` / `Ctrl/⌘ + V` 与右键菜单的 COPY / PASTE：选择集经系统剪贴板往返，两个编辑器实例之间可以互相粘贴，也可以把这段文本发给别人。
- 载荷是纯文本 JSON 信封，事件以 VSM 源行形式携带，与源文件共用同一套格式和解析器。图片动画在模型里本身就是 VSM 事件，不需要另一套表示；窗口事件一并带走。
- 也接受裸 VSM 事件行，可以从文本编辑器直接贴一段进来。复制方向绝不产出 `mods` 行或注释——原版 `read_mods_file` 见到这两者会崩。
- 粘贴按插入点整体平移，组内相对间距保留；副本一律换新 Id，单条校验失败时整次粘贴放弃。就地编辑与模态里的复制粘贴不受影响。

### 乐曲信息卡片

- 顶栏新增 `CARD`：按当前难度生成信息卡片，可保存 PNG 或直接复制图片到剪贴板。命令行为 `--card chart.vsb --out card.png`。
- 导出分辨率在设置里选 720P / 1080P / 1440P / 4K，默认 1080P；命令行用 `--width` 单次覆盖。卡面始终按 1280×720 逻辑坐标绘制，这一档只决定像素密度，所以放大不会改变版式。
- 六项统计（CHIP / TECH / STREAM / CHORD / BURST / GIMMICK）按原版 `GetSongStats` 计算，长度取解码后的音频实际时长。难度徽章复用游戏原版精灵，与 HUD 共用同一套帧序。
- GIMMICK 项需要演出权重：优先读与谱面同名的 `.vmv` 里 `[mods] weight`，没有时按 VSM 现算（重复区间先展开，表外的 mod 按 `addExtraMod` 默认权重 1）。
- 卡面文字保持英文：卡片是拿来分享的图片，界面语言不应该改变别人收到的那张图。

### 最近打开列表显示歌曲（修复）

- 欢迎页的 `RECENTLY OPENED` 此前直接把文件名当标题。而谱面文件名本身就是难度——打开过的歌在列表里排下来是一列 `ENCORE.vsc` / `BACKSTAGE.vsb`，看不出是哪首歌。
- 现在按同目录的 `info.json` / `shatterinfo.json` 还原成 `曲名 / 曲师 @ 难度  LV.等级`，例如 `Scarlet Death / lexycat @ BACKSTAGE  LV.17`。难度名与等级取自当前谱面自己那一槽，谱面叫 `ENCORE` 而界面显示 `BACKSTAGE` 的规则与左栏难度条一致；目录条目取 `SongFiles.PreferredChart` 选中的那张谱面，也就是点进去真正打开的那一档。
- 缺项逐段省略：没有曲师就只显示曲名，没有等级就只显示难度。信息文件缺失或损坏、路径已被删除时退回原来的文件名写法，解析失败不抛错——最近列表里混进一条坏路径不该让欢迎页画不出来。
- 歌曲信息要读盘，而列表每帧都重画，所以标题按路径缓存在 `Viewer` 里，最近列表变化时整体作废。
- 原生菜单的 `OPEN RECENT` 子菜单一并改掉：`MacMenuBar` / `WindowsMenuBar` 的构造参数由路径列表改成 `RecentSource.Item`（路径 + 标题），标题从同一个缓存取，欢迎页和菜单栏不会各显示各的。macOS 的完整路径仍挂在菜单项 tooltip 上，标题上限由 52 放宽到 72 个字符以适应"曲名 / 曲师 @ 难度 等级"；Windows 没有 tooltip，标题后面照旧接目录，用来区分不同唱片目录里的同名歌。
- 新增 `RecentSource`（标题规则）并把 `SongFiles.Open` 的目录难度候选顺序抽成 `SongFiles.PreferredChart`，打开目录与列表显示共用同一份顺序，不会各挑各的难度。自测覆盖用户给的这条例子、按槽取难度、缺曲师、只有 `shatterinfo.json`、无信息文件与路径已删除六种情形；macOS 菜单冒烟另断言 AppKit 里实际存着的标题就是这首歌（`--smoke-mac-menu`）。

### 打开最近条目不再自动进编辑器（修复）

- 欢迎页点最近的一行、以及原生菜单的 `OPEN RECENT`，此前都会在加载结束后调用 `OpenEditor()`，点开一首歌直接落在时间轴上；同一个"打开"动作，`OPEN PROJECT / FILE`、`OPEN SONG FOLDER` 对话框和拖放进来的文件却停在 viewer。现在三个入口统一：**打开就是看**，要编辑再由 `VIEW → EDITOR / VIEWER` 或工作区里的按钮显式进入。
- 编辑器里有未保存修改时，从最近列表打开仍旧先弹确认，这条没有变。
- 删掉 `LoadFromStartup` 的 `enterEditor` 参数与 `startupEnterEditorAfterLoad` 状态：所有调用方早就传 `false`，只留最近列表那一处传 `true`，这个没有第二个取值的参数只会让人以为还存在"从最近进来直接编辑"的分支。
- 启动页冒烟与 macOS 菜单冒烟相应改成断言落在 viewer，需要编辑器的那段 `Save As` 覆盖改为显式 `OpenEditor()` 之后再跑。

### 音符排序（修复）

- `Chart.Notes` 此前用 `List.Sort` 排序，那是不稳定的内省排序，同一时刻的音符次序会随实现变化。原版按读入顺序遍历音符，jack / chain 的配对与同刻音符的密度权重都依赖这个次序，因此统计结果会随运行漂移。改为稳定排序后，六项统计与参考实现逐值一致。

### 单文件打包改为项目级默认（构建）

- 此前只有 Windows 走单文件：`scripts/publish-common.sh` 按 RID 分支把 macOS 写死成 `single_file=false`，于是 `.app/Contents/MacOS/` 里散着近 200 个文件（运行时程序集、`libSDL3.dylib`、`createdump` 等）。现在两个平台一致，单文件默认写进 `KuroakiGimmick.csproj`：指定 RID 时（`dotnet publish -r <rid>` 以及三个发布脚本）自动产出单个可执行文件，不再依赖调用方手写 `-p:PublishSingleFile=true`。显式传 `-p:PublishSingleFile=false` 仍可覆盖，用于排查只在散装布局下复现的问题。
- 原生库改为自解压：首次运行落地到 `DOTNET_BUNDLE_EXTRACT_BASE_DIR`（默认用户缓存目录），之后复用。运行账户的缓存目录必须可写。
- 发布脚本增加单文件校验：macOS 侧统计 `Contents/MacOS` 里带执行位的文件，必须恰好一个，否则说明 `PublishSingleFile` 没生效；Windows PowerShell 侧检查包根目录没有 `.dll` / `.json` / `.pdb` 残留。`scripts/dev/check-publish.py` 相应改为断言两个 RID 都传单文件参数，并要求 macOS 的 `Contents/MacOS` 只有 apphost 一项。
- 不指定 RID 的 `dotnet publish` 无法单文件，新增 `KUROAKI001` 警告点名这一点；`dotnet build` 不受影响，仍输出散装程序集供调试。

## v0.1.3 / 17.0

**TL;DR** — 相对 16.2 有三件大事：① 预览补上了游戏内 HUD 与命中特效（分数 / EX / 连击 / 判定 / hold 特效，逐项可关）；② Custom 与原生对象的演出按导出的原始素材补齐（星星、`static`、`cover`、DF 侧线、冲击波、`fx_film` / `fx_edge`、Extendnova 的 CG 与剧情框）；③ 编辑器由「弹模态框改一个值」改成「右侧就地改 + 轨道上框选批量改 + 右键菜单」，FOLLOW 改为连续平滑跟随。另外重新导出了音符素材（修掉右半轨道用错帧），脚本与历史文档归档整理，验证统一到 `scripts/verify.sh`。

### 判定特效与游戏 HUD

- 音符命中时绘制原版的判定指示框、音符颗粒与钻尘；连击数两侧的钻尘同步喷出。档位配色沿用原版 `obj_noteIndicatorNew` / `o_pt_diamonddust2`：淡黄、亮黄、绿、青、红。
- 特效按命中时刻写成闭式，不保留跨帧状态：拖动时间轴、倒放与视频导出得到同一画面。
- HUD 新增 SCORE 与 EX SCORE 数字、`sp_combofont_newer` 比例精灵字体的顶部读数，以及现代 / 经典 / 描边文字三种判定弹窗。
- SETTINGS 的 VS UI 分区新增五项：SCORE、EX SCORE、HOLD FX（长条中途节拍点的特效）、TOP COMBO READOUT（OFF / COMBO / EX SCORE / ACC SCORE / MAX SCORE / ACCURACY）、JUDGEMENT POPUP（OFF / MODERN / CLASSIC / TEXT）。总开关仍是顶栏的 VS UI，设置随工程保存。
- 分数由整张谱面展开的判定表闭式求值，跳转不会停在补间中途。
- `hide_combo` 依旧是空操作：连击读数的开关在 SETTINGS 里，不由谱面参数控制。

### 音符素材与滚动控制

- 音符皮肤改用从 `game.ios` 重新导出的 `Assets/NoteSkinFull/NotesExact/`，按 `obj_note_rendering` 的取帧规则装配。
- 修复：右半四条轨道的 chip / hold head 此前克隆了左半的第 0 帧（淡紫），现在取真实的第 1 帧（粉）；bumper 的 L / M / R 也各取真实帧，不再共用同一张。
- 新增 `changeskin`（Custom，需曲包 `ENABLE_SKIN_CHANGE`）：0-3 依次是正常、stopmotion、extendnova（纯黑）、stargazers，照 `obj_custom_gimmick` 的 `singleSkins` / `bumperSkins` 两张表整套换掉音符贴图，所有轨道同时生效。取值按 GameMaker 的实数下标向零取整，所以补间中途是一跳一跳换过去而不是渐变；越界折回正常皮肤。
- 音符导出改为一次导全四套皮肤（`NotesExact/<皮肤名>/`，manifest 升到 v3）。原表里写成 `sp_empty` 的槽位如实记成"不画"而不是退回正常皮肤那张——stopmotion 没有任何地雷、没有判定 bumper、也没有中间那根 bumper，stargazers 则是没有地雷和中间那根。正常皮肤的 17 张图与上一版逐字节相同。
- 新增 `hold_end` 键：stopmotion 和 stargazers 的长条首尾是两张不同的精灵（一个平顶圆底、一个圆顶平底），此前尾帽一律画头帧。正常皮肤与 extendnova 的首尾本来就都是 chip 帧，观感不变；没有这个键的旧素材包继续退回头帧。
- 新增 `freeze`：把音符滚动用的时钟钉在事件起点上。原版给它注册的是起止回调而不是补间，所以 `from` / `to` 只当开关看（非 0 即开启），冻结到的时刻永远是这条事件自己的起点，中途读到的值不插值。冻结期间只有音符位置停住，判定、mod 求值、HUD 与命中特效照旧走真实时间——所以音符是一个个原地弹走、同时不再有新音符落下，而不是整片画面停帧。
- 登记 `drawdist`：不再报成未知 mod。它在原版里照常补间进 `cc.mod_drawdist`，但 6767 的实时绘制走 `obj_note_rendering`，只认 `drawuntil`；读 `drawdist` 的只有早已停用、没有任何调用方的 `obj_noteNormal` 实例池（`doVisualYCheck` / `OptimizedNotePoolingPlaudite`），`cc` 的 Create 里甚至没初始化这个变量。所以这里如实报告它没有可见效果，而不是替原版补一套行为。

### Custom 对象与房间效果

- 渐变色 / 蒙版星星、`static` 四帧雪花、`cover1/2/3` 遮罩、DF 侧线与可裁剪网格、`unraveling_sidething` / `sides` 的左右冲击波与粒子拖尾，均使用导出的原始素材与参数，受曲包的 `ENABLE_STARPARTICLE` / `ENABLE_DF_GRID_AND_SIDELINE` / `ENABLE_NON_BASE_FX` 门控。
- 星星使用有界的 60 Hz 确定性模拟，可任意跳转；速度变化按累计位移，反向播放不会复活已死亡的粒子。
- `fx_film`：接入原始 old-film shader、噪声纹理与房间参数；0 / 1 开关控制房间真实存在的 `FX_film` 图层并保留原深度，不依赖 `ENABLE_NON_BASE_FX`。本地资源已覆盖 gameplay、angelstar、extendnova、scarletdeath、sekaisen、starcrashers；原房间没有该层时不会套用别的房间。
- `fx_edge` 走同一条路径，使用原始边缘检测 shader 与房间阈值，受 `ENABLE_NON_BASE_FX` 控制。
- 水平噪声使用原始 `sp_noise2`，素材缺失时才回退并报告。
- 原版 Custom 对象没有注册的参数（`track_alpha`、`eo_endcg`、`sekaisen_*` 等）按原游戏跳过，并在兼容提示与报告的 `sourceNoOps` 中写明原因，不伪装成已完成的适配。

### Extendnova 原生演出

- 补齐 41 项扩展编号表与默认参数：24 帧 CG（经原始后处理，glitch 强度按难度缩放）、chorus / enddrop 两套背景、斩击、血条与结尾白场。
- 8 段剧情按原音乐时间提供只读字幕与 CG 预览，使用原版剧情框、角色渐变线与独立名牌，按行数调整框位置、逐字显示正文，并执行原脚本的清空与退场时序。剧情状态为闭式求值，倒拖与导出一致。
- 不包含游戏安装包里的 n7 剧情自动跳过补丁，也不执行对话交互、暂停流程或自动跳转。

### 编辑器：就地编辑与批量操作

- 右侧 inspector 默认改为就地编辑：可见光标、鼠标拖拽选字、全选、Tab / Shift+Tab 在字段间跳转；提交失败时保留焦点与错误提示，不静默丢弃输入。超长或多行内容仍回退到模态。
- SETTINGS 新增 INLINE FIELDS / MODAL FIELDS 开关，可换回旧的全屏输入框。
- 时间轴空白处左键拖拽框选多个片段，Shift 追加；整组可一起拖动。
- 选中的片段同属一个 mod 时，右侧开放全部字段批量修改；混选不同 mod 时只开放与 mod 语义无关的字段。值不一致时显示 `(mixed)`，原样提交等于不改。Beat 按位移生效，组内相对间距保留。批量修改一次成一步撤销，任一值非法时在改动文档之前抛出。
- 时间轴右键拖拽平移视图；原地右键弹出菜单：片段上提供 SELECT SAME MOD / DUPLICATE / MOVE TO PLAYHEAD / SWAP FROM-TO / COPY VALUES / PASTE VALUES / DELETE，空白轨道上提供在该拍新建、SEEK、MARK、LOOP IN / OUT 与选中整轨。菜单作用范围写进条目文字。
- FOLLOW 改为把播放头锁在可视区 34% 处连续滚动，不再整页跳；播放中手动平移时间轴会自动关掉 FOLLOW 把视图让给你，SETTINGS 里可改为 ALWAYS FOLLOW（默认关）。缩放与跳转不算手动平移。
- 时间轴下方的只读音符条改为按音符真实的宽窄和配色画：chip 系占一格，bumper 系压在相邻两条 chip 轨的中缝上占两格（L 盖 0-1、M 盖 1-2、R 盖 2-3），两种颜色直接量自音符皮肤精灵（1px 亮边 + 暗底），不再是一律一格的橙 / 青两色。同拍重叠时窄的画在上面，点选也优先选中窄的那个。

### 文字对象

- 新增 TEXT 列表、检视面板与独立 TEXT CANVAS（拖动 / 等比缩放 / 旋转，一次拖动一次撤销）；时间轴按对象折叠为 TXT 轨，展开箭头仍可操作原始事件轨。
- `+ TEXT` 分配未占用的 `textN` 并写入首条 cue 与初始属性，必要时经确认切换到 `obj_custom_gimmick` 并打开 `ENABLE_TEXT`。
- cue 的增删改移是就地重写单行：其余行、注释、BOM 与换行符逐字保留。属性可打关键帧或生成补间（duration 单位为拍），动画起终点可单独编辑。
- 遇到 repeat、`_`、哨兵值、proxy、未解析源行、重叠动画或歧义的尾缀 `b` ID 一律拒绝并指回原始事件面板。
- 文字内容另存到 `<工程名>.editor-texts/`，Chart Folder 导出生成游戏可读的 `[难度]_text[_tid].txt`。

### 播放路由与导出

- `playspeed` 按游戏规则累乘（终值取两位小数，负拍事件先折进初始倍率；累计倍率必须落在 0.01～100，超出的回调跳过并给出提示），`jumpto_beat` / `jumpto_s` 展开成谱面秒 ↔ 播放秒的分段映射，受 `ENABLE_MUSIC_CONTROL` 控制。
- 一次性跳转（含向后 seek）展开成有限的等速段，用 10000 段 / 24 小时双上限挡住互跳死循环。
- 实时播放位置与倍率、顶栏 `CHART x.xx`、报告的 `playbackDuration` / `musicControls` 与视频导出共用同一条路线；导出按该路线拼接画面与音频。
- 拍区间语法（`start`、`start:end:step`、括号写法）由运行时解析器与编辑器保源片段共用；括号写法改用严格数值解析，不再被数字前缀恢复逻辑悄悄截断，步长须为正、展开上限一百万。
- 修复：写出的 VSM 不再带 `mods` 标记行，也不再写 `//` 注释。原版 `read_mods_file` 一开头就是 mods 模式，整段只认 `mpf` 一个切换标记，没写过回到 mods 的路；`mods` 行和注释行都会走到 `string_split(line, ",")` 然后取 `parts[1]` 越界崩掉，空行反而无害。随之：无源文件时生成的文档直接从 `!obj` / `!proxies` 接事件行；往末尾已是 `mpf` 段的文件里追加效果事件时插到 `mpf` 那一行之前，而不是另起一个 `mods` 段；随包的 5 份示例 VSM 一并清掉。
- 读取仍然宽容（这两种写法照样解析），但会各报一条错误指出原版会在第几行崩，免得作者在预览里一切正常、进游戏才发现打不开。

### 仓库与工具

- 新增启动参数 `--force-vulkan`，把 SDL_GPU 后端钉死在 Vulkan 上，不再按平台默认挑（macOS 用 Metal、Windows 先 Direct3D 12）。强制时不做回退：起不来就带着 SDL 的原始错误直接启动失败，否则"强制"没有意义。macOS 经 MoltenVK 走 Vulkan，参数会自己按 `$VULKAN_SDK/lib`、`/opt/homebrew/lib`、`/usr/local/lib` 找 loader 并设上 `SDL_VULKAN_LIBRARY`（已手动设过就不动），因为 Homebrew 的 `/opt/homebrew/lib` 不在 dyld 默认搜索路径里，装了也会被 SDL 报成"不支持"；Windows 上照旧拒绝软件 Vulkan（Dozen / Lavapipe / SwiftShader），强制也不放行。三个平台的失败提示都会说明下一步该装什么或改什么。可与 `--gpu-test` 合用，不开窗口就验后端。
- `scripts/` 根目录只保留启动、打包与验证入口：`run-editor.command` / `run-editor.ps1` 一键构建并以 `--editor` 打开工程；`verify.sh` / `verify.ps1` 是统一验证入口（`restore --locked-mode` → Release 构建 → 9 项托管自测，`--gpu` 才追加 GPU 自测，任一步失败即停）。
- 专项 `check-*` / 文档生成 / 画面对比移到 `scripts/dev/`，本地游戏资源提取与导入移到 `scripts/assets/`。

### 范围说明

- 预览没有输入，不做玩法判定：判定档位恒为 A.CRITICAL（对应原版 autoplay 分支）；原版依赖逐次时间误差的 Graph 档 `sp_hit_display` 未还原。
- Extendnova 的专用音符皮肤素材随包，但当前仍使用公共音符皮肤。
- `Assets/` 内的游戏素材来自本机只读导出，不随仓库公开。
