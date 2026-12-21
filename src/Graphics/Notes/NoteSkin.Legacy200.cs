using KenomaGMK.Graphics.Notes;

namespace KuroakiGimmick.Graphics;

public sealed partial class NoteSkin
{
    const int LegacyIndex = CustomScope.Legacy200Skin;
    SkinFrame?[]? legacyFrames;
    double legacyHoldOverlay;

    internal int CustomIndex(Timeline timeline, double time)
    {
        int skin = timeline.CustomSkinAt(time);
        return skin == LegacyIndex && !Legacy200Assets.Available ? 0 : skin;
    }

    // Keep the optional atlas separate from the original four skins.
    SkinFrame? LegacyFrame(int type, int lane)
    {
        int index = Legacy200SkinLayout.Default.FrameIndex(type, lane);
        if (index < 0) return null;
        legacyFrames ??= LoadLegacyFrames();
        return legacyFrames[index];
    }

    SkinFrame?[] LoadLegacyFrames()
    {
        var frames = Legacy200SkinLayout.Default.Frames;
        var (loaded, regions) = NoteTextureAtlas.Load(canvas.Gpu, frames,
            open: static frame => Legacy200Assets.Open(frame.SourceSprite!, frame.SourceFrame));
        return frames.Select(frame => new SkinFrame(frame, loaded[frame.File], regions[frame.File])).ToArray();
    }

    void DisposeLegacyFrames()
    {
        if (legacyFrames == null) return;
        canvas.Flush();
        foreach (var texture in legacyFrames.Select(frame => frame?.Texture).Distinct()) texture?.Dispose();
        legacyFrames = null;
    }

    // The real legacy hold is a solid 1+20+1 strip, not a stretched sprite. Both
    // native note renderers pass angle 0 for holds; only the caps use the chip art.
    void DrawLegacyBody(HoldGeometry hold, float x, int lane, double alpha)
    {
        if (!hold.ClipLegacy200Body(-8, 188, lane >= 2, legacyHoldOverlay,
            out float top, out float height, out Color edge, out Color fill)) return;
        canvas.Fill(new(x - 11, top, 1, height), edge.Alpha(alpha));
        canvas.Fill(new(x - 10, top, 20, height), fill.Alpha(alpha));
        canvas.Fill(new(x + 10, top, 1, height), edge.Alpha(alpha));
    }
}
