using KenomaGMK.Graphics.Scene;
// 宿主 Native Feedback GPU 目标与检查点纹理缓存；跨帧回放规划、tick 量化、
// 零 HOM 复位、检查点调度淘汰与反馈几何变换均由 KenomaGMK.Graphics.Scene.NativeFeedbackController 与 RenderPipeline 负责。

using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class SceneRenderer
{
    readonly NativeFeedbackController nativeFeedback = new();
    Target? nativeProxySurface, nativeHistory, nativeFeedbackSnapshot;
    readonly SortedDictionary<long, Target> nativeFeedbackCheckpoints = [];

    readonly struct NativeFeedbackHost(SceneRenderer renderer, Session session, bool notes, bool effects) : INativeFeedbackHost
    {
        public double SampleHom(long tick) =>
            session.Timeline.Get("hom", session.Interludes?.SongAt(tick / NativeFeedbackController.TicksPerSecond) ?? tick / NativeFeedbackController.TicksPerSecond);

        public void ThrowIfCancellationRequested() => renderer.ExportCancellation.ThrowIfCancellationRequested();

        public void ClearHistoryAndCheckpoints()
        {
            renderer.canvas.Flush();
            renderer.ClearNativeFeedbackTargets();
        }

        public void RestoreCheckpoint(long tick)
        {
            if (renderer.nativeFeedbackCheckpoints.TryGetValue(tick, out var checkpoint))
            {
                renderer.nativeHistory ??= new(renderer.canvas.Gpu, 320, 180);
                renderer.canvas.Pass(renderer.nativeHistory, checkpoint.Texture, renderer.canvas.Basic, preserveAlpha: true);
            }
        }

        public void RenderTick(long tick, double timeSeconds) =>
            renderer.RenderPresentationFrame(session, timeSeconds, notes, effects, renderer.Final);

        public void RenderBypass(double timeSeconds) =>
            renderer.RenderPresentationFrame(session, timeSeconds, notes, effects, renderer.Final);

        public bool CanSaveCheckpoint => renderer.nativeHistory != null;

        public void SaveCheckpoint(long tick)
        {
            if (renderer.nativeHistory == null) return;
            var copy = new Target(renderer.canvas.Gpu, 320, 180);
            renderer.canvas.Pass(copy, renderer.nativeHistory.Texture, renderer.canvas.Basic, preserveAlpha: true);
            renderer.nativeFeedbackCheckpoints[tick] = copy;
        }

        public void EvictCheckpoint(long tick)
        {
            if (renderer.nativeFeedbackCheckpoints.Remove(tick, out var target))
                target.Dispose();
        }
    }

    readonly struct GlowHistoryHost(SceneRenderer renderer, Session session, ChartPlaybackRoute? route,
        bool notes, bool effects, int visualKey, bool interactive, bool feedbackEnabled) : IGlowHistoryHost
    {
        public void ResetGlow() => renderer.customEffects.ResetGlow();
        public void ThrowIfCancellationRequested() => renderer.ExportCancellation.ThrowIfCancellationRequested();
        public double SampleAlpha(double time) => session.Timeline.Get("ditortedBG_alp", time);

        public double PresentationAt(double localSeconds, double roomSeconds) =>
            session.ScenePresentationTime(route != null && localSeconds >= 0
                ? route.ChartAt(localSeconds) : session.Playback.ChartAt(roomSeconds));

        public void RenderPrior(double presentationTime, double roomSeconds)
        {
            renderer.customEffects.RoomPlayback = roomSeconds;
            var host = new NativeFeedbackHost(renderer, session, notes, effects);
            renderer.nativeFeedback.Render(session.FrameProxy, session, presentationTime, visualKey,
                interactive, ref host, feedbackEnabled);
        }
    }

    void RenderWithNativeFeedback(Session session, double time, bool notes, bool effects, bool interactive = false,
        ChartPlaybackRoute? route = null, double elapsed = 0)
    {
        int width = ViewerSettings.ValidWidth(session.Project.RenderWidth);
        var p = session.Project;
        int visualKey = HashCode.Combine(p.GameUiEnabled, p.GameUiScore, p.GameUiExScore, p.GameUiCombo, p.GameUiJudgement,
            p.GameUiHoldEffects, p.GameUiFont, HashCode.Combine(p.VisualDelayMs, p.NoteAlignment, p.ScrollSpeed, inspectionProxy ?? -1, PresentationWidth));
        visualKey = HashCode.Combine(visualKey, p.EnhanceAuto, p.LaneBeamOpacity,
            interactivePreview && (session.NoteIndex.HasDensePreview || session.Score.HasDensePreview) ? previewLayers : 0,
            notes, effects, width);

        visualKey = HashCode.Combine(visualKey, p.GameplayGlow, p.BackgroundParticleDivisor, p.RoomFxOffsetMs, p.TimelineOffsetMs, session.Draw74Proxy);
        var host = new NativeFeedbackHost(this, session, notes, effects);
        var timeline = session.Timeline;
        bool temporal = effects && session.UsesGlowHistory;
        // A CGMK proxy without HOM needs exact presentation time, even within a tick.
        bool feedbackEnabled = FrameBinding.UsesTemporalProxy(timeline, time);
        double seconds = route?.RoomSeconds(elapsed) ?? session.RoomPlaybackAt(time);
        var glow = new GlowHistoryHost(this, session, route, notes, effects, visualKey, interactive, feedbackEnabled);
        var capture = CaptureNextFramePasses;
        CaptureNextFramePasses = null;
        try
        {
            nativeFeedback.ReplayGlow(session, HashCode.Combine(visualKey, interactive, route), temporal,
                time, seconds, elapsed, ref glow);
        }
        finally
        {
            CaptureNextFramePasses = capture;
            customEffects.RoomPlayback = null;
        }
        customEffects.RoomPlayback = timeline.IsCustomGimmick ? seconds : null;
        try { nativeFeedback.Render(session.FrameProxy, session, time, visualKey, interactive, ref host, feedbackEnabled); }
        finally { customEffects.RoomPlayback = null; }
    }

    internal static (long PreviousTick, bool KeepHistory) PlanInteractiveFeedback(
        long target, long previousTick, bool keepHistory, Func<long, double> hom) =>
        NativeFeedbackController.PlanInteractiveFeedback(target, previousTick, keepHistory, hom);

    Target BeginNativeProxySurface()
    {
        nativeProxySurface ??= new(canvas.Gpu, 320, 180);
        if (nativeFeedback.BeginProxySurface() == FeedbackSurfaceAction.RestoreHistory && nativeHistory != null)
            canvas.Pass(nativeProxySurface, nativeHistory.Texture, canvas.Basic, preserveAlpha: true);
        else
            canvas.Begin(nativeProxySurface, 320, 180, 320, 180, Color.Hex(0));
        canvas.Begin(nativeProxySurface, 320, 180, 320, 180);
        canvas.Flush();
        return nativeProxySurface;
    }

    void ApplyNativeFeedback(Session session, double time)
    {
        if (nativeProxySurface == null) return;
        double hom = session.Timeline.Get("hom", time);
        if (RenderPipeline.TryComputeProxyFeedback(hom, session.Timeline.Bpm.Beat(time), out var draw))
        {
            nativeFeedbackSnapshot ??= new(canvas.Gpu, 320, 180);
            canvas.Pass(nativeFeedbackSnapshot, nativeProxySurface.Texture, canvas.Basic);
            canvas.Begin(nativeProxySurface, 320, 180, 320, 180);
            var b = draw.Bounds;
            canvas.Quad(nativeFeedbackSnapshot.Texture, new(b.X, b.Y, b.Z, b.W), Color.White.Alpha(draw.Opacity), angle: draw.AngleDegrees);
            canvas.Flush();
        }
        nativeHistory ??= new(canvas.Gpu, 320, 180);
        canvas.Pass(nativeHistory, nativeProxySurface.Texture, canvas.Basic, preserveAlpha: true);
    }

    void ClearNativeFeedbackTargets()
    {
        foreach (var item in nativeFeedbackCheckpoints.Values) item.Dispose();
        nativeFeedbackCheckpoints.Clear();
    }

    void DisposeNativeFeedback()
    {
        ClearNativeFeedbackTargets();
        nativeFeedback.Reset();
        nativeProxySurface?.Dispose();
        nativeHistory?.Dispose();
        nativeFeedbackSnapshot?.Dispose();
    }
}
