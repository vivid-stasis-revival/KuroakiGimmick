using KenomaGMK.Runtime.Notes;
using KenomaGMK.Graphics.Notes;
// 将音符类型和轨道映射到皮肤帧，并绘制音符及长条。

using System.Numerics;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

/// <summary>
/// 把皮肤布局转换为音符绘制。chip、hold 与 bumper 使用各自的源帧契约；不把整张源帧错误缩放成裁切前的尺寸。
/// </summary>
// 由 manifest 驱动的音符皮肤。旧的高分辨率 vsnotes 包、紧凑的 UTMT 运行期 dump，
// 以及精确分轨的 v2 原始源 dump，在提交 GPU 之前都会归一到同一套
// GameMaker 局部坐标的绘制矩形。
public sealed partial class NoteSkin : IDisposable
{
    readonly Canvas canvas;
    Dictionary<string, Texture> textures = new(StringComparer.Ordinal);
    NoteSkinProfile profile = null!;
    Dictionary<string, Rect> atlasRegions = new(StringComparer.Ordinal);
    sealed record SkinFrame(NoteSkinFrame Frame, Texture Texture, Rect Uv);
    NoteArtwork artwork = null!;
    readonly Dictionary<NoteSkinFrame, SkinFrame> skinFrames = [];
    float cachedRotation = float.NaN, cosine = 1, sine;
    /// <summary>当前皮肤包的格式和可选皮肤说明。</summary>
    public string Description => profile.Description;
    /// <summary>加载当前皮肤包时收集的诊断提示。</summary>
    public IReadOnlyList<string> Warnings => profile.Warnings;
    /// <summary>根据皮肤名查找用于选择资源的索引。</summary>
    /// <param name="name">皮肤名称。</param>
    /// <returns>匹配的皮肤索引，未知名称返回 0。</returns>
    public int Index(string name) =>
        NoteFrameEvaluator.ResolveSkinIndex(name, 0, profile.SkinNames, Legacy200Assets.Available);

    internal IReadOnlyList<string> SkinNames => profile.SkinNames;

    /// <summary>加载画布绘制音符与长条所用的皮肤资源。</summary>
    /// <param name="canvas">提交绘制命令的画布。</param>
    public NoteSkin(Canvas canvas)
    {
        this.canvas = canvas;
        Reload();
    }

    /// <summary>
    /// 事务式重载：新皮肤损坏或不完整时，当前能用的皮肤原封不动继续存活，
    /// 只释放这次半途加载出来的纹理并把异常抛给调用方。纹理尺寸要与 manifest 声明一致，
    /// 不一致同样视为失败 —— 尺寸对不上意味着 UV 契约已经失效，硬画出来只会是错位的图。
    /// 由 Viewer 的 R 键调用，因此可以把新 dump 拷进 Assets 后不重启程序直接生效。
    /// </summary>
    public void Reload()
    {
        NoteSkinProfile next = NoteSkinProfile.Load(Paths.Assets);
        var (loaded, regions) = NoteTextureAtlas.Load(canvas.Gpu, next);
        // 全部加载成功之后才整体换掉字段，最后再释放旧纹理。顺序反过来会在加载失败时
        // 留下一个既没有旧皮肤也没有新皮肤的对象。
        DisposeGreenleftSources();
        DisposeLegacyFrames();
        var old = textures;
        canvas.Flush();
        textures = loaded;
        atlasRegions = regions;
        profile = next;
        artwork = new(next);
        skinFrames.Clear();
        foreach (var frame in next.Frames)
            skinFrames[frame] = new(frame, loaded[frame.File], OriginalFrameUv(frame));
        foreach (var texture in old.Values.Distinct())
        {
            texture.Dispose();
        }
        if (profile.Warnings.Count > 0)
        {
            Console.Error.WriteLine("Note skin: " + String.Join(" | ", profile.Warnings));
        }
        Console.Error.WriteLine("Note skin: " + profile.Description + " @ " + profile.Root);
    }

    /// <summary>
    /// 音符中心在 320×180 逻辑空间的 x。bumper 的原点比 chip 靠右 11 像素，因为它的包围盒是以
    /// 相邻两条 chip 轨的中缝为中心的。轨道绘制、命中特效与编辑器时间轴共用这一个式子。
    /// </summary>
    /// <param name="type">来源音符类型编号。</param>
    /// <param name="lane">音符的轨道编号。</param>
    /// <returns>该轨道在 320×180 画布中的逻辑横坐标。</returns>
    public static float LaneX(int type, int lane) => KenomaGMK.Graphics.Notes.NoteGeometry.LaneX(type, lane);

    /// <summary>
    /// 音符在 320×180 逻辑空间里占据的横向区间，直接由皮肤自己的帧矩形算出，不另立一套尺寸表。
    /// type/lane 超出该类音符的合法范围时返回 null —— 谱面是外部数据，这里不替它猜。
    ///
    /// 注意这是精灵整帧的范围：bumper 的帧两端还各带一个 L / M / R 字母标记，比它压住的轨道宽。
    /// 要"盖住哪几条轨"请用 <see cref="Lanes"/>，别拿这个去和轨道求交。
    /// </summary>
    /// <param name="type">来源音符类型编号。</param>
    /// <param name="lane">音符的轨道编号。</param>
    /// <returns>音符左右边界，无法映射时为 null。</returns>
    public (float Left, float Right)? Span(int type, int lane)
    {
        var frame = artwork.SpanFrame(type, lane);
        if (frame == null)
        {
            return null;
        }
        float x = LaneX(type, lane);
        return (x + frame.LocalX, x + frame.LocalX + frame.Width);
    }

    /// <summary>
    /// 音符盖住哪几条 chip 轨（闭区间行号 0-3）。chip 系只占自己那条；bumper 系压在相邻两条 chip 轨的
    /// 中缝上，盖的就是这两条 —— L 盖 0-1、M 盖 1-2、R 盖 2-3，三种一样宽。
    /// 编辑器时间轴用它把只读音符按真实宽窄画出来。
    ///
    /// 这里不拿 <see cref="Span"/> 去和 chip 轨求交：bumper 的帧两端各带一个字母标记，包围盒比实体宽得多。
    /// sp_note_bumper_normal 的 M 帧就是字面意义上的 "M ==== M"：107px 宽的帧里，两端各 5px 是 M 字母，
    /// 中间那条 45px 才是音符本体，和没有字母的 sp_note_bumper_mine_normal 一样宽（L / R 帧同理，
    /// 45px 本体 + 一侧的 L / R 字母）。按包围盒求交会把 M 判成横跨 0-3，比它实际盖的多一倍。
    /// </summary>
    /// <param name="type">来源音符类型编号。</param>
    /// <param name="lane">音符的轨道编号。</param>
    /// <returns>覆盖的首尾轨道，无法映射时为 null。</returns>
    public (int First, int Last)? Lanes(int type, int lane) => Span(type, lane) == null
        ? null
        : KenomaGMK.Graphics.Notes.NoteGeometry.CoveredLanes(type, lane);

    /// <summary>
    /// type 取值沿用原版：0=chip，1=bumper，6=chip mine，7=bumper mine，8=judge bumper；
    /// 其余取值不画，不要顺手补 default 分支去猜。rotation 单位为度。
    /// skin 是 changeskin 选中的皮肤下标，取不到帧就是这套皮肤不画这类音符（例如 stopmotion 没有地雷）。
    /// </summary>
    /// <param name="type">来源音符类型编号。</param>
    /// <param name="lane">音符的轨道编号。</param>
    /// <param name="x">逻辑横坐标。</param>
    /// <param name="y">逻辑纵坐标。</param>
    /// <param name="alpha">绘制不透明度。</param>
    /// <param name="rotation">旋转角度。</param>
    /// <param name="skin">皮肤在 changeskin 表中的索引。</param>
    public void Note(int type, int lane, float x, float y, double alpha, float rotation, int skin = 0)
    {
        Render(new(type, lane, x, y, y, alpha, rotation, false, false), skin);
    }

    /// <summary>
    /// 长条的三段（头、尾、body）都按原版锚点规则摆放，坐标是 320×180 逻辑空间的像素。
    /// pressed 表示已经按住：此时只画剩余的尾帽，两个锚点都截到 140，body 一直延伸到判定线 144。
    /// body 还会裁到可见区间 [-8, 188] 并按比例取 UV 子区间，不是整条拉伸。
    /// 头和尾分别取自皮肤的 hold_head / hold_end：正常皮肤两者都是 chip 帧，
    /// stopmotion 和 stargazers 才有各自独立的首尾精灵。
    /// </summary>
    /// <param name="lane">音符的轨道编号。</param>
    /// <param name="x">逻辑横坐标。</param>
    /// <param name="startY">长条起点的逻辑纵坐标。</param>
    /// <param name="endY">长条终点的逻辑纵坐标。</param>
    /// <param name="alpha">绘制不透明度。</param>
    /// <param name="pressed">是否绘制按下状态。</param>
    /// <param name="skin">皮肤在 changeskin 表中的索引。</param>
    public void Hold(int lane, float x, float startY, float endY, double alpha, bool pressed = false, int skin = 0)
    {
        Render(new(2, lane, x, startY, endY, alpha, 0, true, pressed), skin);
    }

    internal void Render(in NoteDrawCommand command, int skin)
    {
        var sink = new ArtSink(this);
        artwork.Draw(command, skin, greenleftActive, greenleftDirect, legacyHoldOverlay, canvas.PixelScaleY, ref sink);
    }

    SkinFrame? ResolveArt(NoteArtFrame frame)
    {
        if (frame.PartialSlot >= 0) return greenleftFrames[frame.PartialSlot];
        if (frame.LegacySlot >= 0) return (legacyFrames ??= LoadLegacyFrames())[frame.LegacySlot];
        return frame.Base is { } basis ? skinFrames[basis] : null;
    }

    readonly struct ArtSink(NoteSkin owner) : INoteArtSink
    {
        public void Fill(Rect rect, Color color) => owner.canvas.Fill(rect, color);
        public void Sprite(NoteArtFrame frame, float x, float y, double alpha, float angle) =>
            owner.Draw(owner.ResolveArt(frame), x, y, alpha, angle);

        public void Strip(NoteArtFrame frame, float x, float y, float height, float uvTop, float uvHeight, double alpha)
        {
            if (owner.ResolveArt(frame) is not { } body) return;
            var uv = owner.RelativeUv(body, 0, uvTop, 1, uvHeight);
            owner.canvas.NoteSprite(body.Texture, x + body.Frame.LocalX, y,
                new(0, 0, body.Frame.Width, height), Color.White.Alpha(alpha), uv);
        }
    }

    void Draw(SkinFrame? draw, float x, float y, double alpha, float rotation)
    {
        if (draw == null || alpha <= 0)
        {
            return;
        }
        var frame = draw.Frame;
        // LocalX/Y 已经包含 GameMaker 的 TargetX/Y 和精灵原点，不要再加一遍。紧凑 v1 用的是
        // 完整的带留白帧；原始源 v2 可能只取图集里的一块子矩形，再放回原始包围盒内的位置。
        if (canvas.NoteInstances == null)
        {
            var transform = Matrix3x2.CreateRotation(-rotation * MathF.PI / 180) * Matrix3x2.CreateTranslation(x, y);
            canvas.Polygon(draw.Texture, Vector2.Transform(new(frame.LocalX, frame.LocalY), transform),
                Vector2.Transform(new(frame.LocalX + frame.Width, frame.LocalY), transform),
                Vector2.Transform(new(frame.LocalX, frame.LocalY + frame.Height), transform),
                Vector2.Transform(new(frame.LocalX + frame.Width, frame.LocalY + frame.Height), transform), Color.White.Alpha(alpha), draw.Uv);
            return;
        }
        if (rotation != cachedRotation)
        {
            cachedRotation = rotation;
            (sine, cosine) = MathF.SinCos(-rotation * MathF.PI / 180);
        }
        canvas.NoteSprite(draw.Texture, x, y, new(frame.LocalX, frame.LocalY, frame.Width, frame.Height),
            Color.White.Alpha(alpha), draw.Uv, cosine, sine);
    }

    Rect OriginalFrameUv(NoteSkinFrame frame)
    {
        var r = atlasRegions[frame.File];
        return new(r.X + frame.UvX * r.W, r.Y + frame.UvY * r.H, frame.UvW * r.W, frame.UvH * r.H);
    }
    Rect RelativeUv(SkinFrame frame, float x, float y, float w, float h)
    {
        var uv = frame.Uv;
        return new(uv.X + uv.W * x, uv.Y + uv.H * y, uv.W * w, uv.H * h);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        DisposeGreenleftSources();
        DisposeLegacyFrames();
        foreach (var texture in textures.Values.Distinct())
        {
            texture.Dispose();
        }
        textures.Clear();
    }
}
