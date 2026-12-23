using KenomaGMK.Graphics.Scene;
// 场景合成协调器。对象背景、资源图层、轨道、固定 HUD 与后处理按显式边界组织；预览和视频导出共用此入口。

using System.Numerics;
using KuroakiGimmick.Core;
using KenomaGMK.Native;

namespace KuroakiGimmick.Graphics;

public sealed partial class SceneRenderer
{
    /// <summary>
    /// 把透明的 field 经 fieldComposite 反预乘后贴回 scene，透明度只被乘一次。
    /// Proxy 按原版范围裁剪轨道，灰色判定背景随裁剪区域一起变换；
    /// Base 的裁剪外灰条不应留在原位置；Custom v1.12.7 则明确将
    /// application_surface 底部 (81..239, 165..180) 重新拷回画面，不能一起丢弃。
    /// </summary>
    void CompositeField(Session session, double time, bool proxyMode, bool clearFooter, Target? destination = null)
    {
        if (inspectionProxy == null) CaptureWindowField(session);
        var timeline = session.Timeline;
        double M(string name, int proxy = -1) => timeline.Get(name, time, proxy);
        destination ??= scene;
        canvas.Begin(destination, destination.Texture.Width, destination.Texture.Height, 320, 180);
        // 固定侧边保留谱面图片；每份轨道副本与底衬通过共享 CompileProxyPass + Canvas.DrawProxy 绘制。
        bool custom = session.Chart.ObjectName == "obj_custom_gimmick";
        bool mode00 = timeline.Native?.Data?.ProxyMode00 == true;
        bool footer = session.Chart.ObjectName is "obj_base_gimmick" or "obj_custom_gimmick" ||
            session.NativeGimmick.Data is { ApplicationProxy: true, ClearProxyFooter: true };
        var proxies = proxyMode
            ? KenomaGMK.Graphics.Scene.ProxyEffectFrame.EvaluateList(
                session.Chart.Proxies, mode00, custom, timeline.DegreeProxyTilt, M("rotdir"),
                (p, name) => timeline.Get(name, time, p))
            : [];
        KenomaGMK.Graphics.Scene.RenderPipeline.CompileProxyPass(
            proxyDraws,
            proxyMode,
            proxies,
            M("hom"),
            M("uialpha"),
            timeline.Bpm.Beat(time),
            fieldOnly: true,
            clearFooter: footer,
            drawExterior: inspectionProxy == null,
            onlyProxy: inspectionProxy,
            darkenHistory: destination == nativeProxySurface);
        foreach (var draw in proxyDraws)
            canvas.DrawProxy(field.Texture, draw);
        canvas.Flush();
    }

    /// <summary>
    /// 按游戏深度边界分段绘制到透明的 field 上。固定判定装饰会中途先合成当前轨道，再回到透明目标，避免随 proxy 一起移动。
    /// 所有逐帧 mod 取值都提前算好再进入逐音符循环：每次 M(...) 都是时间轴上的二分查找，放回闭包里会在密谱上放大上千倍开销。
    /// </summary>
    void DrawNotes(Session session, double t, bool drawNotes)
    {
        var map = session.Timeline;
        bool legacy = map.LegacyUiAt(t) && Legacy200Assets.Available;
        double M(string n) => map.Get(n, t);
        double beat = map.Bpm.Beat(t);
        canvas.Begin(field, RenderWidth, RenderHeight, 320, 180, new(0, 0, 0, 0));
        double ui = M("bgalph"), noteAlpha = M("notealp");
        var overlays = NativeSequenceEmitter.EvaluatePlayfieldOverlays(
            session.NativeGimmick.Data,
            session.FrameProxy,
            drawNotes,
            legacy,
            session.NativeGimmick.HasStage(GimmickStages.FixedJudgment),
            M);
        double alignment = 3 - 7 * Math.Clamp(session.Project.NoteAlignment, 0, 1);
        bool motionReady = false;
        PlayfieldLayerBands.Draw(DrawLayer, (low, high) =>
        {
            // cc.Create: obj_pressed_holds (150) sits behind the hold overlay (0)
            // and obj_note_rendering (-350), even after release and re-grab.
            const double pressedPriority = -150;
            if (drawNotes && low <= pressedPriority && pressedPriority < high)
            {
                DrawImages(session, t, low, pressedPriority, field);
                DrawNoteGeometry(pressedHolds: true);
                low = pressedPriority;
            }
            // o_pressindicator (-360) sits between notes (-350) and feedback (-375).
            // Split only this VSP interval; the beam follows the field into proxies and FX.
            const double beamPriority = 360;
            if (!legacy && drawNotes && session.Project.LaneBeamOpacity > 0 && low <= beamPriority && beamPriority < high)
            {
                DrawImages(session, t, low, beamPriority, field);
                DrawLaneBeams(session, t, ui);
                low = beamPriority;
            }
            DrawImages(session, t, low, high, field);
        });
        // Legacy stock beams and hit particles move to depth -1000. Indicators
        // stay in their original depth band, underneath covers.
        if (legacy && drawNotes)
        {
            DrawLaneBeams(session, t, ui, legacy: true);
            canvas.Clip(new(0, 0, 320, TrackBottom));
            try { DrawJudgmentEffects(session, t, legacy: true, particlesOnly: true); }
            finally { canvas.Clip(null); }
        }
        canvas.Flush();

        void DrawLayer(PlayfieldLayerBands.Layer layer)
        {
            switch(layer)
            {
                case PlayfieldLayerBands.Layer.Rails:
                    // 原版共用的游戏精灵，取第 0 帧，保持原点 (0,0)。
                    // 灰色的 hold/判定区有自己独立的透明度。
                    if (overlays.DrawRails)
                    {
                        if (overlays.LegacyRails) DrawLegacyRails(overlays.RailsAlpha);
                        else canvas.Quad(laneTexture, new(0, 0, 320, 180), Color.White.Alpha(overlays.RailsAlpha));
                    }
                    break;
                case PlayfieldLayerBands.Layer.AfterRails:
                    nativeGimmick.DrawStage(session, t, GimmickStages.AfterRails, drawNotes);
                    // Sekaisen 轨道深度为 497，白底和四张立绘位于 426 至 142，处在轨道前、深度 71 的长条覆盖层后。
                    if (session.NativeGimmick.Data?.PlayfieldLayerDepth is { } depth)
                        nativeGimmick.DrawRoomLayers(field, session, t, maximumDepth: (int)depth);
                    // GameMaker 的 image depth = 图层优先级取负。轨道装饰深度 200，判定覆盖层深度 0，
                    // 音符 -350，游戏 HUD -1000；下面每个 DrawImages 区间就是按这些深度切出来的。
                    break;
                case PlayfieldLayerBands.Layer.FixedJudgment:
                    if (!session.NativeGimmick.HasBehavior("target-track")) customGimmicks.DrawStars(session, t, false);
                    if (overlays.SplitFieldForFixedJudgment)
                    {
                        // 房间里深度 100 的 hold 装饰是固定的，夹在轨道对象 (200) 与音符之间；它不能进入移动的 proxy。
                        // 所以在这里中途合成一次，画完固定判定装饰后再回到透明的 field 目标继续。
                        CompositeField(session, t, session.HasProxyEvents && session.NativeGimmick.Data?.DisableProxy != true, clearFooter: false);
                        nativeGimmick.DrawStage(session, t, GimmickStages.FixedJudgment, drawNotes);
                        canvas.Begin(field, RenderWidth, RenderHeight, 320, 180, new(0, 0, 0, 0));
                    }
                    else if (session.NativeGimmick.Data?.ReplaceJudgmentOverlay == true || session.NativeGimmick.HasStage(GimmickStages.FixedJudgment))
                    {
                        // 继承的基础 Draw GUI 会连同整个 application surface 采样该房间素材，若在这里拆出来会对轨道应用两次变换。
                        nativeGimmick.DrawStage(session, t, GimmickStages.FixedJudgment, drawNotes);
                    }
                    break;
                case PlayfieldLayerBands.Layer.HoldOverlay:
                    if (session.Chart.ObjectName == "obj_custom_gimmick") customGimmicks.DrawDfFlashes(session, t);
                    nativeGimmick.DrawStage(session, t, GimmickStages.BeforeHoldOverlay, drawNotes);
                    if (overlays.DrawHoldOverlay)
                    {
                        // 原始轨道与灰色判定背景延伸到 y=180；只有音符裁到 y=165。
                        // 固定 HUD 自行覆盖底栏，uialpha=0 时仍应能看见完整灰色区域。
                        var receptors = (overlays.HoldOverlayFromSequence ? nativeSequence.HoldOverlay(session, t) : null) ??
                            (overlays.LegacyRails ? LegacySprite(PlayfieldLayerBands.LegacyHoldOverlaySprite) : holdOverlay);
                        canvas.Quad(receptors, new(0, 0, 320, 180), Color.White.Alpha(overlays.HoldOverlayAlpha));
                    }
                    break;
                case PlayfieldLayerBands.Layer.BeforeNotes:
                    nativeGimmick.DrawStage(session, t, GimmickStages.BeforeNotes, drawNotes);
                    if (drawNotes) nativeGimmick.DrawOperationConsoleHoldOverlay(session, t);
                    break;
                case PlayfieldLayerBands.Layer.Subtitles:
                    // Custom 的旧式/具名字幕实例都位于 depth -10：判定覆盖层之后、音符和 cover (-400) 之前。
                    // 放入 application surface，稍后与遮罩一起参与 Custom proxy 采样；不受 drawNotes 开关影响。
                    if (session.Chart.ObjectName == "obj_custom_gimmick")
                    {
                        sceneFont.Draw(canvas, session, t);
                    }
                    break;
                case PlayfieldLayerBands.Layer.Checker:
                    checker.Draw(session, t, 2, field, RenderWidth, RenderHeight);
                    break;
                case PlayfieldLayerBands.Layer.Notes:
                    if (drawNotes) DrawNoteGeometry(pressedHolds: false);
                    break;
                case PlayfieldLayerBands.Layer.HitFeedback:
                    if (drawNotes)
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
            }
        }

        void DrawNoteGeometry(bool pressedHolds)
        {
            canvas.Clip(new(0, 0, 320, TrackBottom));
            if (!pressedHolds && M("driven") != 0)
            {
                canvas.Fill(new(114, (float)(144 - M("driven") * map.Bpm.BpmAtBeat(beat) / 60 * M("scrollspeed") * M("velocity") * 22), 93, 1),
                    Color.White);
            }
            // 以下取值整帧不变。旧路径在 Y()/X() 里对每个音符重新求一次，
            // 把 Timeline.Get 的二分查找次数在密谱上放大了几千倍。这项开销在
            // 最可能从 D3D12 回退到 Vulkan 的老 CPU 上尤其明显。把它们挪回闭包内即退化成旧路径。
            double visualTime = t - session.Project.VisualDelayMs / 1000;
            // freeze 非零时原版的 obj_note_rendering 用 cc.mod_freeze 顶替 cc.currentms 去算 distance，
            // 音符就钉在事件起点那一刻的位置上。别的一切照旧走真实时间：mod 继续求值，音符也继续按
            // lane.nextNote 被判掉而消失，于是冻结期间音符是一个个原地弹走、而不是整片停住不动。
            // 所以这里只替换算距离用的时钟，剔除已过音符和 hold 按住判定仍然用 visualTime。
            double freezeMs = M("freeze");
            double scrollTime = freezeMs == 0 ? visualTime : (freezeMs - session.Project.VisualDelayMs) / 1000;
            double drawUntil = M("drawuntil");
            double scrollSpeed = M("scrollspeed"), velocity = M("velocity"), yOffset = M("yoffset");
            double driven = M("driven"), wave = M("wave"), boostTime = M("boost_time"), boostDistance = M("boost_distance");
            double xOffset = M("xoffset"), beatMotion = M("beat"), noteRotation = M("noterot");
            double bpmAtBeat = map.Bpm.BpmAtBeat(beat);
            bool custom = session.Chart.ObjectName == "obj_custom_gimmick";
            // changeskin 的离散回调独立于 UI、粒子；缺少可选贴图时沿用默认皮肤。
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
                    // 这些逐轨参数由 base/custom 两个公共 note renderer 都读取。对象类型只决定 boost 的插值语义，
                    // 不能把已经注册在全局时间轴上的 lane mod 再在渲染末端关掉（#32）。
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
            // 原生批处理只替代音符运动数值计算，绘制顺序、裁剪、混合层和 SDL_GPU 输出仍沿用原路径。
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
                    rustNoteCandidates[i] = null!; // 切换会话时释放对旧会话的引用。
                }
            }
            int chunk = 0;
            bool validLanes = true;
            // 位置始终按原始谱面算；提前打掉的音符消失，迟判的保留到实际触发或超时。
            var plan = session.EnhanceAuto;
            double from = plan == null ? visualTime : visualTime - .200;
            // 只查可能已进入按住队列的长条；头最多提前 150 ms。未来音符仍走带反向锚点的完整查询。
            var candidates = (pressedHolds
                ? session.NoteIndex.PreviewVisible(from, Math.BitIncrement(visualTime + (plan == null ? 0 : .150)), previewLayers, interactivePreview)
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
                        // 负长条的 End 只决定画面上另一端的位置，不能在按键前就把整根剔除。
                        var window = plan?.Visibility(entry.Order, n) ?? new EnhanceAutoPlan.NoteWindow(n.Time, n.JudgementEnd);
                        if (window.End < visualTime || (window.End == visualTime && (n.IsReversedHold || plan != null && n.Type == 2))) continue;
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
