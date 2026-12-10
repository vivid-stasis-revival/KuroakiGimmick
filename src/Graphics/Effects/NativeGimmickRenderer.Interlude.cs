// 绘制原版演出插段。

using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    /// <summary>将插段采样状态中的背景、立绘及着色绘制到场景。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="state">当前插段的采样状态。</param>
    public void Interlude(Session session, NativeInterludeState state)
    {
        Prepare(session);
        behaviorSprites.Clear();
        behaviorRects.Clear();
        KenomaGMK.Runtime.Interludes.NativeInterludeEmitter.AppendScene(state, behaviorSprites, behaviorRects);
        var frame = new KenomaGMK.Graphics.Scene.SceneFrame(state.SongTime * 1000,
            session.Timeline.Bpm.Beat(state.SongTime), false, false, [], emptyGlobals, behaviorSprites, [])
        { Rectangles = behaviorRects };
        ExecuteStage(frame, GimmickStages.Gui, linearPortraits: true);
        canvas.Flush();
    }
}
