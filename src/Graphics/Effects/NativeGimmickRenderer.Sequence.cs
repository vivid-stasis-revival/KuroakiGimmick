using KenomaGMK.Graphics.Scene;
// 为剧情序列加载纹理并绘制精灵。

using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    /// <summary>按精灵名取一帧纹理，走与对象绘制同一条缓存；调用方不得持有或释放返回的纹理。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="sprite">精灵资源键。</param>
    /// <param name="frame">要绘制的精灵帧号。</param>
    /// <returns>对应的精灵纹理，资源不可用时可为 null。</returns>
    public Texture? SequenceTexture(Session session, string sprite, int frame = 0)
    {
        Prepare(session);
        return Image(sprite, frame);
    }

    internal void DrawPresentationSprite(Session session, NativeSpriteCommand cmd, double time)
    {
        Prepare(session);
        if (cmd.StretchToScreen)
        {
            if (Image(cmd.Sprite,cmd.Frame) is {} texture)
                canvas.Quad(texture,new(0,0,320,180),Color.GameMaker(cmd.ColorBgr).Alpha(cmd.Alpha));
            return;
        }
        DrawSequenceSprite(session,cmd.Sprite,cmd.Frame,cmd.Position.X,cmd.Position.Y,cmd.Scale.X,cmd.Scale.Y,
            cmd.Alpha,time,cmd.Effect,cmd.LinearSampling);
    }

    /// <summary>
    /// 着色器与参数由 ScenePresentation 求值，宿主只绑定纹理与设备资源。
    /// uniform 取值非有限或超出 float 范围、以及任一 sampler 图片缺失，都直接放弃本次绘制并写诊断，不退化成无 shader 的版本。
    /// sampler 单元从 1 开始，0 留给 gm_BaseTexture。原点取自 profile 的精灵定义，不假定居中。
    /// </summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="name">精灵键。</param>
    /// <param name="frame">要绘制的精灵帧号。</param>
    /// <param name="x">逻辑横坐标。</param>
    /// <param name="y">逻辑纵坐标。</param>
    /// <param name="sx">水平缩放倍率。</param>
    /// <param name="sy">垂直缩放倍率。</param>
    /// <param name="alpha">绘制不透明度。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    /// <param name="material">可选的已求值着色通道。</param>
    /// <param name="linear">是否使用线性过滤。</param>
    public void DrawSequenceSprite(Session session, string name, int frame, double x, double y, double sx, double sy, double alpha, double time, NativeShaderPass? material = null, bool linear = false)
    {
        Prepare(session);
        if (current == null || !current.Sprites.TryGetValue(name, out var sprite) || alpha <= 0 || sx == 0 || sy == 0 || Image(name, frame, linear: linear) is not { } texture) return;
        var pinned = new List<Texture> { texture };
        PinImage(texture);
        try
        {
            Shader? program = null;
            if (material is {} pass && shaders.TryGetValue(pass.Shader, out program))
            {
                var inputs=ResolveImages(program,pass,texture,pinned);
                canvas.Flush();
                program.BindMaterial(pass,inputs,texture,time);
            }
            var pose = ImageQuad.SpritePose(new(sprite.OriginX,sprite.OriginY),new((float)sx,(float)sy),0,new((float)x,(float)y));
            var q = ImageQuad.FromPixels(pose,0,0,sprite.Width,sprite.Height);
            canvas.Polygon(texture,q.TopLeft,q.TopRight,q.BottomLeft,q.BottomRight,Color.White.Alpha(alpha),shader:program);
            canvas.Flush();
            RecordGuiArtwork(texture, q.TopLeft.X, q.TopLeft.Y,
                q.BottomRight.X - q.TopLeft.X, q.BottomRight.Y - q.TopLeft.Y);
        }
        catch(Exception e) when (ResourcePaths.IsResourceError(e))
        {
            current.Fail(name,e.Message);
        }
        finally
        {
            foreach (var image in pinned) UnpinImage(image);
        }
    }
}
