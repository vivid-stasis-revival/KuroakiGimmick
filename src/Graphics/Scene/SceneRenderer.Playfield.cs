using KenomaGMK.Graphics.Notes;
using KenomaGMK.Graphics.Scene;
// 场景合成协调器。游玩场层级、切分边界、对象分支、Proxy 策略以及音符帧求值/可见性/外观规则
// 均由 KenomaGMK（PlayfieldLayerBands、NativeSequenceEmitter、FrameBinding、NoteFrameEvaluator）规划，
// 宿主仅负责目标切换、索引批处理调度、资源解析与 GPU 绘制执行。

using KuroakiGimmick.Core;
using KenomaGMK.Native;

namespace KuroakiGimmick.Graphics;

public sealed partial class SceneRenderer
{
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
        bool legacy = playfield.LegacyRails;
        canvas.Begin(field, RenderWidth, RenderHeight, 320, 180, new(0, 0, 0, 0));
        double ui = map.Get("bgalph", t);
        bool noteFrameReady = false;
        NoteFrameState noteFrame = default;
        int resolvedSkinIndex = 0;

        var plan = playfield;
        PlayfieldLayerBands.Draw(in plan, DrawLayer, (low, high) => DrawImages(session, t, low, high, field));
        canvas.Flush();

        void DrawLayer(PlayfieldLayerBands.Layer layer)
        {
            switch (layer)
            {
                case PlayfieldLayerBands.Layer.Rails:
                    if (plan.DrawRails)
                    {
                        if (plan.LegacyRails) DrawLegacyRails(plan.RailsAlpha);
                        else canvas.Quad(laneTexture, new(0, 0, 320, 180), Color.White.Alpha(plan.RailsAlpha));
                    }
                    break;
                case PlayfieldLayerBands.Layer.AfterRails:
                    nativeGimmick.DrawStage(session, t, GimmickStages.AfterRails, drawNotes);
                    if (plan.AfterRailsRoomLayerMaxDepth is { } depth)
                        nativeGimmick.DrawRoomLayers(field, session, t, maximumDepth: depth);
                    break;
                case PlayfieldLayerBands.Layer.PressedHolds:
                    DrawNoteGeometry(pressedHolds: true);
                    break;
                case PlayfieldLayerBands.Layer.FixedJudgment:
                    if (plan.DrawFixedJudgmentStars) customGimmicks.DrawStars(session, t, false);
                    if (plan.SplitFieldForFixedJudgment)
                    {
                        CompositeField(session, t, plan.SplitFixedJudgmentUsesProxy);
                        nativeGimmick.DrawStage(session, t, GimmickStages.FixedJudgment, drawNotes);
                        canvas.Begin(field, RenderWidth, RenderHeight, 320, 180, new(0, 0, 0, 0));
                    }
                    else if (plan.DrawFixedJudgmentStage)
                    {
                        nativeGimmick.DrawStage(session, t, GimmickStages.FixedJudgment, drawNotes);
                    }
                    break;
                case PlayfieldLayerBands.Layer.HoldOverlay:
                    if (plan.DrawCustomDfFlashes) customGimmicks.DrawDfFlashes(session, t);
                    nativeGimmick.DrawStage(session, t, GimmickStages.BeforeHoldOverlay, drawNotes);
                    if (plan.DrawHoldOverlay)
                    {
                        var receptors = (plan.HoldOverlayFromSequence ? nativeSequence.HoldOverlay(session, t) : null) ??
                            (plan.LegacyRails ? LegacySprite(PlayfieldLayerBands.LegacyHoldOverlaySprite) : holdOverlay);
                        canvas.Quad(receptors, new(0, 0, 320, 180), Color.White.Alpha(plan.HoldOverlayAlpha));
                    }
                    break;
                case PlayfieldLayerBands.Layer.BeforeNotes:
                    nativeGimmick.DrawStage(session, t, GimmickStages.BeforeNotes, drawNotes);
                    if (plan.DrawOperationConsoleHoldOverlay) nativeGimmick.DrawOperationConsoleHoldOverlay(session, t);
                    break;
                case PlayfieldLayerBands.Layer.Subtitles:
                    if (plan.DrawPlayfieldSubtitles) sceneFont.Draw(canvas, session, t);
                    break;
                case PlayfieldLayerBands.Layer.Checker:
                    checker.Draw(session, t, 2, field, RenderWidth, RenderHeight);
                    break;
                case PlayfieldLayerBands.Layer.Notes:
                    if (plan.DrawNotes) DrawNoteGeometry(pressedHolds: false);
                    break;
                case PlayfieldLayerBands.Layer.LaneBeams:
                    DrawLaneBeams(session, t, ui);
                    break;
                case PlayfieldLayerBands.Layer.HitFeedback:
                    if (plan.DrawHitFeedback)
                    {
                        // 6222 depth -375: the indicator blends over the already drawn
                        // note on the application surface. A transparent field loses
                        // the resulting coverage where the two sprites overlap.
                        bool direct = plan.HitFeedbackOnApplication && (session.WindowMotion.Bindings?.Count ?? 0) == 0;
                        if (direct)
                        {
                            CompositeField(session, t, false);
                            canvas.Blend(KenomaGMK.Graphics.SurfaceBlend.Alpha with { MatchAlpha = true });
                        }
                        canvas.Clip(new(0, 0, 320, TrackBottom));
                        try { DrawJudgmentEffects(session, t, legacy); }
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
                    break;
                case PlayfieldLayerBands.Layer.Covers:
                    nativeGimmick.DrawOperationConsoleStoryBackground(session, t);
                    // GM draws these over the application surface. Going through the
                    // transparent field quantizes premultiplied static twice.
                    if (map.IsCustomGimmick && session.FrameProxy != RenderPipeline.ProxyBoundary.Field &&
                        (session.WindowMotion.Bindings?.Count ?? 0) == 0 &&
                        (map.Get("static",t)>0 || map.Get("wflash",t)>0 || map.Get("cover1",t)>0 ||
                         map.Get("cover2",t)>0 || map.Get("cover3",t)>0))
                    {
                        CompositeField(session,t,false);
                        canvas.Blend(KenomaGMK.Graphics.SurfaceBlend.Alpha with { MatchAlpha = true });
                        try { customGimmicks.DrawCovers(session,t); }
                        finally { canvas.Blend(KenomaGMK.Graphics.SurfaceBlend.Alpha); }
                        canvas.Begin(field,RenderWidth,RenderHeight,320,180,new(0,0,0,0));
                    }
                    else customGimmicks.DrawCovers(session, t);
                    break;
                case PlayfieldLayerBands.Layer.LegacyLaneBeams:
                    DrawLaneBeams(session, t, ui, legacy: true);
                    break;
                case PlayfieldLayerBands.Layer.LegacyHitParticles:
                    canvas.Clip(new(0, 0, 320, TrackBottom));
                    try { DrawJudgmentEffects(session, t, legacy: true, particlesOnly: true); }
                    finally { canvas.Clip(null); }
                    break;
            }
        }

        void DrawNoteGeometry(bool pressedHolds)
        {
            canvas.Clip(new(0, 0, 320, TrackBottom));
            if (!noteFrameReady)
            {
                noteFrame = NoteFrameEvaluator.EvaluateFrame(
                    map,
                    session.NativeGimmick.Data,
                    t,
                    session.Project.VisualDelayMs,
                    session.Project.NoteAlignment,
                    Legacy200Assets.Available,
                    rustLaneInputs,
                    noteAlphaCache);
                resolvedSkinIndex = noteSkin.FrameIndex(in noteFrame);
                noteFrameReady = true;
            }

            if (NoteFrameEvaluator.TryBuildDrivenLine(in noteFrame, pressedHolds, out var drivenLine))
                canvas.Fill(drivenLine.Bounds, drivenLine.Color);

            var motionMode = OptimizationEngineSettings.NoteMotionMode;
            bool measureNative = motionMode != ChartEngineMode.Managed && NoteMotion.NativeAvailable;
            bool partialSkinActive = noteSkin.PartialSkinActive;
            int visibleCount = 0;

            void EvaluateChunk(int count, bool validLanes)
            {
                PerformanceStats.Add(PerformanceStats.Counter.Candidates, count);
                if (validLanes && noteFrame.Warp == null)
                {
                    using var nativeTiming = measureNative ? PerformanceStats.Measure(PerformanceStats.Stage.Rust) : default;
                    NoteMotion.EvaluateIndexed(
                        noteFrame.MotionParameters,
                        interactivePreview ? session.NoteIndex.PreviewRuntime ?? session.NoteIndex.Runtime : session.NoteIndex.Runtime,
                        rustCandidateIndices.AsSpan(0, count),
                        rustLaneInputs,
                        noteFrame.ScrollTime,
                        rustMotionOutputs.AsSpan(0, count),
                        motionMode);
                }
                else
                {
                    using (PerformanceStats.Measure(PerformanceStats.Stage.Candidates))
                    {
                        for (int i = 0; i < count; i++)
                            rustMotionInputs[i] = NoteFrameEvaluator.BuildMotionInput(map, in noteFrame, rustLaneInputs, rustNoteCandidates[i]);
                    }
                    using var nativeTiming = measureNative ? PerformanceStats.Measure(PerformanceStats.Stage.Rust) : default;
                    NoteMotion.Evaluate(noteFrame.MotionParameters, rustMotionInputs.AsSpan(0, count), rustMotionOutputs.AsSpan(0, count), motionMode);
                }

                using var geometryTiming = PerformanceStats.Measure(PerformanceStats.Stage.Geometry);
                for (int i = 0; i < count; i++)
                {
                    var n = rustNoteCandidates[i];
                    var o = rustMotionOutputs[i];
                    if (noteFrame.Custom && (noteFrame.DrawStopMs > -double.MaxValue || noteFrame.DrawUntilMs < double.MaxValue))
                    {
                        var input = validLanes && noteFrame.Warp == null
                            ? NoteFrameEvaluator.BuildMotionInput(map, in noteFrame, rustLaneInputs, n) : rustMotionInputs[i];
                        if (!NoteFrameEvaluator.ApplyDistanceLimits(in noteFrame, in input, pressedHolds, ref o)) continue;
                    }
                    bool shouldDraw = NoteFrameEvaluator.TryBuildDrawCommand(
                        map,
                        in noteFrame,
                        noteAlphaCache,
                        n,
                        in o,
                        holdPhases[i],
                        pressedHolds,
                        partialSkinActive,
                        out bool verticallyVisible,
                        out var cmd);
                    if (verticallyVisible) visibleCount++;
                    if (shouldDraw)
                    {
                        if (cmd.IsHold)
                            noteSkin.Hold(cmd.Lane, cmd.X, cmd.Y, cmd.EndY, cmd.Alpha, cmd.HoldPressed, resolvedSkinIndex);
                        else
                            noteSkin.Note(cmd.Type, cmd.Lane, cmd.X, cmd.Y, cmd.Alpha, cmd.Rotation, resolvedSkinIndex);
                    }
                    rustNoteCandidates[i] = null!;
                }
            }

            int chunk = 0;
            bool validLanes = true;
            var autoPlan = session.EnhanceAuto;
            bool hasAutoPlan = autoPlan != null;
            var candidateWindow = NoteFrameEvaluator.ComputeCandidateWindow(in noteFrame, rustLaneInputs, pressedHolds, hasAutoPlan);
            var candidates = (candidateWindow.UsePreviewSpans
                ? session.NoteIndex.PreviewSpans(candidateWindow.FromSeconds, candidateWindow.ToSeconds, previewLayers, interactivePreview)
                : session.NoteIndex.PreviewVisible(candidateWindow.FromSeconds, candidateWindow.ToSeconds, previewLayers, interactivePreview)).GetEnumerator();
            bool available = true;
            while (available)
            {
                using (PerformanceStats.Measure(PerformanceStats.Stage.Candidates))
                {
                    while (chunk < MotionChunkSize && (available = candidates.MoveNext()))
                    {
                        var entry = candidates.Current;
                        var n = entry.Value.Note;
                        var window = autoPlan?.Visibility(entry.Order, n) ?? new EnhanceAutoPlan.NoteWindow(n.Time, n.JudgementEnd);
                        var decision = NoteFrameEvaluator.FilterCandidate(
                            n, window.Start, window.End, window.DimAt, pressedHolds, hasAutoPlan, in noteFrame, out var phase);
                        if (decision == NoteCandidateDecision.StopScan)
                        {
                            available = false;
                            break;
                        }
                        if (decision == NoteCandidateDecision.Skip) continue;

                        holdPhases[chunk] = phase;
                        rustNoteCandidates[chunk] = n;
                        rustCandidateIndices[chunk] = (uint)candidates.CurrentIndex;
                        validLanes &= NoteFrameEvaluator.IsIndexedLane(n);
                        chunk++;
                    }
                }
                if (chunk > 0) EvaluateChunk(chunk, validLanes);
                chunk = 0;
                validLanes = true;
            }
            PerformanceStats.Add(PerformanceStats.Counter.VisibleNotes, visibleCount);
            canvas.Clip(null);
        }
    }
}
