using KenomaGMK.Graphics.Scene;
// 场景合成协调器。游玩场层级、切分边界、对象分支与 Proxy 策略均由 KenomaGMK（PlayfieldLayerBands、
// NativeSequenceEmitter.EvaluatePlayfieldOverlays、FrameBinding.EvaluateProxyPass）规划，
// 宿主仅执行目标切换、资源解析与批处理绘制。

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
            fieldOnly: true,
            clearFooter: policy.ClearFooter,
            drawExterior: inspectionProxy == null,
            onlyProxy: inspectionProxy,
            darkenHistory: destination == nativeProxySurface);
        foreach (var draw in proxyDraws)
            canvas.DrawProxy(field.Texture, draw);
        canvas.Flush();
    }

    void DrawNotes(Session session, double t, in PlayfieldLayerBands.PlayfieldOverlayPlan playfield)
    {
        var map = session.Timeline;
        bool drawNotes = playfield.DrawNotes;
        bool legacy = playfield.LegacyRails;
        double M(string n) => map.Get(n, t);
        double beat = map.Bpm.Beat(t);
        canvas.Begin(field, RenderWidth, RenderHeight, 320, 180, new(0, 0, 0, 0));
        double ui = M("bgalph"), noteAlpha = M("notealp");
        double alignment = 3 - 7 * Math.Clamp(session.Project.NoteAlignment, 0, 1);
        bool motionReady = false;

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
                        canvas.Clip(new(0, 0, 320, TrackBottom));
                        try { DrawJudgmentEffects(session, t, legacy); }
                        finally { canvas.Clip(null); }
                    }
                    break;
                case PlayfieldLayerBands.Layer.Covers:
                    nativeGimmick.DrawOperationConsoleStoryBackground(session, t);
                    customGimmicks.DrawCovers(session, t);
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
            if (!pressedHolds && M("driven") != 0)
            {
                canvas.Fill(new(114, (float)JudgmentEffectEmitter.JudgmentLineY(map, t), 93, 1), Color.White);
            }
            double visualTime = t - session.Project.VisualDelayMs / 1000;
            double freezeMs = M("freeze");
            double scrollTime = freezeMs == 0 ? visualTime : (freezeMs - session.Project.VisualDelayMs) / 1000;
            double drawUntil = M("drawuntil");
            double scrollSpeed = M("scrollspeed"), velocity = M("velocity"), yOffset = M("yoffset");
            double driven = M("driven"), wave = M("wave"), boostTime = M("boost_time"), boostDistance = M("boost_distance");
            double xOffset = M("xoffset"), beatMotion = M("beat"), noteRotation = M("noterot");
            double bpmAtBeat = map.Bpm.BpmAtBeat(beat);
            bool custom = map.IsCustomGimmick;
            int noteSkinIndex = noteSkin.CustomIndex(map, t);
            if (NativeNoteSkinState.Name(session.NativeGimmick.Data, t, name => M(name)) is { } nativeSkin)
                noteSkinIndex = noteSkin.Index(nativeSkin);
            var scrollByLane = noteScrollCache;
            var alphaByLane = noteAlphaCache;
            var xOffsetByLane = noteXOffsetCache;
            var yOffsetByLane = noteYOffsetCache;
            var boostTimeByLane = noteBoostTimeCache;
            var boostDistanceByLane = noteBoostDistanceCache;
            if (!motionReady)
            {
                for (int lane = 0; lane < scrollByLane.Length; lane++)
                {
                    scrollByLane[lane] = NoteMovement.ScrollMultiplier(scrollSpeed, M("scrollind" + lane), velocity);
                    alphaByLane[lane] = noteAlpha * M("notealpind" + lane);
                    xOffsetByLane[lane] = xOffset + M("xoffsetind" + lane);
                    yOffsetByLane[lane] = yOffset + M("yoffsetind" + lane);
                    boostTimeByLane[lane] = boostTime + M("boost_timeind" + lane);
                    boostDistanceByLane[lane] = boostDistance == 0 ? 0 : boostDistance + M("boost_distanceind" + lane);
                }
                motionReady = true;
            }

            double futureDistance = double.NegativeInfinity;
            for (int lane = 0; !pressedHolds && lane < scrollByLane.Length; lane++)
            {
                futureDistance = Math.Max(futureDistance, NoteMovement.FutureDistance(alignment,
                    yOffsetByLane[lane], driven, bpmAtBeat / 60, scrollByLane[lane], wave,
                    boostTimeByLane[lane], boostDistanceByLane[lane], custom));
            }
            double latestStart = Math.Min(Math.BitIncrement(drawUntil / 1000), scrollTime + futureDistance / 1000);
            int visibleCount = 0;
            void DrawOne(Note n, double y, double endY, double motionX, HoldPhase phase)
            {
                int lane = n.Type is 1 or 7 or 8 ? 4 + n.Lane : n.Lane;
                double laneAlpha = lane >= 0 && lane < alphaByLane.Length
                    ? alphaByLane[lane]
                    : noteAlpha * M("notealpind" + lane);
                if (Math.Max(y, endY) < -25 || (!pressedHolds && Math.Min(y, endY) > 205)) return;
                visibleCount++;
                float x = (float)(NoteSkin.LaneX(n.Type, n.Lane) + motionX);
                if (n.Type == 2)
                {
                    if (phase == HoldPhase.Released) laneAlpha *= .5;
                    noteSkin.Hold(n.Lane, x, (float)y, (float)endY, laneAlpha, phase != HoldPhase.Incoming, noteSkinIndex);
                }
                else
                {
                    if (!(n.Type == 8 && !noteSkin.OverridesNativeTimingBumper(n.Lane) &&
                        NativeNoteSkinState.At(session.NativeGimmick.Data, t, name => M(name))?.HideTimingBumpers == true))
                        noteSkin.Note(n.Type, n.Lane, x, (float)y, laneAlpha, (float)noteRotation, noteSkinIndex);
                }
            }

            var motionParams = new MotionParameters(beat, alignment, driven, bpmAtBeat / 60, wave, beatMotion, custom ? 1u : 0u);
            var motionMode = OptimizationEngineSettings.NoteMotionMode;
            bool measureNative = motionMode != ChartEngineMode.Managed && NoteMotion.NativeAvailable;
            for (int lane = 0; lane < rustLaneInputs.Length; lane++)
                rustLaneInputs[lane] = new MotionInput(0, 0, scrollByLane[lane], xOffsetByLane[lane],
                    yOffsetByLane[lane], boostTimeByLane[lane], boostDistanceByLane[lane]);

            void EvaluateChunk(int count, bool validLanes)
            {
                PerformanceStats.Add(PerformanceStats.Counter.Candidates, count);
                if (validLanes)
                {
                    using var nativeTiming = measureNative ? PerformanceStats.Measure(PerformanceStats.Stage.Rust) : default;
                    NoteMotion.EvaluateIndexed(motionParams,
                        interactivePreview ? session.NoteIndex.PreviewRuntime ?? session.NoteIndex.Runtime : session.NoteIndex.Runtime,
                        rustCandidateIndices.AsSpan(0, count), rustLaneInputs, scrollTime, rustMotionOutputs.AsSpan(0, count), motionMode);
                }
                else
                {
                    using (PerformanceStats.Measure(PerformanceStats.Stage.Candidates))
                    {
                        for (int i = 0; i < count; i++)
                        {
                            var n = rustNoteCandidates[i];
                            int lane = n.Type is 1 or 7 or 8 ? n.Lane + 4 : n.Lane;
                            var baseInput = lane >= 0 && lane < rustLaneInputs.Length
                                ? rustLaneInputs[lane]
                                : new MotionInput(0, 0,
                                    NoteMovement.ScrollMultiplier(scrollSpeed, M("scrollind" + lane), velocity),
                                    xOffset + M("xoffsetind" + lane),
                                    yOffset + M("yoffsetind" + lane),
                                    boostTime + M("boost_timeind" + lane),
                                    boostDistance == 0 ? 0 : boostDistance + M("boost_distanceind" + lane));
                            rustMotionInputs[i] = baseInput with
                            {
                                Distance = (n.Time - scrollTime) * 1000,
                                EndDistance = (n.End - scrollTime) * 1000
                            };
                        }
                    }
                    using var nativeTiming = measureNative ? PerformanceStats.Measure(PerformanceStats.Stage.Rust) : default;
                    NoteMotion.Evaluate(motionParams, rustMotionInputs.AsSpan(0, count), rustMotionOutputs.AsSpan(0, count), motionMode);
                }
                using var geometryTiming = PerformanceStats.Measure(PerformanceStats.Stage.Geometry);
                for (int i = 0; i < count; i++)
                {
                    var n = rustNoteCandidates[i];
                    var o = rustMotionOutputs[i];
                    DrawOne(n, o.Y, o.EndY, o.XOffset, holdPhases[i]);
                    rustNoteCandidates[i] = null!;
                }
            }
            int chunk = 0;
            bool validLanes = true;
            var autoPlan = session.EnhanceAuto;
            double from = autoPlan == null ? visualTime : visualTime - .200;
            var candidates = (pressedHolds
                ? session.NoteIndex.PreviewVisible(from, Math.BitIncrement(visualTime + (autoPlan == null ? 0 : .150)), previewLayers, interactivePreview)
                : session.NoteIndex.PreviewSpans(from, latestStart, previewLayers, interactivePreview)).GetEnumerator();
            bool available = true;
            while (available)
            {
                using (PerformanceStats.Measure(PerformanceStats.Stage.Candidates))
                {
                    while (chunk < MotionChunkSize && (available = candidates.MoveNext()))
                    {
                        var entry = candidates.Current;
                        var n = entry.Value.Note;
                        if (pressedHolds && n.Type != 2) continue;
                        if (n.Time * 1000 > drawUntil)
                        {
                            available = false;
                            break;
                        }
                        var window = autoPlan?.Visibility(entry.Order, n) ?? new EnhanceAutoPlan.NoteWindow(n.Time, n.JudgementEnd);
                        if (window.End < visualTime || (window.End == visualTime && (n.IsReversedHold || autoPlan != null && n.Type == 2))) continue;
                        if (pressedHolds != (n.Type == 2 && window.Start <= visualTime)) continue;
                        holdPhases[chunk] = !pressedHolds ? HoldPhase.Incoming :
                            visualTime >= window.DimAt ? HoldPhase.Released : HoldPhase.Held;
                        rustNoteCandidates[chunk] = n;
                        rustCandidateIndices[chunk] = (uint)candidates.CurrentIndex;
                        int lane = n.Type is 1 or 7 or 8 ? n.Lane + 4 : n.Lane;
                        validLanes &= lane >= 0 && lane < rustLaneInputs.Length;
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
