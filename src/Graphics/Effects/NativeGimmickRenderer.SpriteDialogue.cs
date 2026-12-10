using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    Timeline? picturedTimeline;
    SpriteDialogueState? picturedObjects;

    private SpriteDialogueState? PreparePictured(Session session)
    {
        if (!session.NativeGimmick.HasBehavior("sprite-dialogue")) return null;
        Prepare(session);
        if (!ReferenceEquals(picturedTimeline, session.Timeline))
        {
            picturedTimeline = session.Timeline;
            picturedObjects = new(session.Timeline);
        }
        return picturedObjects;
    }

    /// <summary>o_pictured_2_pics 位于深度 750，在深度 701 的环境粒子及深度 700 的曲绘之后。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void DrawSpriteDialogueBackground(Session session, double time)
    {
        if (PreparePictured(session) is not { } state) return;
        var picture = state.PictureAt(time);
        if (picture.Visible) DrawSequenceSprite(session, "sp_pictured_2_pics", picture.Frame, 0, 0, 1, 1, 1, time);
        canvas.Flush();
    }

    /// <summary>负深度普通 Draw 事件位于常规 HUD 之后、Draw GUI Begin 后处理之前。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void DrawSpriteDialogueForeground(Session session, double time)
    {
        if (PreparePictured(session) is not { } state) return;
        behaviorSprites.Clear();
        NativeOfflineBehaviorEmitter.EmitSpriteDialogueForeground(state, current!.Data!, session.Timeline, time, behaviorSprites);
        DrawBehaviorSprites(session);
        canvas.Flush();
    }
}
