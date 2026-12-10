// 按对象配置绘制曲绘图层。

using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    Timeline? selectionOwner;
    SpriteSelectionState? selectionState;
    /// <summary>按对象的曲绘组件配置绘制并报告是否接管该项。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    /// <returns>已由曲绘组件处理时为 true。</returns>
    public bool DrawConfiguredJacket(Session session, double time)
    {
        if (session.NativeGimmick.Behavior("multiply-jacket") is not { } component) return false;
        Prepare(session);
        string mod = component.Mod("frame");
        int index = 0;
        double frame = 0;
        if (component.SpriteLists.TryGetValue("variants", out var variants))
        {
            if (!ReferenceEquals(selectionOwner, session.Timeline))
            {
                selectionOwner = session.Timeline;
                selectionState = new(session.Timeline, mod, variants.Length);
            }
            index = selectionState!.At(time);
        }
        else
        {
            // A missing atlas leaves jacket rendering to KG. Reduce the double before
            // conversion so an arbitrarily long offline seek still wraps its frame.
            if (current == null || !current.Sprites.TryGetValue(component.Sprite("atlas"), out var atlas)
                || atlas.Frames.Count == 0) return false;
            double value = session.Timeline.Get(mod, time);
            if (!double.IsFinite(value)) return false;
            frame = (Math.Floor(value) % atlas.Frames.Count + atlas.Frames.Count) % atlas.Frames.Count;
        }
        behaviorSprites.Clear();
        int order = 0;
        KenomaGMK.Runtime.Behaviors.NativeBehaviorEmitter.EmitMultiplyJacket(current?.Data, component,
            index, _ => frame, behaviorSprites, ref order);
        canvas.Blend(BlendFactor.DestinationColor, BlendFactor.Zero);
        try
        {
            foreach (var cmd in behaviorSprites) DrawBehaviorSprite(cmd, component.Flag("linear", true));
        }
        finally { canvas.Blend(BlendFactor.SourceAlpha, BlendFactor.InverseSourceAlpha); }
        canvas.Flush();
        return true;
    }
}
