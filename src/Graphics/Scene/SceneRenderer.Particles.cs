// 场景合成协调器。对象背景、资源图层、轨道、固定 HUD 与后处理按显式边界组织；预览和视频导出共用此入口。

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
        var dust = new AmbientDustPass(session.Timeline, time,
            AmbientDustPass.FromPreviewDivisor(session.Project.BackgroundParticleDivisor),
            Legacy200Assets.Available, softwareHalo: false);
        foreach (var draw in dust.At(burstsOnly))
        {
            var sprite = draw.Legacy ? LegacySprite(draw.Sprite, draw.Frame) : dustTextures[draw.Frame];
            canvas.Quad(sprite, draw.Bounds, draw.Tint.Alpha(draw.Opacity));
        }
    }

    void DrawLoreleiSlashes(Session session, double time)
    {
        slashLines.Clear();
        CustomGimmickEmitter.AppendLoreleiSlashes(session.Timeline, time, slashLines);
        if (slashLines.Count == 0) return;
        canvas.SceneLines(slashLines);
    }

    readonly List<NativeLineCommand> slashLines = [];

    void DrawSlashes(Session session, double time)
    {
        slashLines.Clear();
        CustomGimmickEmitter.AppendSlashes(session.Timeline, time, slashLines, slashInstanceCache);
        canvas.SceneLines(slashLines);
    }
}
