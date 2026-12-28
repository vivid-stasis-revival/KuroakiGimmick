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
    readonly ScenePresentation guiCommands = new();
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
        var drawable = FramePipeline.SourceGrid((Math.Clamp(PresentationWidth, 320, 7680) + 15) / 16 * 16);
        string? maskProbe=session.NativeGimmick.HasBehavior("masked-starfield")?Environment.GetEnvironmentVariable("KUROAKI_SC_MASK_VIEW"):null;
        var sample = new SceneSample(timeline,time,time,session.RoomFxSeconds(time,customEffects.RoomPlayback));
        var layout = ScenePlanner.Evaluate(sample,new SceneView(session.Chart.ObjectName, session.Fx,
            proxyPlacement,drawable,ViewerSettings.ValidWidth(session.Project.RenderWidth))
        {
            Effects=effects, Maximize=maximizeApplication, KeepNeutralMain=true,
            InspectApplication=inspectionProxy != null || maskProbe is "before-mask" or "mask" or "after-mask",
            ProbeMask=maskProbe is "mask" or "after-mask",
            Notes=notes, LegacyAvailable=Legacy200Assets.Available, LaneBeamOpacity=session.Project.LaneBeamOpacity,
            HasProxyEvents=session.HasProxyEvents,
            HasFixedJudgment=session.NativeGimmick.HasStage(GimmickStages.FixedJudgment),
            HasAfterEffects=session.NativeGimmick.HasStage(GimmickStages.AfterEffects),
            NonBaseEffects=session.NonBaseFxEnabled, DistortBackground=session.DistortBgEnabled,
            JacketGlow=session.Jackets.Glow, GameplayGlow=session.Project.GameplayGlow,
            KeepBackdropHistory=session.UsesBackdropHistory,
            KeepForegroundHistory=session.UsesForegroundHistory
        });
        var grid=layout.Application;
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
        var playfield=layout.Playfield;
        var fieldPlan=FieldComposition.From(layout, inspectionProxy != null);
        var fieldTarget=new FieldTarget(this, session, time, playfield);
        var frame=layout.Frame;
        var presentation=layout.Presentation;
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
        guiCommands.Evaluate(timeline,time,0,name=>M(name),v=>v.Value(timeline,time),
            text=>gameUi.MeasureStory(session,text),session.EffectiveStoryContext,gameUi.EpisodeSequence(session),
            nativeInterludeState);
        var execution = new SceneExecution<Texture>(layout)
        {
            Background = _ => DrawWorldBackground(),
            Mask = _ => nativeGimmick.DrawMask(scene, session, time),
            Inspect = maskProbe == null ? null : InspectMask,
            Components = stage => nativeGimmick.DrawComponents(stage, session, time,
                SceneComposition.IsGuiComponent(stage) ? output : scene, gameUi),
            Room = _ =>
            {
                nativeSequence.Backgrounds(scene, session, time, effects);
                nativeGimmick.DrawParticles(session, time);
            },
            Backdrop = new()
            {
                BindWorld = () => canvas.Begin(scene, RenderWidth, RenderHeight, 320, 180),
                Backing = DrawBacking,
                Checker = stage => checker.Draw(session, time, stage, scene, RenderWidth, RenderHeight),
                MaskStars = () => customGimmicks.DrawStars(session, time, true),
                SequenceSlashes = () => nativeSequence.Slashes(session, time),
                Dust = after => DrawParticles(session, time, burstsOnly:after),
                Jacket = pose => DrawJacket(session, time, pose),
                ConfiguredJacket = () => nativeGimmick.DrawConfiguredJacket(session, time),
                Filter = (pass, layer, keep) => customEffects.RenderBackdrop(scene, session, time, pass, layer, keep)
            },
            Images = (lo,hi) => DrawImages(session, time, lo, hi),
            Stage = stage => nativeGimmick.DrawStage(session, time, stage, notes),
            FieldDecorations = () => customGimmicks.DrawSides(session, time),
            Slashes = () =>
            {
                customGimmicks.DrawLoreleiSides(session, time);
                DrawSlashes(session, time);
                DrawLoreleiSlashes(session, time);
            },
            Fireworks = () =>
            {
                customGimmicks.DrawFireworks(scene, session, time);
                customGimmicks.DrawDf(session, time);
            },
            Playfield = _ => fieldPlan.Draw(fieldTarget),
            Foreground = _ => DrawWorldForeground(),
            BindAfterEffects = _ => canvas.Begin(output, output.Texture.Width, output.Texture.Height, 320, 180),
            BeginGui = _ =>
            {
                nativeGimmick.BeginGuiArtwork();
                canvas.Begin(output, output.Texture.Width, output.Texture.Height, 320, 180);
            },
            Artwork = () =>
            {
                if (definition != null) nativeGimmick.DrawStage(session,time,GimmickStages.Gui,notes,
                    label=>gameUi.DrawBehaviorLabel(session,label));
            },
            Presentation = guiCommands,
            PresentationTarget = new(
                cmd=>nativeGimmick.DrawPresentationSprite(session,cmd,time),
                cmd=>gameUi.DrawStorySprite(session,cmd),
                cmd=>customGimmicks.DrawSprite(session,cmd),
                canvas.SceneRectangle,cmd=>gameUi.DrawBehaviorLabel(session,cmd)),
            EndGui = EndGui,
            GuiFeedback = DrawFeedbackHud,
            Feedback = input =>
            {
                canvas.Begin(input == output.Texture ? output : customEffects.RoomTarget(input, scene),
                    input.Width, input.Height, 320, 180);
                DrawFeedbackHud();
                canvas.Flush();
            },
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
            RoomFilters = input => customEffects.RenderRoom(input, session, time, layout.Room),
            Quantize = (input, grid) =>
            {
                var target = grid == FramePipeline.WriteGrid.InputScratch ? customEffects.Intermediate(input) : output;
                customEffects.Quantize(target, input, session, time, layout.Room);
                return target.Texture;
            },
            ObjectShader = (input, grid) =>
            {
                if (presentation.PostToOutput) output = finalTarget;
                var target = grid == FramePipeline.WriteGrid.OutputScratch ? customEffects.Intermediate(output.Texture) : output;
                if (layout.Post.Native) nativeGimmick.RenderPost(target, input, session, time, layout.Post);
                else customEffects.RunMain(target, input, session, time, layout.Post);
                return target.Texture;
            },
            Proxy = (input,late) => fieldPlan.Project(fieldTarget,input,late),
            Desktop = application =>
            {
                nativeGimmick.RenderDesktopComposite(finalTarget, application, session, time, gameUi);
                output = finalTarget;
                return output.Texture;
            },
            Composite = (world, source, kind, _) =>
            {
                ResolveOutput(world);
                RenderNativeComposite(session, time, output, kind == FramePipeline.FrameImage.Current ? output.Texture : source, kind);
                return output.Texture;
            }
        };
        execution.Render(scene.Texture);

        Texture ResolveOutput(Texture input)
        {
            if (input != output.Texture) canvas.Pass(output, input, canvas.Basic, preserveAlpha: timeline.IsCustomGimmick);
            return output.Texture;
        }

        bool InspectMask(FramePipeline.FramePass pass)
        {
            if (pass == FramePipeline.FramePass.Background && maskProbe == "before-mask")
                canvas.Pass(finalTarget, scene.Texture, canvas.Basic);
            else if (pass == FramePipeline.FramePass.Mask && maskProbe is "mask" or "after-mask")
                canvas.Pass(finalTarget, maskProbe == "mask" ? nativeGimmick.StarcrashersMaskProbeTexture : scene.Texture, canvas.Basic);
            else return true;
            return false;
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
        }

        void DrawBacking(double alpha)
        {
            canvas.Blend(KenomaGMK.Graphics.SurfaceBlend.Alpha with { MatchAlpha = true });
            try { canvas.Fill(new(0, 0, 320, 180), Color.White.Alpha(alpha)); }
            finally { canvas.Blend(KenomaGMK.Graphics.SurfaceBlend.Alpha); }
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
        }

        void EndGui()
        {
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
