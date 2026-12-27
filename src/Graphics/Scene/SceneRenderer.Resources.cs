// 场景合成协调器。对象背景、资源图层、轨道、固定 HUD 与后处理按显式边界组织；预览和视频导出共用此入口。

using System.Numerics;
using KenomaGMK.Graphics;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class SceneRenderer
{
    /// <summary>会话换了图片集合才整批丢弃缓存；释放 GPU 纹理前必须先 Flush，否则仍在队列里的批次会引用已销毁的纹理。</summary>
    void PrepareImages(Session session)
    {
        if (ReferenceEquals(loadedImages, session.Images))
        {
            return;
        }
        canvas.Flush();
        foreach (var texture in customTextures.Values)
        {
            texture.Dispose();
        }
        customTextures.Clear();
        loadedImages = session.Images;
        textureLru.Clear();
        failedTextures.Clear();
        textureBytes = 0;
        jacketTexture?.Dispose();
        jacketTexture = null;
        jacketPath = null;
    }

    Target? jacketSurface;

    /// <summary>按时间取当前 jacket；解码失败只记一次诊断并进入 failedTextures，不每帧重试。切换纹理前先 Flush。</summary>
    void DrawJacket(Session session, double time)
    {
        // bgparticles200 bypasses jacket multiplication, not the particles or their alpha track.
        if (session.Timeline.LegacyParticlesAt(time)) return;
        if (session.NativeGimmick.Data?.Sequence?.JacketEndTime is { } end && time >= end) return;
        var jackets = session.Jackets;
        string? path = jackets.At(session.Timeline, time);
        if (path != jacketPath)
        {
            canvas.Flush();
            jacketTexture?.Dispose();
            jacketTexture = null;
            jacketPath = path;
            if (path != null && !failedTextures.Contains(path))
            {
                try
                {
                    jacketTexture = new JacketTexture(canvas.Gpu, path, linear: !jackets.CustomLayout);
                }
                catch (Exception ex)
                {
                    failedTextures.Add(path);
                    session.Chart.Diagnostics.Add(new(path, 0, "Jacket decode failed: " + ex.Message, true));
                }
            }
        }
        bool transparentSlot = jackets.Mode == "plaudite" && jackets.IndexAt(session.Timeline, time) == 0;
        if (jacketTexture == null && !(jackets.CustomLayout &&
            (transparentSlot || session.Images.Items.Any(item => item.Options.Mask)))) return;
        var tint = session.DistortBgEnabled ? Color.Hex((uint)Math.Clamp(session.Timeline.Get("ditortedBG_col_rgb", time), 0,
            16777215)) : Color.White;
        int frames = path == jackets.DefaultPath && jackets.Animated ? Math.Max(1, jackets.AnimatedFrames) : 1;
        int frame = frames <= 1 ? 0 : (int)Math.Floor(Math.Max(0, time) * 60) % frames;
        try
        {
            if (!jackets.CustomLayout)
            {
                canvas.Blend(SurfaceBlend.Multiply);
                jacketTexture!.Draw(canvas, new(-50, -50, 420, 268), tint, frame, frames);
                return;
            }

            // o_csm_jacket: 先在透明黑底上画曲绘及 mask，再乘到场景。不能直接乘未预乘的纹理。
            jacketSurface ??= new Target(canvas.Gpu, 320, 180);
            canvas.Begin(jacketSurface, 320, 180, 320, 180, new Color(0, 0, 0, 0));
            canvas.Blend(SurfaceBlend.Alpha with { MatchAlpha = true });
            jacketTexture?.Draw(canvas, new(0, 0, 320, 180), tint, frame, frames);
            DrawImageRange(session, time, double.NegativeInfinity, double.PositiveInfinity, mask: true);
            canvas.Begin(scene, RenderWidth, RenderHeight, 320, 180);
            // bm_dest_color/bm_zero multiplies the existing scene alpha as well.
            // The following room passes copy RGBA directly, without a second attenuation.
            canvas.Blend(SurfaceBlend.Multiply with { MatchAlpha = true });
            canvas.Quad(jacketSurface.Texture, new(0, 0, 320, 180), Color.White);
        }
        finally
        {
            canvas.Blend(SurfaceBlend.Alpha);
        }
    }

    /// <summary>
    /// 按路径取图片纹理：命中即刷新 LRU 次序；未命中时先按 128 MiB 预算淘汰最久未用的纹理再加载。
    /// 解码失败的路径记入 failedTextures 并写一条诊断，之后直接返回 null，不每帧重试。分配与释放前都要 Flush。
    /// </summary>
    Texture? ImageTexture(Session session, CustomImages.Asset asset)
    {
        string path = asset.Path;
        if (customTextures.TryGetValue(path, out var cached))
        {
            textureLru.Remove(path);
            textureLru.AddLast(path);
            return cached;
        }
        if (failedTextures.Contains(path))
        {
            return null;
        }
        canvas.Flush();
        long bytes = (long)asset.Width * asset.Height * 4;
        while (textureBytes + bytes > 128 * 1024 * 1024 && textureLru.First != null)
        {
            string oldest = textureLru.First.Value;
            var old = customTextures[oldest];
            textureBytes -= (long)old.Width * old.Height * 4;
            old.Dispose();
            customTextures.Remove(oldest);
            textureLru.RemoveFirst();
        }
        try
        {
            var tex = Texture.Load(canvas.Gpu, path);
            customTextures[path] = tex;
            textureBytes += (long)tex.Width * tex.Height * 4;
            textureLru.AddLast(path);
            return tex;
        }
        catch (Exception ex)
        {
            failedTextures.Add(path);
            session.Chart.Diagnostics.Add(new(path, 0, "Image decode failed: " + ex.Message, true));
            return null;
        }
    }

    /// <summary>
    /// 绘制 [minPriority, maxPriority) 半开区间内的图片，因此相邻两次调用的区间必须首尾相接。
    /// 每次调用都会重新绑定目标，优先级窗口同时也是目标边界；不要把多个窗口合并成一次调用。
    /// </summary>
    void DrawImages(Session session, double time, double minPriority, double maxPriority, Target? target = null)
    {
        canvas.Begin(target ?? scene, RenderWidth, RenderHeight, 320, 180);
        DrawImageRange(session, time, minPriority, maxPriority, mask: false, application: target == null && KenomaGMK.Graphics.Scene.RenderPipeline.UsesCustomSurfaceProxy(
            session.Timeline.IsCustomGimmick, session.FrameProxy));
    }

    void DrawImageRange(Session session, double time, double minPriority, double maxPriority, bool mask, bool application = false)
    {
        var range = new KenomaGMK.Graphics.Scene.LayerRange(minPriority, maxPriority);
        bool separateMask = session.Jackets.CustomLayout && !session.Timeline.LegacyParticlesAt(time);
        try
        {
            foreach (var (item, pose) in session.Images.At(session.Timeline, time))
            {
                if ((item.Options.Mask && separateMask) != mask || !range.Includes(item.DrawPriority))
                {
                    continue;
                }
                var texture = ImageTexture(session, item.Asset);
                if (texture == null)
                {
                    continue;
                }
                canvas.Blend(item.Blend with { MatchAlpha = mask || application });
                var quad = KenomaGMK.Graphics.Scene.ImageQuad.Transform(pose.Matrix);
                canvas.Polygon(texture, quad.TopLeft, quad.TopRight, quad.BottomLeft, quad.BottomRight,
                    Color.Hex(pose.Rgb).Alpha(pose.Alpha), new(pose.Frame / (float)item.Frames, 0, 1f / item.Frames, 1));
            }
        }
        finally
        {
            canvas.Blend(SurfaceBlend.Alpha);
        }
    }
}

