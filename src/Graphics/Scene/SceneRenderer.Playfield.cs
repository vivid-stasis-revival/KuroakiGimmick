using KenomaGMK.Graphics.Notes;
using KenomaGMK.Graphics.Scene;
// 场景合成协调器。游玩场层级、切分边界、对象分支、Proxy 策略以及音符帧求值/可见性/外观规则
// 均由 KenomaGMK（PlayfieldLayerBands、NativeSequenceEmitter、FrameBinding、NoteFrameEvaluator）规划，
// 宿主仅负责目标切换、索引批处理调度、资源解析与 GPU 绘制执行。

using KuroakiGimmick.Core;
using KenomaGMK.Runtime.Notes;

namespace KuroakiGimmick.Graphics;

public sealed partial class SceneRenderer
{
    readonly NoteBatch noteBatch = new();
    readonly BatchMetrics noteMetrics = new();

    sealed class BatchMetrics : INoteBatchMetrics
    {
        PerformanceStats.Scope scope;
        public void Begin(NoteBatchStage stage) => scope = PerformanceStats.Measure(stage switch
        {
            NoteBatchStage.Candidates => PerformanceStats.Stage.Candidates,
            NoteBatchStage.Native => PerformanceStats.Stage.Rust,
            NoteBatchStage.Geometry => PerformanceStats.Stage.Geometry,
            _ => throw new ArgumentOutOfRangeException(nameof(stage))
        });
        public void End() => scope.Dispose();
        public void Count(int candidates, int visible)
        {
            PerformanceStats.Add(PerformanceStats.Counter.Candidates, candidates);
            PerformanceStats.Add(PerformanceStats.Counter.VisibleNotes, visible);
        }
    }

    readonly struct BatchSink(SceneRenderer renderer) : INoteBatchSink
    {
        public void Line(DrivenJudgmentLine line) => renderer.canvas.Fill(line.Bounds, line.Color);
        public void Draw(in NoteDrawCommand command, int skin) => renderer.noteSkin.Render(command, skin);
    }

    void CompositeField(Session session, double time, bool proxyMode, Target? destination = null)
    {
        if (inspectionProxy == null) CaptureWindowField(session);
        var timeline = session.Timeline;
        double M(string name, int proxy = -1) => timeline.Get(name, time, proxy);
        destination ??= scene;
        canvas.Begin(destination, destination.Texture.Width, destination.Texture.Height, 320, 180);
        var policy = FrameBinding.EvaluateProxyPass(session.Chart.ObjectName, session.NativeGimmick.Data);
        bool applicationSurface = proxyMode && destination == nativeProxySurface &&
            RenderPipeline.UsesCustomSurfaceProxy(timeline.IsCustomGimmick, session.FrameProxy);
        var proxies = proxyMode
            ? ProxyEffectFrame.EvaluateList(
                session.Chart.Proxies, policy.Mode00, policy.Custom, timeline.DegreeProxyTilt, M("rotdir"),
                (p, name) => timeline.Get(name, time, p))
            : [];
        RenderPipeline.CompileProxyPass(
            proxyDraws,
            proxyMode,
            proxies,
            M("hom"),
            M("uialpha"),
            timeline.Bpm.Beat(time),
            fieldOnly: !applicationSurface,
            clearFooter: policy.ClearFooter,
            drawExterior: inspectionProxy == null,
            onlyProxy: inspectionProxy,
            darkenHistory: destination == nativeProxySurface);
        foreach (var draw in proxyDraws)
            canvas.DrawProxy(field.Texture, draw, matchAlpha: applicationSurface);
        canvas.Flush();
    }

    void DrawNotes(Session session, double t, in PlayfieldLayerBands.PlayfieldOverlayPlan playfield)
    {
        var map = session.Timeline;
        bool drawNotes = playfield.DrawNotes;
        canvas.Begin(field, RenderWidth, RenderHeight, 320, 180, new(0, 0, 0, 0));
        double ui = map.Get("bgalph", t);
        bool noteFrameReady = false;
        var auto = session.EnhanceAuto;
        NoteWindow Visibility(int order, Note note)
        {
            var window = auto!.Visibility(order, note);
            return new(window.Start, window.End, window.DimAt);
        }

        var plan = playfield;
        bool directCoverTarget = session.FrameProxy != RenderPipeline.ProxyBoundary.Field &&
            (session.WindowMotion.Bindings?.Count ?? 0) == 0;
        PlayfieldLayerBands.Execute(plan, map.IsCustomGimmick, directCoverTarget, name => map.Get(name, t),
            new PlayfieldLayerBands.Operations
            {
                Images = (low, high) => DrawImages(session, t, low, high, field),
                Notes = DrawNoteGeometry,
                Beams = legacy => DrawLaneBeams(session, t, ui, legacy),
                Feedback = Feedback,
                Rails = overlay =>
                {
                    if (overlay.LegacyRails) DrawLegacyRails(overlay.RailsAlpha);
                    else canvas.Quad(laneTexture, new(0, 0, 320, 180), Color.White.Alpha(overlay.RailsAlpha));
                },
                AfterRails = () => nativeGimmick.DrawStage(session, t, GimmickStages.AfterRails, drawNotes),
                RoomLayers = depth => nativeGimmick.DrawRoomLayers(field, session, t, maximumDepth: depth),
                Stars = () => customGimmicks.DrawStars(session, t, false),
                Composite = proxy => CompositeField(session, t, proxy),
                FixedJudgment = () => nativeGimmick.DrawStage(session, t, GimmickStages.FixedJudgment, drawNotes),
                RestartField = () => canvas.Begin(field, RenderWidth, RenderHeight, 320, 180, new(0, 0, 0, 0)),
                Flashes = () => customGimmicks.DrawDfFlashes(session, t),
                BeforeHoldOverlay = () => nativeGimmick.DrawStage(session, t, GimmickStages.BeforeHoldOverlay, drawNotes),
                HoldOverlay = overlay =>
                {
                    var receptors = (overlay.HoldOverlayFromSequence ? nativeSequence.HoldOverlay(session, t) : null) ??
                        (overlay.LegacyRails ? LegacySprite(PlayfieldLayerBands.LegacyHoldOverlaySprite) : holdOverlay);
                    canvas.Quad(receptors, new(0, 0, 320, 180), Color.White.Alpha(overlay.HoldOverlayAlpha));
                },
                BeforeNotes = () => nativeGimmick.DrawStage(session, t, GimmickStages.BeforeNotes, drawNotes),
                ConsoleHold = () => nativeGimmick.DrawOperationConsoleHoldOverlay(session, t),
                Subtitles = () => sceneFont.Draw(canvas, session, t),
                Checker = () => checker.Draw(session, t, 2, field, RenderWidth, RenderHeight),
                StoryBackdrop = () => nativeGimmick.DrawOperationConsoleStoryBackground(session, t),
                Covers = direct =>
                {
                    if (direct) canvas.Blend(KenomaGMK.Graphics.SurfaceBlend.Alpha with { MatchAlpha = true });
                    try { customGimmicks.DrawCovers(session, t); }
                    finally { if (direct) canvas.Blend(KenomaGMK.Graphics.SurfaceBlend.Alpha); }
                }
            });
        canvas.Flush();

        void Feedback(bool legacy, bool particlesOnly)
        {
            // Indicators must blend over the opaque application when no window captures the field.
            bool direct = !particlesOnly && plan.HitFeedbackOnApplication && (session.WindowMotion.Bindings?.Count ?? 0) == 0;
            if (direct)
            {
                CompositeField(session, t, false);
                canvas.Blend(KenomaGMK.Graphics.SurfaceBlend.Alpha with { MatchAlpha = true });
            }
            canvas.Clip(new(0, 0, 320, TrackBottom));
            try { DrawJudgmentEffects(session, t, legacy, particlesOnly: particlesOnly); }
            finally
            {
                canvas.Clip(null);
                if (direct)
                {
                    canvas.Blend(KenomaGMK.Graphics.SurfaceBlend.Alpha);
                    canvas.Begin(field, RenderWidth, RenderHeight, 320, 180, new(0,0,0,0));
                }
            }
        }

        void DrawNoteGeometry(bool pressedHolds)
        {
            if (!noteFrameReady)
            {
                noteBatch.Prepare(map, session.NativeGimmick.Data, t, t, session.Project.VisualDelayMs,
                    session.Project.NoteAlignment, Legacy200Assets.Available, noteSkin.SkinNames);
                noteFrameReady = true;
            }
            canvas.Clip(new(0, 0, 320, TrackBottom));
            try
            {
                var sink = new BatchSink(this);
                noteBatch.DrawPass(session.NoteIndex, pressedHolds, noteSkin.PartialSkinActive, interactivePreview,
                    previewLayers, auto == null ? null : Visibility, ref sink, OptimizationEngineSettings.NoteMotionMode, noteMetrics);
            }
            finally { canvas.Clip(null); }
        }
    }
}
