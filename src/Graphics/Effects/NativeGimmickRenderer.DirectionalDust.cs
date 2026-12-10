// 处理 Starcrashers 后段回调以及 Allison 音符皮肤的动态混合。

using System;
using System.Numerics;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    private Session? lateSession;
    private DirectionalDustTimeline? lateEvents;
    private DirectionalDustTimeline? Late(Session session)
    {
        if (!session.NativeGimmick.HasBehavior("masked-starfield") || current?.Data == null) return null;
        if (!ReferenceEquals(lateSession, session))
        {
            lateSession = session;
            lateEvents = new DirectionalDustTimeline(session.Timeline, session.Chart, session.Duration);
        }
        return lateEvents;
    }

    /// <summary>原版 obj_starcrashers_mask.Draw 在切换到遮罩目标前，以反目标色和反源色将 o_pt_diamonddust_invmask 绘制到场景；此处的合成顺序依赖这一目标切换。</summary>
    /// <param name="scene">要绘制到的场景目标。</param>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void DrawMaskedStarFieldLateDust(Target scene, Session session, double time)
    {
        Prepare(session);
        var data = Late(session);
        if (data == null) return;
        behaviorSprites.Clear();
        KenomaGMK.Runtime.Behaviors.NativeOfflineBehaviorEmitter.EmitMaskedStarFieldLateDust(data, time, behaviorSprites);
        if (behaviorSprites.Count == 0) return;
        canvas.Begin(scene, scene.Texture.Width, scene.Texture.Height, 320, 180);
        canvas.Blend(BlendFactor.InverseDestinationColor, BlendFactor.InverseSourceColor);
        try { DrawBehaviorSprites(session); }
        finally { canvas.Blend(BlendFactor.SourceAlpha, BlendFactor.InverseSourceAlpha); }
        canvas.Flush();
    }
}
