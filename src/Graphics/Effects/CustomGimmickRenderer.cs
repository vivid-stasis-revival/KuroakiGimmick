// 为自定义演出加载精灵并绘制星体、侧条和 DF 等效果。

using KuroakiGimmick.Core;
using System.Numerics;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Behaviors;

namespace KuroakiGimmick.Graphics;

/// <summary>Custom 对象的 star / cover / DF / sides 精灵。纹理按精灵名缓存，失败的名字只报一次诊断，不每帧重试。</summary>
public sealed partial class CustomGimmickRenderer : IDisposable
{
    readonly Canvas canvas;
    readonly Dictionary<string, Texture> textures = [];
    readonly HashSet<string> failed = [];
    /// <summary>为自定义对象建立使用指定画布的精灵渲染器。</summary>
    /// <param name="canvas">提交绘制命令的画布。</param>
    public CustomGimmickRenderer(Canvas canvas, KenomaGMK.SDL3.FrameTargets<Target> attachments)
    {
        this.canvas = canvas;
        this.attachments = attachments;
        fireworkCutout = new(canvas.Gpu, Canvas.VertexSource, FireworkCutoutSource);
        fireworkCutout.Prewarm((BlendFactor.InverseDestinationColor, BlendFactor.InverseSourceColor));
        fireworkComposite = new(canvas.Gpu, Canvas.VertexSource, FireworkCompositeSource);
    }
    /// <summary>按精灵名取纹理；路径必须落在 CustomGimmicks 目录内且通过预算检查，分配前先 Flush。失败写入诊断并记名，后续直接返回 null。</summary>
    Texture? Image(Session session, string name)
    {
        // 原版对象有各自的导出精灵要求，缺失资源时不能静默改用旧版 CustomGimmicks 图片。
        string key = name;
        string? nativeFile = null;
        bool native = session.Chart.ObjectName != "obj_custom_gimmick";
        if (native)
        {
            int separator = name.LastIndexOf('_');
            string spriteName = separator < 0 ? name : name[..separator];
            if (!session.NativeGimmick.Sprites.TryGetValue(spriteName, out var sprite) || sprite.Frames.Count == 0) return null;
            int frame = separator >= 0 && int.TryParse(name[(separator + 1)..], out int parsed) ? parsed : 0;
            nativeFile = sprite.Frames[((frame % sprite.Frames.Count) + sprite.Frames.Count) % sprite.Frames.Count];
            key = nativeFile;
        }
        if (textures.TryGetValue(key, out var texture)) return texture;
        if (failed.Contains(key)) return null;
        try
        {
            string root = Path.Combine(Paths.Assets, "CustomGimmicks");
            string relative = name + ".png";
            if (nativeFile == null && name.StartsWith("sp_sc_firework_", StringComparison.Ordinal)
                && !File.Exists(Path.Combine(root, relative)))
            {
                int separator = name.LastIndexOf('_');
                if (int.TryParse(name[(separator + 1)..], out int frame))
                {
                    root = Path.Combine(Paths.Assets, "Gimmicks", "obj_starcrashers_gimmick", "sprites");
                    relative = name[..separator] + "/" + frame.ToString("D4") + ".png";
                }
            }
            string file = nativeFile ?? ResourcePaths.ContainedFile(root, relative);
            HostAssets.ImageBudget().Check(file);
            canvas.Flush();
            texture = Texture.Load(canvas.Gpu, file);
            textures.Add(key, texture);
            return texture;
        }
        catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
        {
            failed.Add(key);
            session.Chart.Diagnostics.Add(new("custom-gimmick/" + name, 0, ex.Message, true));
            return null;
        }
    }
    readonly List<NativeSpriteCommand> sprites = [];
    readonly List<NativeRectCommand> rectangles = [];
    readonly List<SceneStageCommand> ordered = [];
    static readonly IReadOnlyDictionary<string,double> noGlobals = new Dictionary<string,double>();

    void ClearCommands() { sprites.Clear(); rectangles.Clear(); }

    void DrawSprite(Session session, NativeSpriteCommand cmd)
    {
        if (Image(session, cmd.Sprite + "_" + cmd.Frame) is not { } image) return;
        if (cmd.Sprite == "sp_static" && cmd.Stage == GimmickStages.Cover &&
            session.Timeline.IsCustomGimmick && image.PointSampled && image.Width == 64 && image.Height == 64 &&
            canvas.PixelScaleX == 1 && canvas.PixelScaleY == 1)
        {
            // 6222 sp_static: 64x64 -> 160x90. Every fifth column falls exactly on
            // a texel boundary. The atlas resolves those ties right through x=92,
            // left from x=97; rows 22 and 67 round up in the top tiles, down below.
            // Narrow the UV interval towards 60% of the tile, by far less than the
            // nearest non-tie distance (1/45 texel). No other samples move texels.
            const float inset = 1f / (64 * 64);
            var uv = new Rect(.6f * inset, cmd.Position.Y == 0 ? inset : -inset, 1 - inset, 1);
            canvas.Quad(image, new(cmd.Position.X, cmd.Position.Y, 160, 90), Color.White.Alpha(cmd.Alpha), uv);
            return;
        }
        if (cmd.Clip is { } clip)
        {
            // Grid commands clip the original full-screen quad and its UVs before rasterization.
            canvas.Quad(image, new(clip.X, clip.Y, clip.Z, clip.W), Color.GameMaker(cmd.ColorBgr).Alpha(cmd.Alpha),
                new(clip.X / 320, clip.Y / 180, clip.Z / 320, clip.W / 180));
            return;
        }
        (Vector2 extent, Vector2 origin) = cmd.Sprite switch
        {
            "sp_df_sideline" => (new Vector2(1,180), Vector2.Zero),
            "sp_sk_star" => (new(14,14), new(7,7)),
            "sp_sg_endblip" => (new(32,54), new(16,27)),
            "sp_sidebar3" or "sp_sidebar4" or "sp_lorelei_sidething" => (new(120,180), new(60,90)),
            "sp_ast_particle" => (new(34,34),new(17,17)),
            "sp_particle" => (new(32,32),new(16,16)),
            "sp_static" => (new(64,64),Vector2.Zero),
            _ => (new(image.Width,image.Height), Vector2.Zero)
        };
        if (session.Chart.ObjectName != "obj_custom_gimmick" && session.NativeGimmick.Sprites.TryGetValue(cmd.Sprite, out var spec))
        {
            extent = new(spec.Width, spec.Height);
            origin = new(spec.OriginX, spec.OriginY);
        }
        canvas.SceneSprite(cmd,image,extent,origin);
    }

    void DrawStage(Session session, double time, string stage)
    {
        if (sprites.Count == 0 && rectangles.Count == 0) return;
        var frame = new SceneFrame(time*1000,session.Timeline.Bpm.Beat(time),false,false,[],noGlobals,sprites,[]) { Rectangles=rectangles };
        frame.ExecuteStage(stage, ordered, new Canvas.StageSink<(CustomGimmickRenderer Renderer,Session Session)>(
            canvas,(this,session),static (ctx,cmd) => ctx.Renderer.DrawSprite(ctx.Session,cmd)));
    }

    public void DrawStars(Session session, double time, bool mask)
    {
        ClearCommands();
        int order = 0;
        NativeBehaviorEmitter.EmitCustomStars(session.Stars.At(time, mask), sprites, ref order);
        foreach (var cmd in sprites) DrawSprite(session, cmd);
    }

    public void DrawCovers(Session session, double time)
    {
        if (session.Chart.ObjectName != "obj_custom_gimmick") return;
        ClearCommands();
        int order = 0;
        CustomGimmickEmitter.AppendCovers(session.Timeline.Bpm.Beat(time), name => session.Timeline.Get(name,time),
            sprites, rectangles, ref order);
        DrawStage(session,time,GimmickStages.Cover);
    }
    /// <inheritdoc/>
    public void Dispose()
    {
        fireworkCutout.Dispose();
        fireworkComposite.Dispose();
        foreach (var texture in textures.Values) texture.Dispose();
        textures.Clear();
    }

    /// <summary>InitMisc 回调忽略传入值，由仍存活的最近一次闪烁绘制不透明的 GUI 黑色覆盖层。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void DrawEndBlip(Session session, double time)
    {
        if (session.Chart.ObjectName != "obj_custom_gimmick") return;
        ClearCommands();
        int order = 0;
        NativeBehaviorEmitter.EmitEndBlip(CustomGimmickEmitter.EndBlipBirth(session.Timeline.Callbacks,time),
            time, sprites, rectangles, ref order);
        DrawStage(session,time,GimmickStages.Gui);
    }

    /// <summary>Lorelei 实例只画自身侧条，不产生 Apocalypse 的拖尾；xscale 的符号决定镜像。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void DrawLoreleiSides(Session session, double time)
    {
        if (session.Chart.ObjectName != "obj_custom_gimmick" && !session.NativeGimmick.HasBehavior("grid-sides")) return;
        string sprite = session.NativeGimmick.Behavior("grid-sides")?.Text("sides", "sp_lorelei_sidething") ?? "sp_lorelei_sidething";
        ClearCommands();
        int order = 0;
        var callbacks = session.Timeline.Callbacks;
        for (int i = SortedSearch.LowerBound(callbacks,time - LoreleiSides.Lifetime,e => e.Time);
            i < callbacks.Count && callbacks[i].Time <= time; i++)
        {
            var cb = callbacks[i];
            if (session.NativeGimmick.Data?.Callbacks.ContainsKey(cb.Name) != true)
                NativeBehaviorEmitter.EmitLoreleiSide(sprite,cb.Name,time-cb.Time,sprites,ref order);
        }
        foreach (var cmd in sprites) DrawSprite(session,cmd);
    }

    /// <summary>DF 装饰：两条侧线、白底和可裁剪的网格。网格按 df_grid_top/bottom 同时裁几何与 UV，拉伸贴图不等价。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void DrawDf(Session session, double time)
    {
        var behavior = session.NativeGimmick.Behavior("grid-sides");
        if (behavior == null && !session.DfEnabled) return;
        ClearCommands();
        int order = 0;
        NativeBehaviorEmitter.EmitGridBase(behavior == null ? null : session.NativeGimmick.Data, behavior,
            name => session.Timeline.Get(name,time), behavior == null, sprites, rectangles, ref order);
        DrawStage(session,time,GimmickStages.BeforeRails);
        if (behavior != null) DrawDfFlashes(session,time);
    }
    /// <summary>绘制 DF 效果的闪光覆盖层。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void DrawDfFlashes(Session session, double time)
    {
        if (session.Chart.ObjectName == "obj_custom_gimmick" && !session.DfEnabled) return;
        ClearCommands();
        int order = 0;
        var callbacks = session.Timeline.Callbacks;
        for (int i=SortedSearch.LowerBound(callbacks,time-.75,e=>e.Time); i<callbacks.Count && callbacks[i].Time<=time; i++)
            if (callbacks[i].Name=="df_sideline2")
                NativeBehaviorEmitter.EmitGridFlash(session.NativeGimmick.Data?.Sprites,time-callbacks[i].Time,sprites,ref order);
        foreach (var cmd in sprites) DrawSprite(session,cmd);
    }
    /// <summary>
    /// 侧边展开演出。Unravel/Astellion 侧条寿命 .3875 秒，Apocalypse 侧条寿命 1/3 秒。
    /// 拖尾粒子每 .0067 秒出生、存活 .6 秒；时间轴给回调留 1 秒，包含侧条消失后的粒子。
    /// 位置与色相全部来自 Timeline.Hash(seed)，同一 e.Index 每次重放结果相同，不使用运行时随机数。
    /// </summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void DrawSides(Session session, double time)
    {
        bool custom = session.Chart.ObjectName == "obj_custom_gimmick";
        ClearCommands();
        GimmickStageEmitter.AppendSideCallbacks(session.NativeGimmick.Data,custom,session.Timeline.Callbacks,time,sprites);
        foreach (var cmd in sprites) DrawSprite(session,cmd);
    }
}
