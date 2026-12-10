using System.Numerics;
using KenomaGMK.Graphics.Scene;

namespace KuroakiGimmick.Graphics;

public sealed partial class Canvas
{
    // The logical extent is not necessarily the PNG size; custom assets without a manifest
    // still have GameMaker origins. Scale (including flips) and rotation follow that origin.
    internal void SceneSprite(NativeSpriteCommand command, Texture texture, Vector2 extent, Vector2 origin)
    {
        var tint = Color.GameMaker(command.ColorBgr).Alpha(command.Alpha);
        if (command.Clip is { } clipBounds)
            Clip(new(clipBounds.X, clipBounds.Y, clipBounds.Z, clipBounds.W));
        try
        {
            if (command.StretchToScreen) Quad(texture, new(0, 0, 320, 180), tint);
            else
            {
                var transform = Matrix3x2.CreateTranslation(-origin) * Matrix3x2.CreateScale(command.Scale)
                    * Matrix3x2.CreateRotation(-command.Angle * MathF.PI / 180) * Matrix3x2.CreateTranslation(command.Position);
                Polygon(texture, Vector2.Transform(Vector2.Zero, transform), Vector2.Transform(new(extent.X, 0), transform),
                    Vector2.Transform(new(0, extent.Y), transform), Vector2.Transform(extent, transform), tint);
            }
        }
        finally { if (command.Clip != null) Clip(null); }
    }

    // Composite a resolved whole surface onto its logical quad. Pixel dimensions may differ
    // (e.g. a high-resolution application mapped to 320x180, or the cached 324x196 title).
    internal void SceneSurface(Texture texture, Vector4 rect, Matrix3x2 transform, float alpha)
    {
        Polygon(texture, Vector2.Transform(new(rect.X, rect.Y), transform),
            Vector2.Transform(new(rect.X + rect.Z, rect.Y), transform),
            Vector2.Transform(new(rect.X, rect.Y + rect.W), transform),
            Vector2.Transform(new(rect.X + rect.Z, rect.Y + rect.W), transform), Color.White.Alpha(alpha));
    }

    internal void SceneLine(NativeLineCommand line)
    {
        bool inverse = line.Blend is "invert" or "inverse-destination-zero";
        if (inverse) Blend(BlendFactor.InverseDestinationColor,
            line.Blend == "invert" ? BlendFactor.InverseSourceColor : BlendFactor.Zero);
        try { Line(line.Start.X, line.Start.Y, line.End.X, line.End.Y, line.Width, Color.GameMaker(line.ColorBgr).Alpha(line.Alpha)); }
        finally { if (inverse) Blend(BlendFactor.SourceAlpha, BlendFactor.InverseSourceAlpha); }
    }

    internal void SceneRectangle(NativeRectCommand command)
    {
        var r = command.Rect;
        var tint = Color.GameMaker(command.ColorBgr).Alpha(command.Alpha);
        if (command.Transform is not { } m) Fill(new(r.X, r.Y, r.Z, r.W), tint);
        else Polygon(White, Vector2.Transform(new(r.X, r.Y), m), Vector2.Transform(new(r.X + r.Z, r.Y), m),
            Vector2.Transform(new(r.X, r.Y + r.W), m), Vector2.Transform(new(r.X + r.Z, r.Y + r.W), m), tint);
    }
}
