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
        int divisor = session.Project.BackgroundParticleDivisor;
        if (divisor <= 0) return;
        var timeline = session.Timeline;
        bool legacyDust = timeline.LegacyParticlesAt(time) && Legacy200Assets.Available;
        double alpha = timeline.Get("particle_alpha", time);
        var now = timeline.ParticleOffset(time);
        for (int i = LowerBound(timeline.Particles, time - 4, p => p.Time); i < timeline.Particles.Count && timeline.Particles[i].Time <= time; i++)
        {
            var p = timeline.Particles[i];
            if (divisor >= 3 && p.SecondChild) continue;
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
            if (!AmbientDust.TryPose(p,time,offset,out var position,out var fade)) continue;
            // pt_diamonddust 是 9×9、四帧、原点 (4,4) 的精灵。
            // 保留其透明中心与逐帧菱形描边，不用实心方块近似。
            var sprite = legacyDust ? LegacySprite("sp_lg_diamonddust", p.Frame) : dustTextures[p.Frame];
            canvas.Quad(sprite, new(position.X - 4, position.Y - 4, 9, 9), Color.Hsv(p.Hue,
                p.Saturation).Alpha((p.Burst ? 1 : alpha) * fade));
        }
    }

    void DrawLoreleiSlashes(Session session, double time)
    {
        var slashes = session.Timeline.LoreleiSlashes;
        int first = LowerBound(slashes, time - session.Timeline.SideSlashLookback, e => e.Time);
        if (first >= slashes.Count || slashes[first].Time > time) return;
        int end=first+1;
        while(end<slashes.Count && slashes[end].Time<=time) end++;
        slashLines.Clear();
        int order=0;
        KenomaGMK.Runtime.Timeline.NativeLorelei.AppendLines(slashes,first,end,time,slashLines,ref order,
            session.Timeline.IsCustomGimmick ? birth => session.Timeline.Get("lr_slash_close_time", birth) : null);
        canvas.SceneLines(slashLines);
    }

    readonly List<NativeLineCommand> slashLines = [];

    void DrawSlashes(Session session, double time)
    {
        var timeline = session.Timeline;
        slashLines.Clear();
        CustomGimmickEmitter.AppendSlashes(time, timeline.Callbacks, timeline.SlashSpans,
            birth => timeline.Get("set_slash_col", birth), slashLines, slashInstanceCache,
            birth => timeline.Get("slash_anycol_close_time", birth), timeline.SlashLookback);
        canvas.SceneLines(slashLines);
    }
}
