using KuroakiGimmick.Core;
using KenomaGMK.Runtime.Timeline;

namespace KuroakiGimmick.Graphics;

public sealed partial class CustomGimmickRenderer
{
    readonly KenomaGMK.SDL3.FrameTargets<Target> attachments;
    readonly Shader fireworkCutout, fireworkComposite;
    internal static string FireworkCutoutSource => KenomaGMK.SDL3.FireworkShaders.CutoutSource;
    internal static string FireworkCompositeSource => KenomaGMK.SDL3.FireworkShaders.CompositeSource;

    /// <summary>采样自定义烟花时间轴并绘制飞行与爆裂效果。</summary>
    /// <param name="scene">要绘制到的场景目标。</param>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void DrawFireworks(Target scene, Session session, double time)
    {
        if (session.Chart.ObjectName != "obj_custom_gimmick") return;
        var timeline = session.Timeline;
        var groups = CustomGimmickEmitter.FireworkBatches(time, timeline.Fireworks, timeline.CustomFireworkColor);
        if (groups.Count == 0) return;
        var fireworkMask = attachments[KenomaGMK.Graphics.Scene.RenderPipeline.Attachment.FireworkMask];
        // 同色对象在同一原生分辨率遮罩上执行 XOR；重叠后为黑色的区域在合成时透明。
        foreach (var group in groups)
        {
            canvas.Begin(fireworkMask, 320, 180, 320, 180, new(0, 0, 0, 0));
            canvas.Blend(BlendFactor.InverseDestinationColor, BlendFactor.InverseSourceColor);
            foreach (var cmd in group.Sprites)
            {
                if (Image(session,cmd.Sprite+"_"+cmd.Frame) is not { } texture) continue;
                bool rocket = cmd.Sprite == "sp_sc_firework_star";
                int extent = rocket ? 14 : 9, origin = rocket ? 7 : 4;
                canvas.Quad(texture,new(cmd.Position.X-origin*cmd.Scale.X, cmd.Position.Y-origin*cmd.Scale.Y,
                    extent*cmd.Scale.X, extent*cmd.Scale.Y), Color.White,angle:-cmd.Angle,shader:fireworkCutout);
            }
            canvas.Flush();
            canvas.Blend(BlendFactor.SourceAlpha, BlendFactor.InverseSourceAlpha);
            canvas.Begin(scene, scene.Texture.Width, scene.Texture.Height, 320, 180);
            // col_convert 交换 GML 输入的 BGR 通道，谱面提供的是 RGB。
            canvas.Quad(fireworkMask.Texture, new(0, 0, 320, 180), Color.Hex(group.Rgb), shader: fireworkComposite);
            canvas.Flush();
        }
    }
}
