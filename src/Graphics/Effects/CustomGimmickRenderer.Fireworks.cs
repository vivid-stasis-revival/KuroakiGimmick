using KuroakiGimmick.Core;
using KenomaGMK.Runtime.Timeline;

namespace KuroakiGimmick.Graphics;

public sealed partial class CustomGimmickRenderer
{
    Target? fireworkMask;
    Shader fireworkCutout, fireworkComposite;
    internal const string FireworkCutoutSource = """
        #version 330 core
        in vec2 v_vTexcoord; in vec4 v_vColour;
        uniform sampler2D gm_BaseTexture;
        out vec4 fragColor;
        void main() {
            vec4 c=texture(gm_BaseTexture,v_vTexcoord)*v_vColour;
            if(c.a<=1.0/255.0) discard;
            // R carries monochrome intensity; G carries source coverage. Both
            // channels then receive XOR blending without changing Canvas alpha.
            fragColor=vec4(c.r,c.a,0.0,1.0);
        }
        """;
    internal const string FireworkCompositeSource = """
        #version 330 core
        in vec2 v_vTexcoord; in vec4 v_vColour;
        uniform sampler2D gm_BaseTexture;
        out vec4 fragColor;
        void main() {
            vec2 mask=texture(gm_BaseTexture,v_vTexcoord).rg;
            fragColor=vec4(v_vColour.rgb*mask.r,mask.g*v_vColour.a);
        }
        """;

    /// <summary>采样自定义烟花时间轴并绘制飞行与爆裂效果。</summary>
    /// <param name="scene">要绘制到的场景目标。</param>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void DrawFireworks(Target scene, Session session, double time)
    {
        if (session.Chart.ObjectName != "obj_custom_gimmick") return;
        var timeline = session.Timeline;
        var groups = CustomGimmickEmitter.EvaluateFireworkGroups(time, timeline.Fireworks, timeline.CustomFireworkColor);
        if (groups.Count == 0) return;
        fireworkMask ??= new(canvas.Gpu, 320, 180);
        // 同色对象在同一原生分辨率遮罩上执行 XOR；重叠后为黑色的区域在合成时透明。
        foreach (var group in groups)
        {
            canvas.Begin(fireworkMask, 320, 180, 320, 180, new(0, 0, 0, 0));
            canvas.Blend(BlendFactor.InverseDestinationColor, BlendFactor.InverseSourceColor);
            foreach (var rocket in group.Rockets)
                if (Image(session, "sp_sc_firework_star_0") is { } star)
                    canvas.Quad(star, new((float)(rocket.X - rocket.Size / 2), (float)(rocket.Y - rocket.Size / 2),
                        (float)rocket.Size, (float)rocket.Size), Color.White, angle: (float)rocket.Angle, shader: fireworkCutout);
            foreach (var pose in group.Fragments)
                if (Image(session, "sp_sc_firework_particle_" + pose.Frame) is { } fragment)
                    canvas.Quad(fragment, new((float)pose.X - 4, (float)pose.Y - 4, 9, 9), Color.White, shader: fireworkCutout);
            canvas.Flush();
            canvas.Blend(BlendFactor.SourceAlpha, BlendFactor.InverseSourceAlpha);
            canvas.Begin(scene, scene.Texture.Width, scene.Texture.Height, 320, 180);
            // col_convert 交换 GML 输入的 BGR 通道，谱面提供的是 RGB。
            canvas.Quad(fireworkMask.Texture, new(0, 0, 320, 180), Color.Hex((uint)Math.Clamp(group.Rgb, 0, 16777215)), shader: fireworkComposite);
            canvas.Flush();
        }
    }
}
