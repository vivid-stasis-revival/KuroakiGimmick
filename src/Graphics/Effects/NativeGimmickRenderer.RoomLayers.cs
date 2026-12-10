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
        var priorities = KenomaGMK.Graphics.Scene.LayerRange.FromDescendingDepth(minimumDepth, maximumDepth);
        foreach (var layer in definition.RoomLayers.Where(l => priorities.Includes(-(double)l.Depth)).OrderByDescending(l => l.Depth))
        {
            foreach (var drawing in layer.Drawings) Draw(session, drawing, time, time, -1);
            if (layer.Drawings.Count > 0 && layer.Sprite == null) continue;
            int count = layer.Sprite != null && current.Sprites.TryGetValue(layer.Sprite, out var original) ? original.Frames.Count : 0;
            var sampled = GimmickStageEmitter.EvaluateRoomLayer(definition, layer, roomSelectors, time * 1000,
                name => session.Timeline.Get(name, time), scalar => session.Timeline.EvaluateScalar(scalar, time),
                mod => GimmickRoomLayerTimeline.IntegratedFrames(session.Timeline, mod, time), count, evaluateHiddenEffect: false);
            if (sampled == null || sampled.Alpha <= 0) continue;
            double alpha = sampled.Alpha;
            if (layer.FilterOnly)
            {
                canvas.Flush();
                if (layer.Effect is { } fullLayer && ApplyShader(filtered, scene.Texture, session, time, fullLayer, evaluated: sampled.Effect))
                    canvas.Pass(scene, filtered.Texture, canvas.Basic);
                canvas.Begin(scene, scene.Texture.Width, scene.Texture.Height, 320, 180);
                continue;
            }
            var tint = Color.GameMaker(layer.ColorBgr).Alpha(alpha);
            if (sampled.Sprite is not { Length: > 0 } selectedSprite)
            {
                // 房间色值按 GameMaker 的 BGR 顺序打包。
                canvas.Fill(new(0, 0, 320, 180), tint);
                continue;
            }
            if (!current.Sprites.TryGetValue(selectedSprite, out var spec) || Image(selectedSprite, sampled.Frame) is not { } img) continue;
            void DrawTiles(Color color)
            {
                foreach (var tile in RoomLayerGeometry.Tiles(sampled,spec.Width,spec.Height))
                    canvas.Quad(img,tile,color);
            }
            if (layer.Effect is not { } effect) { DrawTiles(tint); continue; }
            canvas.Flush();
            bool drawn = attachments.ExecuteLayer(RenderPipeline.Attachment.IsolatedLayer,scene,
                source =>
                {
                    canvas.Begin(source,source.Texture.Width,source.Texture.Height,320,180,new(0,0,0,0));
                    DrawTiles(Color.GameMaker(layer.ColorBgr));
                    canvas.Flush();
                },
                (destination,sample) =>
                {
                    canvas.Begin(destination,destination.Texture.Width,destination.Texture.Height,320,180);
                    canvas.Quad(sample.Texture,new(0,0,320,180),Color.White.Alpha(alpha),shader:roomLayerComposite);
                    canvas.Flush();
                },
                (Target source,Target output,out Target sample) =>
                {
                    sample=output;
                    return ApplyShader(output,source.Texture,session,time,effect,preserveAlpha:true,evaluated:sampled.Effect);
                });
            if (!drawn) canvas.Begin(scene,scene.Texture.Width,scene.Texture.Height,320,180);
        }
        canvas.Flush();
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
