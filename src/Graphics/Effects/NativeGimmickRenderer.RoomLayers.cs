// 提供声明式房间背景与反向可见性遮罩源，Starcrashers 的动态对象另行绘制。

using KuroakiGimmick.Core;
using KenomaGMK.Graphics.Scene;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    Timeline? roomEventOwner;
    NativeEffectEvent[] roomSelectors = [];

    /// <summary>按 GameMaker 深度绘制原版背景层，并从当前 mod 时间轴求取可见性。副歌前景按 Step_1 每秒滚动 -60 个逻辑像素，其余原版 bg_* 层固定位置并通过 AlphaMod 交叉淡化。</summary>
    /// <param name="scene">要绘制到的场景目标。</param>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    /// <param name="minimumDepth">要绘制的深度下界。</param>
    /// <param name="maximumDepth">要绘制的深度上界。</param>
    public void DrawRoomLayers(Target scene, Session session, double time, int minimumDepth = int.MinValue, int maximumDepth = int.MaxValue)
    {
        Prepare(session);
        if (current?.Data is not { } definition || definition.RoomLayers.Count == 0) return;
        canvas.Begin(scene, scene.Texture.Width, scene.Texture.Height, 320, 180);
        if (!ReferenceEquals(roomEventOwner, session.Timeline))
        {
            var names = definition.RoomLayers.Select(layer => layer.FrameSelectionEvent).OfType<string>().ToHashSet();
            roomSelectors = names.Count == 0 ? [] : session.Timeline.Callbacks.Where(cb => names.Contains(cb.Name))
                .Select(cb => new NativeEffectEvent(cb.Name, cb.Time * 1000, 0, 0, cb.Value, 1, cb.SourceOrder)).ToArray();
            roomEventOwner = session.Timeline;
        }
        foreach (var layer in GimmickStageEmitter.RoomLayersInRange(definition, minimumDepth, maximumDepth))
        {
            foreach (var drawing in layer.Drawings) Draw(session, drawing, time, time, -1);
            int count = layer.Sprite != null && current.Sprites.TryGetValue(layer.Sprite, out var original) ? original.Frames.Count : 0;
            var sampled = GimmickStageEmitter.EvaluateRoomLayer(definition, layer, roomSelectors, time * 1000,
                name => session.Timeline.Get(name, time), scalar => session.Timeline.EvaluateScalar(scalar, time),
                mod => GimmickRoomLayerTimeline.IntegratedFrames(session.Timeline, mod, time), count, evaluateHiddenEffect: false);
            var sink = new RoomSink(this, scene, session, time, layer.Effect);
            RoomLayerRenderer.Draw(sampled, ref sink);
        }
        canvas.Flush();
    }

    // 图层分类、纯色填充范围与滤镜回退由 KenomaGMK 决定；这里只负责纹理与 GPU 目标。
    readonly struct RoomSink(NativeGimmickRenderer renderer, Target scene, Session session, double time,
        GimmickShaderMode? mode) : IRoomLayerSink
    {
        public void Fill(Rect rect, uint colorBgr, float alpha) =>
            renderer.canvas.Fill(rect, Color.GameMaker(colorBgr).Alpha(alpha));

        public void Filter(NativeShaderPass pass)
        {
            var canvas = renderer.canvas;
            canvas.Flush();
            if (mode != null && renderer.ApplyShader(renderer.filtered, scene.Texture, session, time, mode, evaluated: pass))
                canvas.Pass(scene, renderer.filtered.Texture, canvas.Basic);
            canvas.Begin(scene, scene.Texture.Width, scene.Texture.Height, 320, 180);
        }

        public void Sprite(NativeRoomLayerFrame layer, string sprite) =>
            renderer.DrawRoomSprite(layer, sprite, scene, session, time);

        public bool IsolatedSprite(NativeRoomLayerFrame layer, string sprite, NativeShaderPass pass) =>
            mode != null && renderer.DrawRoomSprite(layer, sprite, scene, session, time, mode, pass);
    }

    bool DrawRoomSprite(NativeRoomLayerFrame layer, string sprite, Target scene, Session session, double time,
        GimmickShaderMode? mode = null, NativeShaderPass? pass = null)
    {
        if (current == null || !current.Sprites.TryGetValue(sprite, out var spec) || Image(sprite, layer.Frame) is not { } img) return false;
        void DrawTiles(Color color)
        {
            foreach (var tile in RoomLayerGeometry.Tiles(layer, spec.Width, spec.Height))
                canvas.Quad(img, tile, color);
        }
        if (mode == null)
        {
            DrawTiles(Color.GameMaker(layer.ColorBgr).Alpha(layer.Alpha));
            return true;
        }
        canvas.Flush();
        bool drawn = attachments.ExecuteLayer(RenderPipeline.Attachment.IsolatedLayer, scene,
            source =>
            {
                canvas.Begin(source, source.Texture.Width, source.Texture.Height, 320, 180, new(0, 0, 0, 0));
                DrawTiles(Color.GameMaker(layer.ColorBgr));
                canvas.Flush();
            },
            (destination, sample) =>
            {
                canvas.Begin(destination, destination.Texture.Width, destination.Texture.Height, 320, 180);
                canvas.Quad(sample.Texture, new(0, 0, 320, 180), Color.White.Alpha(layer.Alpha), shader: roomLayerComposite);
                canvas.Flush();
            },
            (Target source, Target output, out Target sample) =>
            {
                sample = output;
                return ApplyShader(output, source.Texture, session, time, mode, preserveAlpha: true, evaluated: pass);
            });
        if (!drawn) canvas.Begin(scene, scene.Texture.Width, scene.Texture.Height, 320, 180);
        return drawn;
    }

    /// <summary>使用对象定义的遮罩绘制项更新场景遮罩。</summary>
    /// <param name="scene">要绘制到的场景目标。</param>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void DrawMask(Target scene, Session session, double time)
    {
        Prepare(session);
        if (current?.Data is not { } definition || definition.MaskLayers.Count == 0) return;
        canvas.Begin(mask, mask.Texture.Width, mask.Texture.Height, 320, 180, new(0, 0, 0));
        foreach (var drawing in definition.MaskLayers)
            Draw(session, drawing, time, time, -1);
        DrawMaskedStarFieldMaskObjects(session, time);
        canvas.Flush();
        canvas.Begin(scene, scene.Texture.Width, scene.Texture.Height, 320, 180);
        // GameMaker: gpu_set_blendmode_ext(bm_dest_color, bm_zero); draw_surface(mask,0,0).
        canvas.Blend(BlendFactor.DestinationColor, BlendFactor.Zero);
        canvas.Quad(mask.Texture, new(0, 0, 320, 180), Color.White);
        canvas.Blend(BlendFactor.SourceAlpha, BlendFactor.InverseSourceAlpha);
        canvas.Flush();
    }
}
