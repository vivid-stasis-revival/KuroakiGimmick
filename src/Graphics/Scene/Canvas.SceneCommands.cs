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
            // For an exact even-ratio point downsample the raster center maps to an integer
            // source boundary. Interpolated UVs can straddle that boundary across the two
            // triangles. Move it to the chosen texel center, not an arbitrary epsilon.
            Rect? uv = null;
            if (texture.PointSampled && (command.StretchToScreen || command.Angle == 0 &&
                command.Position == origin * command.Scale && extent * command.Scale == new Vector2(320,180)))
            {
                static float Phase(int source,float destination) =>
                    destination >= 1 && destination == MathF.Floor(destination) && source % destination == 0 &&
                    (int)(source / destination) % 2 == 0 ? .5f / source : 0;
                float u=Phase(texture.Width,320*PixelScaleX),v=Phase(texture.Height,180*PixelScaleY);
                if (u!=0 || v!=0) uv=new(u,v,1,1);
            }
            if (command.StretchToScreen) Quad(texture, new(0, 0, 320, 180), tint,uv);
            else
            {
                var pose = ImageQuad.SpritePose(origin, command.Scale, command.Angle, command.Position);
                var q = ImageQuad.FromPixels(pose,0,0,extent.X,extent.Y);
                Polygon(texture,q.TopLeft,q.TopRight,q.BottomLeft,q.BottomRight,tint,uv);
            }
        }
        finally { if (command.Clip != null) Clip(null); }
    }

    // Composite a resolved whole surface onto its logical quad. Pixel dimensions may differ
    // (e.g. a high-resolution application mapped to 320x180, or the cached 324x196 title).
    internal void SceneSurface(Texture texture, Vector4 rect, Matrix3x2 transform, float alpha, Shader? shader = null)
    {
        Polygon(texture, Vector2.Transform(new(rect.X, rect.Y), transform),
            Vector2.Transform(new(rect.X + rect.Z, rect.Y), transform),
            Vector2.Transform(new(rect.X, rect.Y + rect.W), transform),
            Vector2.Transform(new(rect.X + rect.Z, rect.Y + rect.W), transform), Color.White.Alpha(alpha), shader: shader);
    }

    internal void SceneLine(NativeLineCommand line)
    {
        bool inverse = line.Blend is "invert" or "inverse-destination-zero";
        if (inverse) Blend(BlendFactor.InverseDestinationColor,
            line.Blend == "invert" ? BlendFactor.InverseSourceColor : BlendFactor.Zero);
        try { Line(line.Start.X, line.Start.Y, line.End.X, line.End.Y, line.Width, Color.GameMaker(line.ColorBgr).Alpha(line.Alpha)); }
        finally { if (inverse) Blend(BlendFactor.SourceAlpha, BlendFactor.InverseSourceAlpha); }
    }

    // A full slash batch can contain thousands of lines. Switch blend only at group
    // boundaries; a per-line switch would flush every primitive independently.
    internal void SceneLines(List<NativeLineCommand> lines)
    {
        if (lines.Count==0) return;
        var source=blendSource;
        var destination=blendDestination;
        try
        {
            foreach(var line in lines)
            {
                bool inverse=line.Blend is "invert" or "inverse-destination-zero";
                var src=inverse?BlendFactor.InverseDestinationColor:source;
                var dst=inverse?(line.Blend=="invert"?BlendFactor.InverseSourceColor:BlendFactor.Zero):destination;
                if(blendSource!=src || blendDestination!=dst) Blend(src,dst);
                Line(line.Start.X,line.Start.Y,line.End.X,line.End.Y,line.Width,Color.GameMaker(line.ColorBgr).Alpha(line.Alpha));
            }
        }
        finally { if(blendSource!=source || blendDestination!=destination) Blend(source,destination); }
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
