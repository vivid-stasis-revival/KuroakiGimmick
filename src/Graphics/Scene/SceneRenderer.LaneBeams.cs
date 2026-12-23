// 宿主轨道光效与旧版轨道精灵加载适配；光效触发、衰减曲线、配色与几何均由 KenomaGMK.Graphics.Scene.LaneBeam
// 及 KenomaGMK.Runtime.Timeline.LaneBeamSampler 求值。

using KenomaGMK.Graphics.Scene;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class SceneRenderer
{
    readonly Dictionary<(string, int), Texture> legacySprites = [];
    readonly Texture laneBeam;

    Texture LegacySprite(string name, int frame = 0)
    {
        if (!legacySprites.TryGetValue((name, frame), out var texture))
            legacySprites[(name, frame)] = texture = Legacy200Assets.Load(canvas.Gpu, name, frame);
        return texture;
    }

    void DrawLegacyRails(double alpha)
    {
        foreach (var fill in PlayfieldLayerBands.LegacyRailFills)
            canvas.Fill(fill.Bounds, Color.Hex(fill.Rgb).Alpha(alpha));
        canvas.Quad(LegacySprite(PlayfieldLayerBands.LegacyRailsFrameSprite), new(0, 0, 320, 180), Color.White.Alpha(alpha));
    }

    static Texture CreateLaneBeam(GpuDevice gpu)
    {
        var pixels = new byte[LaneBeam.RampTextureHeight * 4];
        LaneBeam.WriteAlphaRampRgba(pixels);
        return new Texture(gpu, 1, LaneBeam.RampTextureHeight, pixels);
    }

    internal static void SampleBeams(NoteIndex index, double time, Span<(float Width, float Height)> beams,
        Timeline? transitions = null) =>
        LaneBeamSampler.SampleFromNotes(index, time, beams, transitions);

    void DrawLaneBeams(Session session, double time, double backgroundAlpha, bool legacy = false)
    {
        Span<LanePressInterval> keyIntervals = stackalloc LanePressInterval[LaneBeam.LaneCount];
        bool hasKeys = false;
        if (session.EnhanceAuto is { } plan)
        {
            for (int k = 0; k < LaneBeam.LaneCount; k++)
            {
                var key = plan.Key(k, time);
                keyIntervals[k] = new(key.Start, key.End);
            }
            hasKeys = true;
        }

        Span<LaneBeamQuad> quads = stackalloc LaneBeamQuad[LaneBeam.LaneCount];
        int count = LaneBeamSampler.EvaluateQuads(
            session.Timeline,
            session.NoteIndex,
            time,
            session.Project.LaneBeamOpacity,
            backgroundAlpha,
            legacy,
            Legacy200Assets.Available,
            hasKeys ? keyIntervals : default,
            quads);

        for (int i = 0; i < count; i++)
        {
            var quad = quads[i];
            var texture = quad.UseLegacySprite ? LegacySprite(LaneBeam.LegacySpriteName, quad.LegacyFrame) : laneBeam;
            canvas.Quad(texture, quad.Bounds, quad.Color);
        }
    }
}
