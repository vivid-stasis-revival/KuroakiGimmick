using ProxyBoundary = KenomaGMK.Graphics.Scene.RenderPipeline.ProxyBoundary;
using FramePipeline = KenomaGMK.Graphics.Scene.RenderPipeline;
// 将房间、游戏区域、原版及自定义演出合成到场景与呈现目标。

using System.Numerics;
using KenomaGMK.Runtime.Effects;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

/// <summary>
/// 场景合成协调器。对象背景、资源图层、轨道、固定 HUD 与后处理按显式边界组织；预览和视频导出共用此入口。
/// </summary>
public sealed partial class SceneRenderer : IDisposable
{
    internal const string CompositeFragmentSource = "#version 330 core\nin vec2 v_vTexcoord;in vec4 v_vColour;uniform sampler2D gm_BaseTexture;out vec4 fragColor;void main(){vec4 c=texture(gm_BaseTexture,v_vTexcoord);if(c.a>0.)c.rgb/=c.a;fragColor=c*v_vColour;}";

    readonly Canvas canvas;
    internal string? CaptureNextFramePasses { get; set; }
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
    /// <summary>fieldComposite 把透明目标里的预乘 RGB 还原为直通 alpha。</summary>
    readonly Shader fieldComposite;
    readonly List<KenomaGMK.Graphics.Scene.RenderPipeline.ProxyQuadDraw> proxyDraws = [];
    /// <summary>游玩轨道底边，320×180 逻辑空间的 y=165。音符在此裁剪，footer 位于其下方。</summary>
    const float TrackBottom = KenomaGMK.Graphics.Scene.PlayfieldLayerBands.TrackBottom;
    /// <summary>scene 是不透明的合成底；field 是透明的轨道层，必须经 fieldComposite 反预乘后才能贴回 scene。</summary>
    readonly KenomaGMK.SDL3.FrameTargets<Target> attachments;
    Target scene => attachments[FramePipeline.Attachment.World];
    Target field => attachments[FramePipeline.Attachment.Field];
    /// <summary>窗口或导出画布。GUI Begin、GUI、GUI End 共享此目标，不改变玩法表面。</summary>
    public Target Final { get; }
    internal FramePipeline.Extent ApplicationSize => attachments.Application;
    internal FramePipeline.Extent? GuiArtworkSize { get; private set; }
    int RenderWidth => attachments.Application.Width;
    int RenderHeight => attachments.Application.Height;
    /// <summary>窗口或导出器提供的呈现像素宽度；未绑定时保留源画布尺寸。</summary>
    public int PresentationWidth { get; set; } = FramePipeline.LogicalExtent.Width;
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
    readonly double[] noteAlphaCache = new double[KenomaGMK.Graphics.Notes.NoteGeometry.LogicalLaneCount];
    const int MotionChunkSize = 4096;
    readonly KenomaGMK.Graphics.Notes.NoteHoldPhase[] holdPhases = new KenomaGMK.Graphics.Notes.NoteHoldPhase[MotionChunkSize];
    readonly Note[] rustNoteCandidates = new Note[MotionChunkSize];
    readonly uint[] rustCandidateIndices = new uint[MotionChunkSize];
    readonly KenomaGMK.Native.MotionInput[] rustLaneInputs = new KenomaGMK.Native.MotionInput[KenomaGMK.Graphics.Notes.NoteGeometry.LogicalLaneCount];
    readonly KenomaGMK.Native.MotionInput[] rustMotionInputs = new KenomaGMK.Native.MotionInput[MotionChunkSize];
    readonly KenomaGMK.Native.MotionOutput[] rustMotionOutputs = new KenomaGMK.Native.MotionOutput[MotionChunkSize];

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
        Texture Common(string name) => Texture.Load(g, Path.Combine(Paths.Assets, "GameCommon", name + ".png"));
        laneTexture = Common("sp_laneOverlay");
        laneBeam = CreateLaneBeam(g);
        holdOverlay = Common("sp_holdnote_overlay");
        dustTextures = Enumerable.Range(0, 4).Select(i => Common("pt_diamonddust_" + i)).ToArray();
        noteParticles = Enumerable.Range(0, 5).Select(i => Common("sp_noteparticle_" + i)).ToArray();
        BuildJudgmentAtlas(g);
        // 绘制进透明离屏目标存下的是预乘 RGB。在常规 source-alpha 混合之前先还原回直通 alpha，
        // 使 lane/音符的 alpha 只被乘一次。把它折进 Basic、或当成冗余删掉，都会让 alpha 被乘两次。
        fieldComposite = new(g, Canvas.VertexSource,
            CompositeFragmentSource);
        checker = new(c,fieldComposite);
        proxyGuideShader = new(g, ProxyGuideVertexSource, ProxyGuideFragmentSource);
        attachments = new((slot,w,h)=>new(g,w,h,linear:FramePipeline.LinearSampling(slot)),t=>t.Dispose(),_=>canvas.Flush());
        Final = new(g, 320, 180);
        customEffects = new(canvas,attachments);
        customGimmicks = new(canvas,attachments);
        nativeGimmick = new(canvas,attachments,fieldComposite,customEffects.SharedNoisePage);
        nativeSequence = new(canvas, nativeGimmick, customEffects, attachments);
    }

    /// <summary>
    /// 每帧只从给定 time 求值。逻辑空间固定 320×180，RenderWidth 仅改变离屏分辨率。
    /// 全帧顺序由共享 RenderPipeline.CompileFrame 决定；宿主在世界内容阶段提交分深度的谱面绘制。
    /// BeforeRails、BeforePlayfield、FixedJudgment 及 DrawImages(min,max) 仍保留原有内容边界；
    /// Base / Custom 组装完整 application surface 后统一变换 Proxy；特殊原生对象保留分段变换。
    /// 玩法表面和最终 GUI 目标独立定尺寸，改变目标前先 Flush。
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
    internal void RenderInteractivePresentation(Session session, (double Presentation, ChartPlaybackRoute? Route, double Elapsed) position, bool notes, bool effects) =>
        RenderWithNativeFeedback(session, session.ScenePresentationTime(position.Presentation), notes, effects,
            interactive: true, route: position.Route, elapsed: position.Elapsed);

    internal void RenderExportFrame(Session session, ChartPlaybackRoute route, double elapsed, bool presentationRoute, bool notes, bool effects)
    {
        double time = route.ChartAt(elapsed);
        if (presentationRoute) RenderPresentation(session,time,notes,effects);
        else RenderWithNativeFeedback(session,session.ScenePresentationTime(time),notes,effects,
            route: route, elapsed: elapsed);
    }

    NativeInterludeState? nativeInterludeState;

    void RenderPresentationFrame(Session session, double time, bool notes, bool effects, Target output)
    {
        nativeInterludeState = session.Interludes?.At(time);
        RenderFrame(session, session.Interludes?.SongAt(time) ?? time, notes, effects, output,
            session.Interludes?.MaximizeApplicationAt(time) == true);
    }

    void RenderFrame(Session session, double time, bool notes, bool effects, Target finalTarget, bool maximizeApplication = false)
    {
        ExportCancellation.ThrowIfCancellationRequested();
        using var performanceScope = PerformanceStats.Measure(PerformanceStats.Stage.Scene);
        // 首个绘制前批量采样全部原生轨道。别名、回调、逐帧绑定和渐变继续使用 C# 规则。
        var timeline = session.Timeline;
        timeline.PrepareFrame(time);
        noteSkin.PrepareGreenleft(session, time);
        var definition = session.NativeGimmick.Data;
        var proxyPlacement = session.FrameProxy;
        var source = FramePipeline.SourceGrid(timeline.CustomResolutionAt(time, ViewerSettings.ValidWidth(session.Project.RenderWidth)));
        var drawable = FramePipeline.SourceGrid((Math.Clamp(PresentationWidth, 320, 7680) + 15) / 16 * 16);
        if (maximizeApplication) source = FramePipeline.DrawableExtent(source, drawable);
        var (grid, activeComposite) = FrameBinding.ResolveSurfaces(source, drawable, definition, timeline.Callbacks,
            time, proxyPlacement, effects);
        int width=grid.Width, height=grid.Height;
        if (RenderWidth != width)
        {
            canvas.Flush();
            attachments.SetApplication(grid);
            customEffects.Resize(width, height);
            nativeGimmick.Resize(width, height);
        }
        if (inspectionProxy == null) BeginWindowCapture(session);
        PrepareImages(session);
        double M(string n, int p = -1) => timeline.Get(n, time, p);
        bool legacyUi = timeline.LegacyUiAt(time) && Legacy200Assets.Available;
        var playfield = NativeSequenceEmitter.EvaluatePlayfieldOverlays(
            session.Chart.ObjectName,
            definition,
            proxyPlacement,
            session.HasProxyEvents,
            notes,
            legacyUi,
            session.NativeGimmick.HasStage(GimmickStages.FixedJudgment),
            session.Project.LaneBeamOpacity,
            name => M(name));
        // Base Draw_64 和 Custom Draw_74 采样玩法 application surface，其中仅包含部分 HUD。
        // PAUSE / Escape / score 位于采样源。Combo 与判定按对象的 Draw End / GUI 分支分派。
        bool nativeApplicationProxy=proxyPlacement==ProxyBoundary.AfterRoom;
        bool applicationProxy=FramePipeline.UsesApplicationProxy(proxyPlacement);
        bool common=effects&&(definition?.UseCommonPostProcessing??true);
        bool nativePost=definition is {} d&&(d.PostModes.Count!=0||d.PostPasses.Count!=0);
        bool defaultMain=common&&(definition==null||session.Chart.ObjectName is "obj_base_gimmick" or "obj_custom_gimmick");
        var roomPlan=common?customEffects.PlanRoom(session,time):default;
        string? maskProbe=session.NativeGimmick.HasBehavior("masked-starfield")?Environment.GetEnvironmentVariable("KUROAKI_SC_MASK_VIEW"):null;
        var frame=FramePipeline.BuildComposition(
            proxyPlacement,
            worldForeground:true,
            mask:definition?.MaskLayers.Count>0 || maskProbe is "mask" or "after-mask",
            roomFilters:common,
            objectShader:effects&&(nativePost||defaultMain),
            postAfterProxy:definition?.PostAfterApplicationProxy==true,
            quantize:roomPlan.Terminal,
            unfilteredProxy:definition?.ApplicationProxyUsesUnfilteredSource==true,
            afterEffects:session.NativeGimmick.HasStage(GimmickStages.AfterEffects),
            composite:activeComposite!=null,
            compositeAfterGui:definition?.CompositeAfterGui==true,
            compositeSource:definition?.CompositeSource,
            inspectApplication:inspectionProxy!=null || maskProbe is "before-mask" or "mask" or "after-mask",
            finalGui:activeComposite!=null && definition?.CompositeAfterGui==true) with
        {
            // Desktop already draws feedback inside the window, before its shader.
            HudBeforePost = activeComposite != "desktop" &&
                RoomEffectEvaluator.FeedbackBeforePost(definition, name => M(name))
        };
        var presentation = FramePipeline.PlanPresentation(grid, drawable, frame, activeComposite);
        if (finalTarget.Texture.Width != presentation.Output.Width || finalTarget.Texture.Height != presentation.Output.Height)
        {
            canvas.Flush();
            finalTarget.Resize(presentation.Output.Width, presentation.Output.Height);
        }
        var output = presentation.SeparateWorld
            ? attachments.ForPass(FramePipeline.Attachment.PreGuiWorld, presentation.World) : finalTarget;
        var traceDirectory=CaptureNextFramePasses;
        CaptureNextFramePasses=null;
        int traceIndex=0;
        void Trace(FramePipeline.FramePass pass,Texture image)
        {
            canvas.Flush();
            byte[] rgba=canvas.Gpu.Read(image);
            string path=Path.Combine(traceDirectory!, $"{++traceIndex:D2}-{pass}.png");
            using var stream=new FileStream(path,FileMode.CreateNew);
            new StbImageWriteSharp.ImageWriter().WritePng(rgba,image.Width,image.Height,
                StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha,stream);
        }
        if (finalTarget == Final) GuiArtworkSize = null;
        FramePipeline.ExecuteFrame(frame, scene.Texture, new FramePipeline.FrameOperations<Texture>
        {
            Geometry = DrawLayer,
            Trace = traceDirectory==null ? null : Trace,
            Capture = (input, slot) =>
            {
                var snapshot = attachments[slot];
                canvas.Pass(snapshot, input, canvas.Basic);
                return snapshot.Texture;
            },
            WritableWorld = ResolveOutput,
            Present = input =>
            {
                output = finalTarget;
                return ResolveOutput(input);
            },
            RoomFilters = input => customEffects.RenderRoom(input, session, time, roomPlan),
            Quantize = (input, grid) =>
            {
                var target = grid == FramePipeline.WriteGrid.InputScratch ? customEffects.Intermediate(input) : output;
                customEffects.Quantize(target, input, session, time, roomPlan);
                return target.Texture;
            },
            ObjectShader = (input, grid) =>
            {
                if (presentation.PostToOutput) output = finalTarget;
                var target = grid == FramePipeline.WriteGrid.OutputScratch ? customEffects.Intermediate(output.Texture) : output;
                if (nativePost) nativeGimmick.RenderPost(target, input, session, time);
                else customEffects.RunMain(target, input, session, time);
                return target.Texture;
            },
            Proxy = (input, late) =>
            {
                if (!late) { DrawEarlyProxy(); return input; }
                canvas.Pass(field, input, canvas.Basic);
                var proxy = BeginNativeProxySurface();
                CompositeField(session, time, true, proxy);
                ApplyNativeFeedback(session, time);
                return proxy.Texture;
            },
            Composite = (world, source, kind, _) =>
            {
                if (presentation.Desktop)
                {
                    // obj_times_gimmick disables drawInGui for combo, judgement and early/late.
                    // Draw End precedes the window shader and every translated/split copy.
                    ResolveOutput(world);
                    canvas.Begin(output, output.Texture.Width, output.Texture.Height, 320, 180);
                    DrawFeedbackHud();
                    canvas.Flush();
                    nativeGimmick.RenderDesktopComposite(finalTarget, output.Texture, session, time, gameUi);
                    output = finalTarget;
                    return output.Texture;
                }
                ResolveOutput(world);
                RenderNativeComposite(session, time, output, kind == FramePipeline.FrameImage.Current ? output.Texture : source, kind);
                return output.Texture;
            }
        });

        Texture ResolveOutput(Texture input)
        {
            if (input != output.Texture) canvas.Pass(output, input, canvas.Basic, preserveAlpha: timeline.IsCustomGimmick);
            return output.Texture;
        }

        bool DrawLayer(FramePipeline.FramePass pass, Texture input)
        {
            switch (pass)
            {
                case FramePipeline.FramePass.Background:
                    DrawWorldBackground();
                    if (maskProbe == "before-mask") { canvas.Pass(finalTarget, scene.Texture, canvas.Basic); return false; }
                    break;
                case FramePipeline.FramePass.Mask:
                    nativeGimmick.DrawMask(scene, session, time);
                    if (maskProbe is "mask" or "after-mask")
                    {
                        canvas.Pass(finalTarget, maskProbe == "mask" ? nativeGimmick.StarcrashersMaskProbeTexture : scene.Texture, canvas.Basic);
                        return false;
                    }
                    break;
                case FramePipeline.FramePass.WorldGeometry: DrawWorldGeometry(); break;
                case FramePipeline.FramePass.WorldForeground: DrawWorldForeground(); break;
                case FramePipeline.FramePass.DrawEndFeedback:
                    canvas.Begin(input == output.Texture ? output : customEffects.RoomTarget(input, scene),
                        input.Width, input.Height, 320, 180);
                    DrawFeedbackHud(); canvas.Flush(); break;
                case FramePipeline.FramePass.AfterEffects:
                    canvas.Begin(output, output.Texture.Width, output.Texture.Height, 320, 180);
                    nativeGimmick.DrawStage(session, time, GimmickStages.AfterEffects, notes); canvas.Flush(); break;
                case FramePipeline.FramePass.Gui: DrawGuiContent(); break;
                case FramePipeline.FramePass.FinalGui:
                    canvas.Begin(output, output.Texture.Width, output.Texture.Height, 320, 180);
                    DrawFeedbackHud(); canvas.Flush(); break;
                default: throw new InvalidOperationException("Unexpected KG geometry pass: " + pass);
            }
            return true;
        }
        void DrawFeedbackHud()
        {
            gameUi.DrawGuiHud(session,time);
            DrawComboParticles(session,time);
        }

        void DrawWorldBackground()
        {
            canvas.Begin(scene, RenderWidth, RenderHeight, 320, 180, new Color(0, 0, 0));
            nativeGimmick.DrawBackground(scene, session, time, effects);
            nativeGimmick.DrawRoomLayers(scene, session, time,
                minimumDepth: playfield.WorldBackgroundRoomLayerMinDepth);
            if (playfield.DrawWorldBackgroundStars) customGimmicks.DrawStars(session, time, false);
            nativeGimmick.DrawComponents(GimmickComponentStage.BeforeMask, session, time, scene, gameUi);
        }

        void DrawWorldGeometry()
        {
            nativeSequence.Backgrounds(scene, session, time, effects);
            nativeGimmick.DrawParticles(session, time);
            nativeGimmick.DrawComponents(GimmickComponentStage.AfterRoom, session, time, scene, gameUi);
            // DrawWorldBackground 已清为不透明黑。6222 的 Background 会完全盖住
            // depth > 1000 的普通 VSP；其前方到白底之间的图片必须在这里画一次。
            if (session.Fx.HasOpaqueGameplayBackground && session.Images.Items.Count != 0)
            {
                var range = KenomaGMK.Graphics.Scene.RoomFilterOrder.GameplayBackgroundImages;
                DrawImages(session, time, range.Minimum, range.Maximum);
            }
            // 深度 801：白色底衬使深度 700 处以乘算绘制的 jacket 可见。
            if (session.DistortBgEnabled && M("ditortedBG_alp") > 0)
            {
                // GM quantizes draw_set_alpha to a byte and uses SrcAlpha on alpha too.
                // At 0.5 the black-backed surface must read (127,127,127,191), not (128,128,128,255).
                double alpha = Math.Floor(Math.Clamp(M("ditortedBG_alp"), 0, 1) * 255) / 255;
                canvas.Blend(KenomaGMK.Graphics.SurfaceBlend.Alpha with { MatchAlpha = true });
                try { canvas.Fill(new(0, 0, 320, 180), Color.White.Alpha(alpha)); }
                finally { canvas.Blend(KenomaGMK.Graphics.SurfaceBlend.Alpha); }
            }
            checker.Draw(session, time, 0, scene, RenderWidth, RenderHeight);
            customGimmicks.DrawStars(session, time, true);
            nativeGimmick.DrawComponents(GimmickComponentStage.BeforeJacket, session, time, scene, gameUi);
            if (session.NativeGimmick.Data?.Sequence?.SlashesBeforeJacket == true) nativeSequence.Slashes(session, time);
            DrawParticles(session, time);
            nativeGimmick.DrawComponents(GimmickComponentStage.BackParticles, session, time, scene, gameUi);
            bool customJacket = session.Jackets.CustomLayout;
            if (!customJacket && session.Jackets.Glow && !nativeGimmick.DrawConfiguredJacket(session, time)) DrawJacket(session, time);
            nativeGimmick.DrawComponents(GimmickComponentStage.AfterJacket, session, time, scene, gameUi);
            if (session.NativeGimmick.Data?.BurstAfterJacket == true)
            {
                DrawParticles(session, time, burstsOnly: true);
            }
            bool distort = effects && session.DistortBgEnabled;
            canvas.Begin(scene, RenderWidth, RenderHeight, 320, 180);
            KenomaGMK.Graphics.Scene.RoomFilterOrder.DrawBackdrop(session.Fx.Layers,
                static layer=>KenomaGMK.Graphics.Scene.RoomFilterOrder.Band(layer.Name,layer.Depth),static layer=>layer.Depth,
                layer=>{ if(effects) customEffects.RenderBackdrop(scene,session,time,layer.Name); },
                (low,high)=>DrawImages(session,time,low,high),
                ()=>nativeGimmick.DrawComponents(GimmickComponentStage.FrontParticles,session,time,scene,gameUi),
                ()=>checker.Draw(session,time,1,scene,RenderWidth,RenderHeight),
                lateJacket: session.Jackets.Glow ? null : DrawJacketLayer,
                blur698: distort && M("BG_blurRadius") != 0 ? DrawBlur : null,
                earlyJacket: customJacket && session.Jackets.Glow ? DrawJacketLayer : null,
                gameplayBackground: session.Fx.HasOpaqueGameplayBackground);
            void DrawJacketLayer()
            {
                DrawJacket(session,time);
                if (distort) customEffects.RenderBackground(scene, session, time, RoomEffectEvaluator.BackgroundStage.JacketHeatHaze);
                canvas.Begin(scene,RenderWidth,RenderHeight,320,180);
            }
            void DrawBlur()
            {
                customEffects.RenderBackground(scene, session, time, RoomEffectEvaluator.BackgroundStage.Blur698);
                canvas.Begin(scene,RenderWidth,RenderHeight,320,180);
            }
            nativeGimmick.DrawStage(session, time, GimmickStages.BeforeRails, notes);
            DrawImages(session, time, KenomaGMK.Graphics.Scene.RoomFilterOrder.BeforeRailsPriority, -260);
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
            DrawImages(session, time, -250, KenomaGMK.Graphics.Scene.PlayfieldLayerBands.PreFieldMaxPriority);
            canvas.Flush();
            // 特殊原生对象保留分段合成；Base / Custom 先组装完整画面再统一采样。
            bool proxyMode = proxyPlacement==ProxyBoundary.Field;
            DrawNotes(session, time, in playfield);
            CompositeField(session, time, proxyMode);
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
                DrawImages(session, time, KenomaGMK.Graphics.Scene.PlayfieldLayerBands.BeforeHudMaxPriority, double.PositiveInfinity, field);
                canvas.Flush();
                CompositeField(session, time, proxyMode);
            }
            canvas.Begin(scene, RenderWidth, RenderHeight, 320, 180);
            canvas.Flush();
            if (playfield.DrawWorldSubtitles)
            {
                sceneFont.Draw(canvas, session, time);
            }
            canvas.Flush();
        }

        void DrawEarlyProxy()
        {
            // field 现在只包含允许随 proxy 移动的 application source。清空目标后重建固定侧边与 proxy，
            // 防止未变换的中央轨道泄漏出来。
            // CGMK composites the VSP foreground into the application before the
            // depth -3000 proxy. Its side strips and proxy copies share this RGBA source.
            bool customProxy = FramePipeline.UsesCustomSurfaceProxy(timeline.IsCustomGimmick, proxyPlacement);
            const double hud = KenomaGMK.Graphics.Scene.PlayfieldLayerBands.BeforeHudMaxPriority;
            double remaining = customProxy ? FramePipeline.CustomProxyPriority : hud;
            if (customProxy && session.Images.Items.Any(item => item.DrawPriority >= hud && item.DrawPriority < remaining))
                DrawImages(session, time, hud, remaining);
            canvas.Pass(field, scene.Texture, canvas.Basic, matchAlpha: customProxy);
            BeginNativeProxySurface();
            CompositeField(session, time, true, destination: nativeProxySurface);
            ApplyNativeFeedback(session, time);
            canvas.Pass(scene, nativeProxySurface!.Texture, canvas.Basic, matchAlpha: customProxy);

            // Combo / judgement 属于 Draw GUI，留到 Final；歌曲信息、难度与 sequence HUD 仍参加后处理，
            // 但不进入 proxy。保留原来 fixed HUD 对 hom 的淡出语义。
            canvas.Begin(scene, RenderWidth, RenderHeight, 320, 180);
            using (canvas.Opacity(inspectionProxy == null ? (float)Math.Clamp(1 - M("hom"), 0, 1) : 0))
            {
                gameUi.DrawFixedHud(session, time);
                nativeSequence.Hud(session, time);
            }
            canvas.Flush();

            // Draw later CGMK layers on the resolved surface, never through the proxy twice.
            if (session.Images.Items.Any(item => item.DrawPriority >= remaining))
            {
                if (customProxy) DrawImages(session, time, remaining, double.PositiveInfinity);
                else
                {
                    canvas.Begin(field, RenderWidth, RenderHeight, 320, 180, new(0, 0, 0, 0));
                    DrawImages(session, time, remaining, double.PositiveInfinity, field);
                    canvas.Flush();
                    CompositeField(session, time, true);
                }
            }
        }

        void DrawWorldForeground()
        {
            if (NativeChartCaptions.At(session.NativeGimmick.ChartCaption, time) is { } caption)
            {
                canvas.Begin(scene, RenderWidth, RenderHeight, 320, 180);
                gameUi.DrawBehaviorLabel(session, caption.Header);
                if (caption.Body.Text.Length > 0) gameUi.DrawBehaviorLabel(session, caption.Body);
                canvas.Flush();
            }
            nativeGimmick.DrawSequenceSceneBackground(session, time);
            nativeGimmick.DrawStage(session, time, GimmickStages.BeforePost, notes);
            nativeGimmick.DrawComponents(GimmickComponentStage.BeforePost, session, time, scene, gameUi);
        }

        void DrawGuiContent()
        {
            nativeGimmick.BeginGuiArtwork();
            canvas.Begin(output, output.Texture.Width, output.Texture.Height, 320, 180);
            // Draw End、桌面窗口和独立 FinalGui 已经各有自己的反馈位置。
            nativeGimmick.DrawComponents(GimmickComponentStage.EarlyGui, session, time, output, gameUi);
            bool guiFeedback = !frame.HudBeforePost && !frame.FinalGui && !presentation.Desktop;
            // When Step switches feedback from Draw End to Draw GUI, its
            // depth (-380) is in front of the object's own fade (0).
            bool switched = definition is { HudBeforePost: true, HudAfterPostWhenPositive: not null };
            if (guiFeedback && !switched) DrawFeedbackHud();
            if (session.NativeGimmick.Data != null)
            {
                nativeGimmick.DrawGui(session, time, notes, text => gameUi.DrawNativeText(session, time, text));
                if (guiFeedback && switched) DrawFeedbackHud();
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
            if (playfield.DrawCommonWhiteFlash && M("wflash") > 0)
            {
                canvas.Fill(new(0, 0, 320, 180), Color.White.Alpha(M("wflash")));
            }
            nativeGimmick.DrawComponents(GimmickComponentStage.Cover, session, time, output, gameUi);
            canvas.Flush();
            // A GUI-End filter sampling the application replaces the preceding GUI draw.
            if (finalTarget == Final && !(frame.Composite && frame.CompositeAfterGui && frame.CompositeApplication))
                GuiArtworkSize = nativeGimmick.GuiArtworkSize;
        }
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
        jacketTexture?.Dispose();
        jacketSurface?.Dispose();
        nativeGimmick.Dispose();
        customGimmicks.Dispose();
        customEffects.Dispose();
        checker.Dispose();
        gameUi.Dispose();
        sceneFont.Dispose();
        noteSkin.Dispose();
        if (judgmentAtlas != null) foreach (var texture in judgmentAtlas.Values.Distinct()) texture.Dispose();
        laneTexture.Dispose();
        laneBeam.Dispose();
        foreach (var texture in legacySprites.Values) texture.Dispose();
        holdOverlay.Dispose();
        foreach (var texture in dustTextures.Concat(noteParticles))
        {
            texture.Dispose();
        }
        foreach (var texture in customTextures.Values)
        {
            texture.Dispose();
        }
        attachments.Dispose();
        Final.Dispose();
        windowField?.Dispose();
        proxyGuideShader.Dispose();
        proxyInspection?.Dispose();
        fieldComposite.Dispose();
    }
}
