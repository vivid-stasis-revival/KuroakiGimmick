// 将原版剧情序列的各阶段接入场景渲染。

using KuroakiGimmick.Core;
using KenomaGMK.Graphics.Scene;

namespace KuroakiGimmick.Graphics;

/// <summary>
/// 由 manifest 角色驱动的分层背景、CG、HP 覆盖层与定时斜线。本类不认识曲名，缺角色即跳过该项，不用别的素材顶替。
/// 背景暂存面由帧管线分配，不持有私有 GPU 目标。
/// </summary>
public sealed class NativeSequenceRenderer
{
    readonly Canvas canvas;
    readonly NativeGimmickRenderer native;
    readonly CustomEffects effects;
    readonly KenomaGMK.SDL3.FrameTargets<Target> attachments;
    /// <summary>为原版剧情序列准备绘制使用的画布资源。</summary>
    /// <param name="canvas">提交绘制命令的画布。</param>
    /// <param name="native">原版对象渲染器。</param>
    /// <param name="effects">演出效果渲染器。</param>
    public NativeSequenceRenderer(Canvas canvas, NativeGimmickRenderer native, CustomEffects effects, KenomaGMK.SDL3.FrameTargets<Target> attachments)
    {
        this.canvas = canvas;
        this.native = native;
        this.effects = effects;
        this.attachments = attachments;
    }
    readonly List<NativeLineCommand> slashCommands = [];
    readonly List<NativeSpriteCommand> healthCommands = [];
    Timeline? slashOwner;
    NativeEffectEvent[] slashEvents = [];
    /// <summary>
    /// chorus / enddrop 两个角色背景各自先画进 layer，按需过一遍房间 FX 图层，再以角色 alpha 贴回 scene。
    /// 顺序固定，不按 alpha 大小重排；目标缩放前先 Flush。
    /// </summary>
    /// <param name="scene">要绘制到的场景目标。</param>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    /// <param name="useEffects">是否启用背景效果。</param>
    public void Backgrounds(Target scene, Session session, double time, bool useEffects)
    {
        if (session.NativeGimmick.Data?.Sequence is not { } spec) return;
        foreach (var (name, command) in NativeSequenceEmitter.Backgrounds(spec, mod => session.Timeline.Get(mod, time)))
        {
            if (native.SequenceTexture(session, command.Sprite, command.Frame) is not { } image) continue;
            var fx = useEffects && name != null ? session.Fx.Find(name) : null;
            attachments.ExecuteLayer(RenderPipeline.Attachment.IsolatedLayer,scene,
                source =>
                {
                    canvas.Begin(source,source.Texture.Width,source.Texture.Height,320,180,Color.Hex(0));
                    canvas.Quad(image,new(0,0,320,180),Color.White);
                    canvas.Flush();
                },
                (destination,sample) =>
                {
                    canvas.Begin(destination,destination.Texture.Width,destination.Texture.Height,320,180);
                    canvas.Quad(sample.Texture,new(0,0,320,180),Color.White.Alpha(command.Alpha));
                    canvas.Flush();
                }, fx is { Enabled:true } ? Filter : null);
            bool Filter(Target source,Target output,out Target sample)
            {
                effects.RenderNativeLayer(output,source.Texture,fx!,session,time);
                sample=output;
                return true;
            }
        }
    }
    /// <summary>
    /// slash / gun 回调的斜线。按原版用反相目标色、目标系数取零的混合，画完必须恢复常规 source-alpha。
    /// 线条端点与走向全部来自 Timeline.Hash(seed)，同一 e.Index 重放结果一致，不使用运行时随机数。
    /// </summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void Slashes(Session session, double time)
    {
        if (session.NativeGimmick.Data?.Sequence is not { } spec) return;
        if (!ReferenceEquals(slashOwner, session.Timeline))
        {
            slashOwner = session.Timeline;
            string? slash = spec.Mod("slash"), gun = spec.Mod("gun");
            slashEvents = session.Timeline.Callbacks.Where(c => c.Name == slash || c.Name == gun)
                .Select(c => new NativeEffectEvent(c.Name, c.Time * 1000, 0, 0, Math.Ceiling(c.Value), 1, c.Index)).ToArray();
        }
        slashCommands.Clear();
        NativeSequenceEmitter.AppendSlashes(spec, slashEvents, time * 1000, slashCommands);
        canvas.SceneLines(slashCommands);
    }
    /// <summary>返回替换用的 hold 覆盖贴图（固定取第 3 帧）；返回 null 表示条件不成立，调用方继续用公共的 sp_holdnote_overlay。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    /// <returns>可用的长条覆盖纹理，无有效覆盖时为 null。</returns>
    public Texture? HoldOverlay(Session session, double time)
    {
        return session.NativeGimmick.Data?.Sequence is { } spec &&
            NativeSequenceEmitter.HoldOverlay(spec, mod => session.Timeline.Get(mod, time)) is { } cmd
            ? native.SequenceTexture(session, cmd.Sprite, cmd.Frame) : null;
    }
    /// <summary>HP 条 HUD，与固定游戏 HUD 同一遍绘制。受 GameUiEnabled 与 uialpha 双重门控；填充条按 hpAmount/100 横向缩放。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void Hud(Session session, double time)
    {
        if (!session.Project.GameUiEnabled || session.Timeline.Get("uialpha", time) == 0 || session.NativeGimmick.Data?.Sequence is not { } spec) return;
        healthCommands.Clear();
        NativeSequenceEmitter.AppendHealthBar(spec, mod => session.Timeline.Get(mod, time),
            shake => ExtendnovaHudState.Shake(session.Timeline, session.Score, time, shake), healthCommands);
        foreach (var cmd in healthCommands)
            native.DrawSequenceSprite(session, cmd.Sprite, cmd.Frame, cmd.Position.X, cmd.Position.Y,
                cmd.Scale.X, cmd.Scale.Y, cmd.Alpha, time);
    }
    /// <summary>CG 画在 GUI 阶段，位于后处理之后，因此不受公共后处理影响；filtered 为真，走 post mode 0 的 shader。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void Gui(Session session, double time)
    {
        if (session.NativeGimmick.Data?.Sequence is not { } spec ||
            NativeSequenceEmitter.Cg(spec, mod => session.Timeline.Get(mod, time)) is not { } cmd) return;
        native.DrawSequenceSprite(session, cmd.Sprite, cmd.Frame, cmd.Position.X, cmd.Position.Y, cmd.Scale.X,
            cmd.Scale.Y, cmd.Alpha, time, true, spec.CgEffect);
    }
    /// <summary>
    /// 结尾白场。时间过了 EndFadeTime 还不够，必须同时存在已触发的 EndFadeTrigger mod 事件，跳到尾部预览才不会凭空全白。
    /// 矩形按 (-1,-1,322,182) 略微外扩，避免缩放后边缘漏出一像素。
    /// </summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void EndFade(Session session, double time)
    {
        if (session.NativeGimmick.Data?.Sequence is not { } spec) return;
        // KG must see an actual chart event; a configured automatic trigger is not evidence it was authored.
        double TriggerMs(string? name) => session.Chart.Mods.Where(e => e.Name == name)
            .Select(e => session.Timeline.Bpm.Time(e.Beat) * 1000).DefaultIfEmpty(double.PositiveInfinity).Min();
        if (NativeSequenceEmitter.EndFade(spec, time * 1000, TriggerMs) is { } cmd) canvas.SceneRectangle(cmd);
    }
}
