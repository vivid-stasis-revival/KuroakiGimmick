// 绘制侧边星场、背景与结束闪烁。

using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    Session? stargazersOwner;
    SideStarFieldState? stargazersState;
    /// <summary>绘制侧边星场组件的背景。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void DrawSideStarFieldBackground(Session session, double time)
    {
        if (!session.NativeGimmick.HasBehavior("side-starfield")) return;
        Prepare(session);
        behaviorSprites.Clear();
        int order=0;
        double offset=-60*GimmickRoomLayerTimeline.IntegratedFrames(session.Timeline,"sg_bg_speed",time);
        int height=current!.Sprites.TryGetValue("sp_stargazers_checkers",out var sprite) ? sprite.Height : 180;
        NativeBehaviorEmitter.EmitSideBackground(current.Data, session.Timeline.Get("sg_bg_alpha",time), offset,height,
            behaviorSprites,ref order);
        DrawBehaviorSprites(session);
        canvas.Flush();
    }
    /// <summary>按生成来源筛选并绘制指定时刻的侧边星体。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    /// <param name="fromSpawner">是否选择由生成器自动创建的实例。</param>
    public void DrawSideStarFieldStars(Session session, double time, bool fromSpawner)
    {
        if (!session.NativeGimmick.HasBehavior("side-starfield")) return;
        // 存在 proxy 时，基础 Draw GUI 的清屏会抹去深度 101 的星体；由回调创建的深度 0 星体在清屏之后绘制。
        if (fromSpawner && session.NativeApplicationProxyEnabled) return;
        Prepare(session);
        if (!ReferenceEquals(stargazersOwner, session))
        {
            stargazersOwner = session;
            stargazersState = new(session.Timeline, session.Chart, session.Duration);
        }
        behaviorSprites.Clear();
        int order=0;
        NativeBehaviorEmitter.EmitSideStars(stargazersState!.At(time,fromSpawner),session.NativeApplicationProxyEnabled,
            behaviorSprites,ref order);
        DrawBehaviorSprites(session);
        canvas.Flush();
    }
    /// <summary>绘制侧边星场结尾触发的闪烁。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void DrawSideStarFieldEndBlip(Session session, double time)
    {
        if (!session.NativeGimmick.HasBehavior("side-starfield")) return;
        if (SideStarFieldState.EndBlipBirth(session.Timeline, time) is not { } birth) return;
        DrawNativeEndBlip(session, time, birth);
    }
    void DrawNativeEndBlip(Session session, double time, double birth)
    {
        behaviorSprites.Clear();
        behaviorRects.Clear();
        int order = 0;
        KenomaGMK.Runtime.Behaviors.NativeBehaviorEmitter.EmitEndBlip(birth, time, behaviorSprites, behaviorRects, ref order);
        foreach (var cmd in behaviorRects)
            canvas.SceneRectangle(cmd);
        DrawBehaviorSprites(session);
        canvas.Flush();
    }
}
