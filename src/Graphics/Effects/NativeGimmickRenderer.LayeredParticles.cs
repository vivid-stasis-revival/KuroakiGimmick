// 按阶段绘制 Plaudite 粒子、斩击和结尾画面。

using KuroakiGimmick.Core;
using KenomaGMK.Graphics.Scene;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    Timeline? plauditeTimeline;
    LayeredParticlesState? plauditeObjects;
    NativeEffectEvent[] plauditeEvents = [];
    readonly List<NativeLineCommand> plauditeLines = [];

    private LayeredParticlesState? PreparePlaudite(Session session)
    {
        if (!session.NativeGimmick.HasBehavior("jacket-particles")) return null;
        Prepare(session);
        if (!ReferenceEquals(plauditeTimeline, session.Timeline))
        {
            plauditeTimeline = session.Timeline;
            plauditeObjects = new(session.Timeline);
            // KG baked callback.Index is the original random seed for slashes, not the parser line number.
            plauditeEvents = session.Timeline.Callbacks
                .Where(c => c.Name is "plaudite_slash_saturday" or "plaudite_slash_dawn" or "plaudite_slash_neutral" or "plaudite_ending_event")
                .Select(c => new NativeEffectEvent(c.Name, c.Time * 1000, 0, 0, c.Value, 1, c.Index)).ToArray();
        }
        return plauditeObjects;
    }

    private SceneFrame? SamplePlaudite(Session session, double time, bool back = false, bool front = false,
        bool slashes = false, bool ending = false)
    {
        if (PreparePlaudite(session) is not { } state) return null;
        behaviorSprites.Clear();
        behaviorRects.Clear();
        plauditeLines.Clear();
        NativeOfflineBehaviorEmitter.EmitLayeredParticles(state, current!.Behavior("jacket-particles"),
            session.Timeline, slashes || ending ? plauditeEvents : [], time, back, front, slashes, ending,
            behaviorSprites, behaviorRects, plauditeLines);
        return new SceneFrame(time * 1000, session.Timeline.Bpm.Beat(time), false, false, [], emptyGlobals, behaviorSprites, [])
        { Rectangles = behaviorRects, Lines = plauditeLines };
    }

    public void DrawLayeredParticlesSlashes(Session session, double time, bool neutral)
    {
        if (SamplePlaudite(session, time, slashes: true) is { } frame)
            ExecuteStage(frame, neutral ? GimmickStages.AfterJacket : GimmickStages.Background);
    }

    public void DrawLayeredParticlesParticles(Session session, double time, bool front)
    {
        if (SamplePlaudite(session, time, back: !front, front: front) is { } frame)
            ExecuteStage(frame, front ? GimmickStages.AfterJacket : GimmickStages.Background);
    }

    public void DrawLayeredParticlesFinal(Session session, double time)
    {
        if (SamplePlaudite(session, time, ending: true) is { } frame)
            ExecuteStage(frame, GimmickStages.Scene);
    }

    public void DrawLayeredParticlesEndingGui(Session session, double time)
    {
        if (SamplePlaudite(session, time, ending: true) is not { } frame) return;
        ExecuteStage(frame, GimmickStages.Gui);
        ExecuteStage(frame, GimmickStages.Cover);
    }
}
