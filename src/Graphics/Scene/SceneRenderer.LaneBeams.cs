using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class SceneRenderer
{
    readonly Dictionary<(string, int), Texture> legacySprites = [];

    Texture LegacySprite(string name, int frame = 0)
    {
        if (!legacySprites.TryGetValue((name, frame), out var texture))
            legacySprites[(name, frame)] = texture = Legacy200Assets.Load(canvas.Gpu, name, frame);
        return texture;
    }

    void DrawLegacyRails(double alpha)
    {
        // sp_laneOverlay_old covers columns 115..205. The frame and the
        // separate receptor layer stop at row 164 even when the HUD is faded.
        for (int i = 0; i < 4; i++)
        {
            int x = 115 + i * 23;
            canvas.Fill(new(x, 0, 22, 144), Color.Hex(i < 2 ? 0x002323u : 0x270027u).Alpha(alpha));
            if (i < 3)
                canvas.Fill(new(x + 22, 0, 1, 144), Color.Hex(i switch
                {
                    0 => 0x006363u, 1 => 0x333e7cu, _ => 0x600060u
                }).Alpha(alpha));
        }
        canvas.Quad(LegacySprite("sp_lg_asset_frame"), new(0, 0, 320, 180), Color.White.Alpha(alpha));
    }

    // 6222 o_pressindicator: 22x144, origin (11,144), anchored to the physical
    // key rather than the note's xoffset, driven or speed. A one-column alpha
    // ramp plus vertex tint also works with existing resource packs.
    const double BeamRise = .0625, BeamRelease = .25;
    readonly Texture laneBeam;

    static Texture CreateLaneBeam(GpuDevice gpu)
    {
        var pixels = new byte[144 * 4];
        for (int y = 0; y < 144; y++)
        {
            int i = y * 4;
            pixels[i] = pixels[i + 1] = pixels[i + 2] = 255;
            pixels[i + 3] = (byte)Math.Round(255 * Math.Max(0, y - 1) / 142d);
        }
        return new Texture(gpu, 1, 144, pixels);
    }

    // KG has no physical key state. A tap lasts one rise, a hold until release,
    // and a wide note lights its two eligible keys. No synthetic presses for mines.
    internal static void SampleBeams(NoteIndex index, double time, Span<(float Width, float Height)> beams,
        Timeline? transitions = null)
    {
        Span<double> pressed = stackalloc double[4], released = stackalloc double[4];
        pressed.Fill(double.NegativeInfinity);
        released.Fill(double.NegativeInfinity);
        foreach (var item in index.PreviewVisible(time - BeamRelease - BeamRise, time, 1))
        {
            var note = item.Value.Note;
            if (note.Type is not (0 or 1 or 2 or 8)) continue;
            bool wide = note.Type is 1 or 8;
            if ((uint)note.Lane >= (wide ? 3u : 4u)) continue;
            double end = note.Type == 2 && note.End > note.Time ? note.End : note.Time + BeamRise;
            for (int lane = note.Lane; lane <= note.Lane + (wide ? 1 : 0); lane++)
            {
                if (note.Time > released[lane]) pressed[lane] = note.Time;
                released[lane] = Math.Max(released[lane], end);
            }
        }
        for (int lane = 0; lane < 4; lane++)
            beams[lane] = transitions?.PressBeamAt(pressed[lane], released[lane], time) ??
                (CubicDecay((time - released[lane]) / BeamRelease),
                1 - CubicDecay((time - pressed[lane]) / BeamRise));
    }

    static float CubicDecay(double t)
    {
        float left = (float)Math.Clamp(1 - t, 0, 1);
        return left * left * left;
    }

    void DrawLaneBeams(Session session, double time, double backgroundAlpha, bool legacy = false)
    {
        double alpha = (legacy ? 1 : .25) * session.Project.LaneBeamOpacity * backgroundAlpha;
        if (alpha <= 0) return;
        var transitions = session.Timeline.HasUiTransitions && Legacy200Assets.Available ? session.Timeline : null;
        bool green = session.Timeline.Get("chorus_greenleft_overlay", time) >= .5;
        Span<(float Width, float Height)> beams = stackalloc (float, float)[4];
        if (session.EnhanceAuto is { } plan)
        {
            for (int k = 0; k < 4; k++)
            {
                var key = plan.Key(k, time);
                beams[k] = transitions?.PressBeamAt(key.Start, key.End, time) ??
                    (CubicDecay((time - key.End) / BeamRelease), 1 - CubicDecay((time - key.Start) / BeamRise));
            }
        }
        else SampleBeams(session.NoteIndex, time, beams, transitions);
        for (int lane = 0; lane < 4; lane++)
        {
            float width = 22 * beams[lane].Width, height = 144 * beams[lane].Height;
            if (width <= 0 || height <= 0) continue;
            var color = Color.Hex(lane >= 2 ? 0xff0095u : green ? 0x00ff11u : 0x0099ffu);
            bool oldArt = legacy && !green;
            var texture = oldArt ? LegacySprite("sp_lg_press", lane / 2) : laneBeam;
            canvas.Quad(texture, new(126 + lane * 23 - width / 2, 144 - height, width, height),
                (oldArt ? Color.White : color).Alpha(alpha));
        }
    }
}
