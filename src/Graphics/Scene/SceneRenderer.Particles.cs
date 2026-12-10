// 场景合成协调器。对象背景、资源图层、轨道、固定 HUD 与后处理按显式边界组织；预览和视频导出共用此入口。

using System.Numerics;
using KenomaGMK.Graphics.Scene;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class SceneRenderer
{
    /// <summary>
    /// 绘制烘焙好的确定性粒子。速度按原版 60 Hz 逻辑 tick 定义，与显示帧率无关；
    /// burstsOnly 用于把爆发批次拆到 jacket 之后绘制，两次调用互补而不重复。
    /// </summary>
    void DrawParticles(Session session, double time, bool burstsOnly = false)
    {
        if (session.NativeGimmick.HasBehavior("jacket-particles")) return;
        var timeline = session.Timeline;
        double alpha = timeline.Get("particle_alpha", time);
        var now = timeline.ParticleOffset(time);
        for (int i = LowerBound(timeline.Particles, time - 4, p => p.Time); i < timeline.Particles.Count && timeline.Particles[i].Time <= time; i++)
        {
            var p = timeline.Particles[i];
            double age = time - p.Time;
            if (burstsOnly ? !p.Burst : session.NativeGimmick.Data?.BurstAfterJacket == true && p.Burst)
            {
                continue;
            }
            if (time >= p.Death)
            {
                continue;
            }
            if (!p.Burst && alpha <= 0)
            {
                continue;
            }
            var offset = p.Burst && !p.FollowPower ? Vector2.Zero : now - timeline.ParticleOffset(p.Time);
            float x = p.X + p.Vx * (float)age * 60 + offset.X, y = p.Y + p.Vy * (float)age * 60 + offset.Y;
            if (x < -50 || x > 370 || y < -50 || y > 230)
            {
                continue;
            }
            // pt_diamonddust 是 9×9、四帧、原点 (4,4) 的精灵。
            // 保留其透明中心与逐帧菱形描边，不用实心方块近似。
            canvas.Quad(dustTextures[p.Frame], new(x - 4, y - 4, 9, 9), Color.Hsv(p.Hue,
                p.Saturation).Alpha((p.Burst ? 1 : alpha) * (1 - age / p.Life)));
        }
    }

    void DrawLoreleiSlashes(Session session, double time)
    {
        var slashes = session.Timeline.LoreleiSlashes;
        int first = LowerBound(slashes, time - 1, e => e.Time);
        if (first >= slashes.Count || slashes[first].Time > time) return;
        for (int pass = 0; pass < 2; pass++)
        {
            canvas.Blend(pass == 0 ? BlendFactor.SourceAlpha : BlendFactor.InverseDestinationColor,
                pass == 0 ? BlendFactor.InverseSourceAlpha : BlendFactor.Zero);
            for (int i = first; i < slashes.Count && slashes[i].Time <= time; i++)
            {
                var e = slashes[i];
                double age = time - e.Time;
                if (age >= 1 || (e.Color == 0) != (pass == 0)) continue;
                var color = Color.GameMaker(e.Color);
                float width = (float)(12 * (1 - age) * (1 - age));
                for (int n = 0; n < e.Count; n++)
                {
                    uint seed = unchecked((uint)e.Index * 65537 + (uint)n * 127 + 3127);
                    float side = Timeline.Hash(seed) < .5f ? 0 : 207;
                    canvas.Line(side + Timeline.Hash(seed + 1) * 110, -10,
                        side + Timeline.Hash(seed + 2) * 110, 190, width, color);
                }
            }
        }
        canvas.Blend(BlendFactor.SourceAlpha, BlendFactor.InverseSourceAlpha);
    }

    readonly List<NativeLineCommand> slashLines = [];

    void DrawSlashes(Session session, double time)
    {
        var timeline = session.Timeline;
        slashLines.Clear();
        CustomGimmickEmitter.AppendSlashes(time, timeline.Callbacks, timeline.SlashSpans,
            birth => timeline.Get("set_slash_col", birth), slashLines, slashInstanceCache);
        foreach (var line in slashLines) canvas.SceneLine(line);
    }
}
