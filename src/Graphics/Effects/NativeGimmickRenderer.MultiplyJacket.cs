// 按对象配置绘制曲绘图层。

using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    readonly NativeSurfaceBehaviors surfaceBehaviors = new();
    /// <summary>按对象的曲绘组件配置绘制并报告是否接管该项。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    /// <returns>已由曲绘组件处理时为 true。</returns>
    public bool DrawConfiguredJacket(Session session, double time)
    {
        var commands = surfaceBehaviors.Jacket(session.Timeline, ComponentsFor(session).State, time);
        if (commands == null) return false;
        canvas.Blend(BlendFactor.DestinationColor, BlendFactor.Zero);
        try
        {
            foreach (var cmd in commands) DrawBehaviorSprite(cmd);
        }
        finally { canvas.Blend(BlendFactor.SourceAlpha, BlendFactor.InverseSourceAlpha); }
        canvas.Flush();
        return true;
    }
}
