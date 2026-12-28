using KenomaGMK.Graphics.Notes;

namespace KuroakiGimmick.Graphics;

public sealed partial class NoteSkin
{
    const int LegacyIndex = CustomScope.Legacy200Skin;
    SkinFrame?[]? legacyFrames;
    double legacyHoldOverlay;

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
}
