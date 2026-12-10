// 重建 obj_starcrashers_mask.Draw_0 与 behindmask_instances 的动态部分，依赖 Starcrashers_KG_RuntimePatch 的通用遮罩与房间层支持。此处只画存活的 o_sc_* 实例，静态 MaskLayers 由房间层绘制。

using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Behaviors;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    private Session? starcrashOwner;
    private MaskedStarFieldState? starcrashData;
    private Target? starcrashCheckerTarget;
    private int starcrashCheckerRevision = -1;

    private MaskedStarFieldState? Starcrashers(Session session)
    {
        if (!session.NativeGimmick.HasBehavior("masked-starfield") || current?.Data == null)
            return null;
        if (ReferenceEquals(starcrashOwner, session)) return starcrashData;
        starcrashOwner = session;
        starcrashCheckerRevision = -1;
        // 每个 Session 只烘焙一次，编辑器跳转和视频导出共用同一时间轴。
        starcrashData = new MaskedStarFieldState(session.Timeline, session.Chart, session.Duration);
        return starcrashData;
    }

    /// <summary>在原版房间背景之后、静态与动态遮罩相乘之前绘制。</summary>
    /// <param name="scene">要绘制到的场景目标。</param>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void DrawMaskedStarFieldBehindMask(Target scene, Session session, double time)
    {
        // 即使预览以 120 或 144 Hz 渲染，GameMaker 的 Step 仍按 60 Hz 更新。
        time = Math.Floor(Math.Max(0, time) * 60 + 1e-8) / 60.0;
        Prepare(session);
        var data = Starcrashers(session);
        if (data == null) return;
        var checker = data.CheckerAt(time);
        if (checker != null && session.Timeline.Get("lasthours_checker_alpha", time) > 0)
        {
            starcrashCheckerTarget ??= new Target(canvas.Gpu, 40, 22);
            if (starcrashCheckerRevision != checker.Revision)
            {
                canvas.Begin(starcrashCheckerTarget, 40, 22, 40, 22, new(0, 0, 0, 0));
                for (int y = 0; y < 22; y++)
                    for (int x = 0; x < 40; x++)
                        if (checker.Pixels[x + y * 40])
                            canvas.Fill(new(x, y, 1, 1), Color.Hex(0xFF0000));
                canvas.Flush();
                starcrashCheckerRevision = checker.Revision;
            }
            canvas.Begin(scene, scene.Texture.Width, scene.Texture.Height, 320, 180);
            canvas.Quad(starcrashCheckerTarget.Texture, new(0, 0, 320, 176),
                Color.Hex(0xFF0000).Alpha(session.Timeline.Get("lasthours_checker_alpha", time)));
        }
        canvas.Begin(scene, scene.Texture.Width, scene.Texture.Height, 320, 180);
        int nowTick = Math.Max(0, (int)Math.Floor(time * 60 + 1e-8));
        int firstRect = MaskedStarFieldState.FirstBornAtOrAfter(data.CenterRects, nowTick - 60, static r => r.Birth);
        for (int i = firstRect; i < data.CenterRects.Count; i++)
        {
            var rect = data.CenterRects[i];
            if (rect.Birth > nowTick) break;
            double age = time - rect.Birth / 60.0;
            if (age < 0 || age >= 1) continue;
            string name = rect.Red ? "sp_sc_centerrect_red" : "sp_sc_centerrect_black";
            if (current!.Sprites.TryGetValue(name, out var spec))
            {
                double eased = MaskedStarFieldState.OutExpo(age);
                double width = 161 * eased, height = 91 * eased;
                // Create_0 将 line 从 4 降到 0，按 round(line+1) 选帧，最终销毁实例。
                int frame = Math.Clamp((int)Math.Round(1 + 4 * (1 - eased), MidpointRounding.ToEven), 0, spec.Frames.Count - 1);
                if (Image(name, frame) is { } image)
                    canvas.Quad(image, new((float)(160 - width), (float)(90 - height),
                        (float)(width * 2), (float)(height * 2)), Color.White);
            }
        }
        canvas.Flush();
    }

    readonly List<NativeLineCommand> maskLines = [];
    readonly List<SceneStageCommand> orderedMask = [];
    static readonly IReadOnlyDictionary<string, double> noMaskGlobals = new Dictionary<string, double>();

    /// <summary>两个阶段写入同一 mask；普通星与斩线完成后才反色绘制火箭、碎片。</summary>
    private void DrawMaskedStarFieldMaskObjects(Session session, double time)
    {
        if (Starcrashers(session) is not { } state) return;
        behaviorSprites.Clear();
        maskLines.Clear();
        NativeOfflineBehaviorEmitter.EmitMaskedStarFieldMaskObjects(state, time, behaviorSprites, maskLines);
        var frame = new SceneFrame(time * 1000, session.Timeline.Bpm.Beat(time), false, false, [],
            noMaskGlobals, behaviorSprites, []) { Lines = maskLines };
        void Draw(string stage)
        {
            frame.CollectStageCommands(stage, orderedMask);
            foreach (var cmd in orderedMask)
            {
                if (cmd.Sprite is { } sprite) DrawBehaviorSprite(sprite);
                else if (cmd.Line is { } line)
                    canvas.Line(line.Start.X, line.Start.Y, line.End.X, line.End.Y, line.Width, Color.GameMaker(line.ColorBgr).Alpha(line.Alpha));
            }
        }
        Draw(GimmickStages.Mask);
        canvas.Blend(BlendFactor.InverseDestinationColor, BlendFactor.InverseSourceColor);
        try { Draw(GimmickStages.MaskInvert); }
        finally { canvas.Blend(BlendFactor.SourceAlpha, BlendFactor.InverseSourceAlpha); }
        canvas.Flush();
    }

    private void DisposeMaskedStarFieldState()
    {
        starcrashCheckerTarget?.Dispose();
        starcrashCheckerTarget = null;
        starcrashData = null;
        starcrashOwner = null;
    }
}
