// 将房间、游戏区域、原版及自定义演出合成到场景与呈现目标。

using System.Numerics;
using KuroakiGimmick.Core;
using KuroakiGimmick.Bridge;

namespace KuroakiGimmick.Graphics;

/// <summary>
/// 场景合成协调器。对象背景、资源图层、轨道、固定 HUD 与后处理按显式边界组织；预览和视频导出共用此入口。
/// </summary>
public sealed partial class SceneRenderer : IDisposable
{
    internal const string CompositeFragmentSource = "#version 330 core\nin vec2 v_vTexcoord;in vec4 v_vColour;uniform sampler2D gm_BaseTexture;out vec4 fragColor;void main(){vec4 c=texture(gm_BaseTexture,v_vTexcoord);if(c.a>0.)c.rgb/=c.a;fragColor=c*v_vColour;}";

    readonly Canvas canvas;
    readonly NoteSkin noteSkin;
    readonly Texture laneTexture, holdOverlay;
    /// <summary>dustTextures 是 pt_diamonddust 的四帧，gimmick 粒子与命中钻尘共用；noteParticles 是 sp_noteparticle 的五帧，下标即判定档位。</summary>
    readonly Texture[] dustTextures, noteParticles;
    readonly SceneFont sceneFont;
    readonly GameUiRenderer gameUi;
    /// <summary>游戏 HUD 渲染器。信息卡片复用它画原版难度徽章，避免两处各维护一套帧序。</summary>
    public GameUiRenderer GameUi => gameUi;
    readonly CheckerboardRenderer checker;
    readonly CustomEffects customEffects;
    readonly CustomGimmickRenderer customGimmicks;
    readonly NativeSequenceRenderer nativeSequence;
    readonly NativeGimmickRenderer nativeGimmick;
    /// <summary>proxyShader 施加 proxy 的位移/缩放/旋转/剪切；fieldComposite 把透明目标里的预乘 RGB 还原为直通 alpha。两者职责不可互换。</summary>
    readonly Shader proxyShader, projectiveProxyShader, fieldComposite;
    /// <summary>游玩轨道底边，320×180 逻辑空间的 y=165。音符在此裁剪，footer 位于其下方。</summary>
    const float TrackBottom = 165;
    /// <summary>scene 是不透明的合成底；field 是透明的轨道层，必须经 fieldComposite 反预乘后才能贴回 scene。</summary>
    readonly Target scene, field;
    /// <summary>后处理输出；fish 和 hdistort 可在呈现分辨率求值，逻辑空间仍固定 320×180。</summary>
    public Target Final { get; }
    int RenderWidth => scene.Texture.Width;
    int RenderHeight => scene.Texture.Height;
    /// <summary>最终呈现像素宽度；源画面仍遵循工程的渲染分辨率。</summary>
    public int PresentationWidth { get; set; } = 1920;
    bool interactivePreview;
    int previewLayers = ViewerSettings.DefaultStackLayers;
    /// <summary>交互预览可限制堆叠音符的细节，导出默认保留全部层。</summary>
    /// <param name="stackLimit">是否限制堆叠预览。</param>
    /// <param name="layers">预览允许的重复层数。</param>
    /// <returns>释放时恢复原预览设置的作用域。</returns>
    public PreviewScope Preview(bool stackLimit = true, int layers = ViewerSettings.DefaultStackLayers) => new(this, stackLimit, layers);
    /// <summary>在作用域结束时还原预览渲染设置。</summary>
    public readonly struct PreviewScope : IDisposable
    {
        readonly SceneRenderer renderer;
        readonly bool previous;
        readonly int previousLayers;
        internal PreviewScope(SceneRenderer renderer, bool stackLimit, int layers)
        {
            this.renderer = renderer;
            previous = renderer.interactivePreview;
            renderer.interactivePreview = stackLimit;
            previousLayers = renderer.previewLayers;
            renderer.previewLayers = ViewerSettings.ValidStackLayers(layers);
        }
        /// <inheritdoc/>
        public void Dispose()
        {
            renderer.interactivePreview = previous;
            renderer.previewLayers = previousLayers;
        }
    }
    internal CancellationToken ExportCancellation { get; set; }
    CustomImages? loadedImages;
    /// <summary>按路径缓存的图片纹理；textureLru 记录淘汰顺序，failedTextures 记录只报一次的失败路径，textureBytes 计量 128 MiB 预算。装载与淘汰见 SceneRenderer.Resources.cs。</summary>
    readonly Dictionary<string, Texture> customTextures = [];
    readonly LinkedList<string> textureLru = [];
    readonly HashSet<string> failedTextures = [];
    long textureBytes;
    // 复用的逐帧音符求值缓存。避免每帧重新分配 lane 数组。
    readonly double[] noteScrollCache = new double[8];
    readonly double[] noteAlphaCache = new double[8];
    readonly double[] noteXOffsetCache = new double[8];
    readonly double[] noteYOffsetCache = new double[8];
    readonly double[] noteBoostTimeCache = new double[8];
    readonly double[] noteBoostDistanceCache = new double[8];
    const int MotionChunkSize = 4096;
    readonly Note[] rustNoteCandidates = new Note[MotionChunkSize];
    readonly uint[] rustCandidateIndices = new uint[MotionChunkSize];
    readonly RustNoteBridge.MotionInput[] rustLaneInputs = new RustNoteBridge.MotionInput[8];
    readonly RustNoteBridge.MotionInput[] rustMotionInputs = new RustNoteBridge.MotionInput[MotionChunkSize];
    readonly RustNoteBridge.MotionOutput[] rustMotionOutputs = new RustNoteBridge.MotionOutput[MotionChunkSize];

    // slash_anycol 持续区间每帧只展开当前仍可见的实例；复用列表避免渲染循环反复分配。
    readonly List<(double Time, uint Seed, int Index)> slashInstanceCache = [];
    JacketTexture? jacketTexture;
    string? jacketPath;
    /// <summary>创建场景合成使用的渲染资源与子渲染器。</summary>
    /// <param name="c">提交绘制命令的画布。</param>
    public SceneRenderer(Canvas c)
    {
        canvas = c;
        var g = c.Gpu;
        noteSkin = new(c);
        sceneFont = new(c.Gpu);
        gameUi = new(c);
        checker = new(c);
        Texture Common(string name) => Texture.Load(g, Path.Combine(Paths.Assets, "GameCommon", name + ".png"));
        laneTexture = Common("sp_laneOverlay");
        holdOverlay = Common("sp_holdnote_overlay");
        dustTextures = Enumerable.Range(0, 4).Select(i => Common("pt_diamonddust_" + i)).ToArray();
        noteParticles = Enumerable.Range(0, 5).Select(i => Common("sp_noteparticle_" + i)).ToArray();
        BuildJudgmentAtlas(g);
        proxyShader = new(g, Canvas.VertexSource, Shader.AdaptGml(File.ReadAllText(Path.Combine(Paths.Assets, "Shaders", "proxy.frag"))));
        projectiveProxyShader = new(g, ProxyProjectionVertexSource,
            Shader.AdaptGml(File.ReadAllText(Path.Combine(Paths.Assets, "Shaders", "proxy.frag"))));
        // 绘制进透明离屏目标存下的是预乘 RGB。在常规 source-alpha 混合之前先还原回直通 alpha，
        // 使 lane/音符的 alpha 只被乘一次。把它折进 Basic、或当成冗余删掉，都会让 alpha 被乘两次。
        fieldComposite = new(g, Canvas.VertexSource,
            CompositeFragmentSource);
        proxyGuideShader = new(g, ProxyVertexSource(true), ProxyGuideFragmentSource);
        scene = new(g, 320, 180);
        field = new(g, 320, 180);
        Final = new(g, 320, 180);
        customEffects = new(canvas);
        customGimmicks = new(canvas);
        nativeGimmick = new(canvas);
        nativeSequence = new(canvas, nativeGimmick, customEffects);
    }

    /// <summary>
    /// 每帧只从给定 time 求值。逻辑空间固定 320×180，RenderWidth 仅改变离屏分辨率。
    /// 本方法内的书写顺序就是权威的合成顺序：BeforeRails、BeforePlayfield、FixedJudgment、Gui 四个阶段边界，
    /// 以及穿插其间的 DrawImages(min,max) 优先级窗口都是契约。新歌曲复用已有阶段，不增加曲名阶段；
    /// Base / Custom 组装完整 application surface 后统一变换 Proxy；特殊原生对象保留分段变换。
    /// 分辨率变化时先 Flush 再整批缩放全部目标，不允许只缩放其中一个。
    /// </summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    /// <param name="notes">是否包含音符绘制。</param>
    /// <param name="effects">是否启用场景效果。</param>
    public void Render(Session session, double time, bool notes = true, bool effects = true) =>
        RenderPresentation(session, session.Interludes?.PresentationAt(time) ?? time, notes, effects);

    /// <summary>将给定呈现时刻映射到场景并绘制当前帧。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    /// <param name="notes">是否包含音符绘制。</param>
    /// <param name="effects">是否启用场景效果。</param>
    public void RenderPresentation(Session session, double time, bool notes = true, bool effects = true) =>
        RenderWithNativeFeedback(session, session.ScenePresentationTime(time), notes, effects);

    // 窗口预览跳转后可近似重建 HOM；原有渲染和导出入口仍精确重建反馈。
    internal void RenderInteractivePresentation(Session session, double time, bool notes, bool effects) =>
        RenderWithNativeFeedback(session, session.ScenePresentationTime(time), notes, effects, interactive: true);

    NativeInterludeState? nativeInterludeState;

    static bool UsesHorizontalDistortion(Session session, double time)
    {
        if (session.NativeGimmick.Data is not { } definition ||
            definition.PostModes.Count == 0 && definition.PostPasses.Count == 0)
            return (session.NativeGimmick.Data?.UseCommonPostProcessing ?? true)
                && session.Timeline.Get("hdistort", time) != 0;

        if (definition.PostModes.Count != 0)
        {
            double selected = session.Timeline.Get(definition.PostModeMod, time);
            if (selected != Math.Truncate(selected) || selected < int.MinValue || selected > int.MaxValue ||
                !definition.PostModes.TryGetValue((int)selected, out var mode))
                return false;
            if (Active(mode)) return true;
        }
        return definition.PostPasses.Any(Active);

        bool Active(GimmickShaderMode mode)
        {
            if (!mode.Uniforms.TryGetValue("uHDistortAmp", out var values) || values.Length == 0) return false;
            double amp = values[0].Value(session.Timeline, time);
            return double.IsFinite(amp) && amp != 0;
        }
    }

    void RenderPresentationFrame(Session session, double time, bool notes, bool effects, Target output)
    {
        nativeInterludeState = session.Interludes?.At(time);
        RenderFrame(session, session.Interludes?.SongAt(time) ?? time, notes, effects, output);
    }

    void RenderFrame(Session session, double time, bool notes, bool effects, Target output)
    {
        ExportCancellation.ThrowIfCancellationRequested();
        using var performanceScope = PerformanceStats.Measure(PerformanceStats.Stage.Scene);
        // 首个绘制前批量采样全部原生轨道。别名、回调、逐帧绑定和渐变继续使用 C# 规则。
        session.Timeline.PrepareFrame(time);
        noteSkin.PrepareGreenleft(session, time);
        int width = session.Timeline.CustomResolutionAt(time, ViewerSettings.ValidWidth(session.Project.RenderWidth)), height = width * 9 / 16;
        if (RenderWidth != width)
        {
            canvas.Flush();
            scene.Resize(width, height);
            field.Resize(width, height);
            customEffects.Resize(width, height);
            nativeGimmick.Resize(width, height);
        }
        if (inspectionProxy == null) BeginWindowCapture(session);
        // Draw GUI Begin shades the destination pixels of the application-surface quad.
        // In particular, hdistort hashes each destination row's interpolated Y;
        // shading at source resolution and enlarging afterward repeats the hash.
        int outputWidth = effects && (session.Timeline.Get("fish", time) != 0 ||
            UsesHorizontalDistortion(session, time))
            ? Math.Max(width, (Math.Clamp(PresentationWidth, 320, 7680) + 15) / 16 * 16) : width;
        if (output.Texture.Width != outputWidth || output.Texture.Height != outputWidth * 9 / 16)
        {
            canvas.Flush();
            output.Resize(outputWidth, outputWidth * 9 / 16);
        }
        PrepareImages(session);
        var timeline = session.Timeline;
        double M(string n, int p = -1) => timeline.Get(n, time, p);
        // Base Draw_64 和 Custom Draw_74 采样玩法 application surface，其中仅包含部分 HUD。
        // PAUSE / Escape / score belong to the sampled source; combo、判定与底部信息在 proxy 之后按各自层级补画。
        bool nativeApplicationProxy = session.NativeApplicationProxyEnabled;
        bool applicationProxy = nativeApplicationProxy || session.Chart.ObjectName is "obj_base_gimmick" or "obj_custom_gimmick"
            && session.Chart.Proxies > 0 && session.HasProxyEvents;
        canvas.Begin(scene, RenderWidth, RenderHeight, 320, 180, new Color(0, 0, 0));
        nativeGimmick.DrawBackground(scene, session, time, effects);
        nativeGimmick.DrawRoomLayers(scene, session, time,
            minimumDepth: (int)(session.NativeGimmick.Data?.PlayfieldLayerDepth ?? int.MinValue));
        if (session.NativeGimmick.HasBehavior("target-track")) customGimmicks.DrawStars(session, time, false);
        nativeGimmick.DrawComponents(GimmickComponentStage.BeforeMask, session, time, scene, gameUi);
        // 仅在请求时检查 Starcrashers 的原始阶段画面。先将遮罩后实例和定向尘埃绘入场景，再乘上遮罩，顺序不能互换。
        string? scMaskProbe = session.NativeGimmick.HasBehavior("masked-starfield")
            ? Environment.GetEnvironmentVariable("KUROAKI_SC_MASK_VIEW") : null;
        if (scMaskProbe == "before-mask")
        {
            canvas.Pass(output, scene.Texture, canvas.Basic);
            return;
        }
        nativeGimmick.DrawMask(scene, session, time);
        if (scMaskProbe == "mask")
        {
            canvas.Pass(output, nativeGimmick.StarcrashersMaskProbeTexture, canvas.Basic);
            return;
        }
        if (scMaskProbe == "after-mask")
        {
            canvas.Pass(output, scene.Texture, canvas.Basic);
            return;
        }
        nativeSequence.Backgrounds(scene, session, time, effects);
        nativeGimmick.DrawParticles(session, time);
        nativeGimmick.DrawComponents(GimmickComponentStage.AfterRoom, session, time, scene, gameUi);
        // 深度 801：白色底衬使深度 700 处以乘算绘制的 jacket 可见。
        if (session.DistortBgEnabled && M("ditortedBG_alp") > 0)
        {
            canvas.Fill(new(0, 0, 320, 180), Color.White.Alpha(M("ditortedBG_alp")));
        }
        checker.Draw(session, time, 0, scene, RenderWidth, RenderHeight);
        customGimmicks.DrawStars(session, time, true);
        nativeGimmick.DrawComponents(GimmickComponentStage.BeforeJacket, session, time, scene, gameUi);
        if (session.NativeGimmick.Data?.Sequence?.SlashesBeforeJacket == true) nativeSequence.Slashes(session, time);
        DrawParticles(session, time);
        nativeGimmick.DrawComponents(GimmickComponentStage.BackParticles, session, time, scene, gameUi);
        if (session.Jackets.Glow && !nativeGimmick.DrawConfiguredJacket(session, time)) DrawJacket(session, time);
        nativeGimmick.DrawComponents(GimmickComponentStage.AfterJacket, session, time, scene, gameUi);
        if (session.NativeGimmick.Data?.BurstAfterJacket == true)
        {
            DrawParticles(session, time, burstsOnly: true);
        }
        if (effects && session.DistortBgEnabled && session.Jackets.Glow)
        {
            customEffects.RenderBackground(scene, session, time);
        }
        canvas.Begin(scene, RenderWidth, RenderHeight, 320, 180);
        double previousPriority = double.NegativeInfinity;
        bool lateJacketPending = !session.Jackets.Glow;
        void DrawLateJacket()
        {
            DrawImages(session, time, previousPriority, -490);
            DrawJacket(session, time);
            if (effects && session.DistortBgEnabled) customEffects.RenderBackground(scene, session, time);
            canvas.Begin(scene, RenderWidth, RenderHeight, 320, 180);
            previousPriority = -490;
            lateJacketPending = false;
        }
        // 背景 FX 层按深度反号成图片优先级，并夹在 -301 之内；相邻两次 DrawImages 的区间首尾相接，
        // 不能留空隙也不能重叠，否则同一批图片会漏画或画两遍。
        foreach (var layer in session.Fx.Layers.Where(l => l.Depth >= 0 && l.Name is "Effect_1" or "glow").OrderByDescending(l => l.Depth))
        {
            double priority = Math.Min(-301, -layer.Depth);
            if (lateJacketPending && priority > -490) DrawLateJacket();
            DrawImages(session, time, previousPriority, priority);
            if (effects)
            {
                customEffects.RenderBackdrop(scene, session, time, layer.Name);
            }
            previousPriority = priority;
        }
        if (lateJacketPending) DrawLateJacket();
        nativeGimmick.DrawComponents(GimmickComponentStage.FrontParticles, session, time, scene, gameUi);
        DrawImages(session, time, previousPriority, -301);
        checker.Draw(session, time, 1, scene, RenderWidth, RenderHeight);
        DrawImages(session, time, -301, -300);
        if (effects && session.Fx.Find("FX_zoom") is { Depth: >= 0 })
            customEffects.RenderBackdrop(scene, session, time, "FX_zoom");
        nativeGimmick.DrawStage(session, time, GimmickStages.BeforeRails, notes);
        DrawImages(session, time, -300, -260);
        customGimmicks.DrawSides(session, time);
        if (session.NativeGimmick.Data?.Sequence?.SlashesBeforeJacket != true) nativeSequence.Slashes(session, time);
        nativeGimmick.DrawStage(session, time, GimmickStages.BeforePlayfield, notes);
        nativeGimmick.DrawComponents(GimmickComponentStage.BeforePlayfield, session, time, scene, gameUi);
        DrawImages(session, time, -260, -255);
        customGimmicks.DrawLoreleiSides(session, time);
        DrawSlashes(session, time);
        DrawLoreleiSlashes(session, time);
        DrawImages(session, time, -255, -250);
        customGimmicks.DrawFireworks(scene, session, time);
        customGimmicks.DrawDf(session, time);
        nativeGimmick.DrawComponents(GimmickComponentStage.NeutralSlashes, session, time, scene, gameUi);
        DrawImages(session, time, -250, -200);
        canvas.Flush();
        // 特殊原生对象保留分段合成；Base / Custom 先组装完整画面再统一采样。
        bool proxyMode = !applicationProxy && session.NativeGimmick.Data?.DisableProxy != true && session.HasProxyEvents;
        DrawNotes(session, time, notes);
        CompositeField(session, time, proxyMode, clearFooter: session.NativeGimmick.Data?.ClearProxyFooter ?? true);
        // Base / Custom 只把 PAUSE / Escape / score 放进 application proxy。
        // 其它对象保持固定：非 application proxy 仍在这里按旧顺序绘制；application proxy 稍后补画。
        canvas.Begin(field, RenderWidth, RenderHeight, 320, 180, new(0, 0, 0, 0));
        gameUi.DrawProxyHud(session, time);
        if (!applicationProxy || nativeApplicationProxy)
        {
            gameUi.DrawFixedHud(session, time);
            nativeSequence.Hud(session, time);
        }
        canvas.Flush();
        canvas.Begin(scene, RenderWidth, RenderHeight, 320, 180);
        canvas.Quad(field.Texture, new(0, 0, 320, 180), Color.White.Alpha(proxyMode ? 1 - M("hom") : 1), shader: fieldComposite);
        canvas.Flush();
        // 优先级 >= 1000 的图片可以同时盖住音符与固定 HUD。
        // 它们仍然走原本的 proxy 变换，不要把谱面美术（包括伪造的 PAUSE/标题图片）
        // 变成固定在屏幕上的覆盖层。
        if ((!applicationProxy || nativeApplicationProxy) && session.Images.Items.Any(item => item.LayerPriority >= 1000))
        {
            canvas.Begin(field, RenderWidth, RenderHeight, 320, 180, new(0, 0, 0, 0));
            DrawImages(session, time, 1000, double.PositiveInfinity, field);
            canvas.Flush();
            CompositeField(session, time, proxyMode, clearFooter: false);
        }
        canvas.Begin(scene, RenderWidth, RenderHeight, 320, 180);
        canvas.Flush();
        // Custom 字幕已在 field 的 depth -10 绘制，不能在 cover 上方重复补画。
        if (session.Chart.ObjectName != "obj_custom_gimmick")
        {
            sceneFont.Draw(canvas, session, time);
        }
        canvas.Flush();
        if (applicationProxy && !nativeApplicationProxy)
        {
            // field 现在只包含允许随 proxy 移动的 application source。清空目标后重建固定侧边与 proxy，
            // 防止未变换的中央轨道泄漏出来。
            canvas.Pass(field, scene.Texture, canvas.Basic);
            BeginNativeProxySurface(session, time);
            CompositeField(session, time, true, clearFooter: true, destination: nativeProxySurface);
            ApplyNativeFeedback(session, time);
            canvas.Pass(scene, nativeProxySurface!.Texture, canvas.Basic);

            // Combo / judgement 属于 Draw GUI，留到 Final；歌曲信息、难度与 sequence HUD 仍参加后处理，
            // 但不进入 proxy。保留原来 fixed HUD 对 hom 的淡出语义。
            canvas.Begin(scene, RenderWidth, RenderHeight, 320, 180);
            using (canvas.Opacity(inspectionProxy == null ? (float)Math.Clamp(1 - M("hom"), 0, 1) : 0))
            {
                gameUi.DrawFixedHud(session, time);
                nativeSequence.Hud(session, time);
            }
            canvas.Flush();

            // 高优先级图片仍必须盖住固定 HUD，同时继续使用谱面自己的 proxy 变换。
            // 把这一层从 application snapshot 中拿出来单独合成，避免为了保留层级又把固定 HUD 捕获回去。
            if (session.Images.Items.Any(item => item.LayerPriority >= 1000))
            {
                canvas.Begin(field, RenderWidth, RenderHeight, 320, 180, new(0, 0, 0, 0));
                DrawImages(session, time, 1000, double.PositiveInfinity, field);
                canvas.Flush();
                CompositeField(session, time, true, clearFooter: false);
            }
        }
        // 到这里 scene 已包含 PAUSE / score、固定 HUD 与全部 VSP 图片，因此 fx_red 等公共后处理会覆盖它们；
        // combo / judgement 刻意留在 Final 之后的 GUI pass，不受 fx_red 影响。这个边界同时是 #9 / #11 的契约。
        // 后处理的回退优先级：关闭 effects 时只做一次 Basic 复制；对象有 post mode 时由对象链负责，
        // 并按 UseCommonPostProcessing 决定是否再套一层公共链；两者都没有时同样退回 Basic 复制。
        // 任何一条分支都必须把 scene 写进 Final，不能让 Final 留着上一帧内容。
        bool commonPost = session.NativeGimmick.Data?.UseCommonPostProcessing ?? true;
        bool postAfterApplicationProxy = nativeApplicationProxy && session.NativeGimmick.Data?.PostAfterApplicationProxy == true;
        bool unfilteredNativeProxy = nativeApplicationProxy && session.NativeGimmick.Data?.ApplicationProxyUsesUnfilteredSource == true;
        nativeGimmick.DrawSequenceSceneBackground(session, time);
        nativeGimmick.DrawStage(session, time, GimmickStages.BeforePost, notes);
        nativeGimmick.DrawComponents(GimmickComponentStage.BeforePost, session, time, scene, gameUi);
        if (!effects)
        {
            if (unfilteredNativeProxy) CaptureNativeProxySource(scene.Texture);
            canvas.Pass(output, scene.Texture, canvas.Basic);
        }
        else if (!postAfterApplicationProxy && session.NativeGimmick.Data is { } nativeDefinition
            && (nativeDefinition.PostModes.Count > 0 || nativeDefinition.PostPasses.Count > 0))
        {
            if (commonPost && unfilteredNativeProxy)
            {
                // This proxy taps the completed common room image, not the native object shader.
                // Quantize once before the fork, then feed the same snapshot to both consumers.
                var snapshot = NativeProxySourceTarget(scene.Texture);
                customEffects.Render(snapshot, scene.Texture, session, time, (target, input) => canvas.Pass(target, input, canvas.Basic));
                nativeGimmick.RenderPost(output, snapshot.Texture, session, time);
            }
            else if (commonPost)
                customEffects.Render(output, scene.Texture, session, time,
                    (target, input) => nativeGimmick.RenderPost(target, input, session, time));
            else
            {
                if (unfilteredNativeProxy) CaptureNativeProxySource(scene.Texture);
                nativeGimmick.RenderPost(output, scene.Texture, session, time);
            }
        }
        else if (commonPost)
        {
            if (session.NativeGimmick.Data != null && session.Chart.ObjectName is not ("obj_base_gimmick" or "obj_custom_gimmick"))
            {
                customEffects.Render(output, scene.Texture, session, time, (target, input) => canvas.Pass(target, input, canvas.Basic));
                if (unfilteredNativeProxy) CaptureNativeProxySource(output.Texture);
            }
            else customEffects.Render(output, scene.Texture, session, time);
        }
        else
        {
            if (unfilteredNativeProxy) CaptureNativeProxySource(scene.Texture);
            canvas.Pass(output, scene.Texture, canvas.Basic);
        }
        DrawNativeAfterEffects(session, time, notes, output, nativeApplicationProxy, effects && postAfterApplicationProxy);
        if (effects) RenderNativeComposite(session, time, output, afterGui: false);
        // 检查画面只包含所选 proxy，不包括固定的连击与剧情 HUD。
        if (inspectionProxy != null)
        {
            canvas.Flush();
            return;
        }
        canvas.Begin(output, output.Texture.Width, output.Texture.Height, 320, 180);
        // o_combodisplay / judgement 属于固定 GUI，不进入 application proxy，也不跟 uialpha 淡出。
        nativeGimmick.DrawComponents(GimmickComponentStage.EarlyGui, session, time, output, gameUi);
        gameUi.DrawGuiHud(session, time);
        DrawComboParticles(session, time);
        if (session.NativeGimmick.Data != null)
        {
            nativeGimmick.DrawGui(session, time, notes, text => gameUi.DrawNativeText(session, time, text));
            nativeGimmick.DrawComponents(GimmickComponentStage.Gui, session, time, output, gameUi);
            nativeSequence.Gui(session, time);
            nativeGimmick.DrawSequenceSceneGui(session, time);
            gameUi.DrawSequenceStory(session, time);
            nativeGimmick.DrawComponents(GimmickComponentStage.EndingGui, session, time, output, gameUi);

            nativeSequence.EndFade(session, time);
        }
        customGimmicks.DrawEndBlip(session, time);
        // 谱面内剧情不依赖原生 gimmick：任何自定义曲写了 custom_episode 都能触发，所以在门控之外。
        gameUi.DrawEpisodeStory(session, time);
        if (nativeInterludeState is { } interlude)
        {
            nativeGimmick.Interlude(session, interlude);
            gameUi.Interlude(session, interlude);
        }
        if (session.Chart.ObjectName != "obj_custom_gimmick" && session.NativeGimmick.Data?.UseCommonWhiteFlash != false && M("wflash") > 0)
        {
            canvas.Fill(new(0, 0, 320, 180), Color.White.Alpha(M("wflash")));
        }
        nativeGimmick.DrawComponents(GimmickComponentStage.Cover, session, time, output, gameUi);
        canvas.Flush();
        if (effects) RenderNativeComposite(session, time, output, afterGui: true);
    }

    /// <summary>结果与除数同号的取模；负时间或负角度不会落到负区间。</summary>
    static double Mod(double n, double d) => (n % d + d) % d;
    /// <summary>二分定位第一个 key 不小于 time 的元素。依赖列表已按时间升序，这里不排序也不校验。</summary>
    static int LowerBound<T>(List<T> list, double time, Func<T, double> key)
    {
        int lo = 0, hi = list.Count;
        while (lo < hi)
        {
            int m = (lo + hi) / 2;
            if (key(list[m]) < time)
            {
                lo = m + 1;
            }
            else
            {
                hi = m;
            }
        }
        return lo;
    }

    /// <summary>
    /// 音符盖住哪几条 chip 轨（闭区间行号 0-3）。编辑器时间轴按这个把只读音符画成真实宽窄，
    /// 于是轨道里的音符和时间轴里的音符对同一个 type/lane 永远给出同一个宽度，不会各画各的。
    /// </summary>
    /// <param name="type">来源音符类型编号。</param>
    /// <param name="lane">音符的轨道编号。</param>
    /// <returns>音符所占首尾轨道，无法取得时为 null。</returns>
    public (int First, int Last)? NoteLanes(int type, int lane) => noteSkin.Lanes(type, lane);

    /// <summary>按与构造相反的次序释放：子渲染器和纹理先于目标与 shader。调用前应确保引用这些资源的批次已经提交。</summary>
    public void Dispose()
    {
        DisposeNativeFeedback();
        nativeCompositeInput?.Dispose();
        nativeApplicationSnapshot?.Dispose();
        nativeProxySource?.Dispose();
        jacketTexture?.Dispose();
        customEffects.Dispose();
        customGimmicks.Dispose();
        nativeSequence.Dispose();
        nativeGimmick.Dispose();
        checker.Dispose();
        gameUi.Dispose();
        sceneFont.Dispose();
        noteSkin.Dispose();
        if (judgmentAtlas != null) foreach (var texture in judgmentAtlas.Values.Distinct()) texture.Dispose();
        laneTexture.Dispose();
        holdOverlay.Dispose();
        foreach (var texture in dustTextures.Concat(noteParticles))
        {
            texture.Dispose();
        }
        foreach (var texture in customTextures.Values)
        {
            texture.Dispose();
        }
        scene.Dispose();
        field.Dispose();
        Final.Dispose();
        windowField?.Dispose();
        proxyShader.Dispose();
        projectiveProxyShader.Dispose();
        proxyGuideShader.Dispose();
        proxyInspection?.Dispose();
        fieldComposite.Dispose();
    }
}
