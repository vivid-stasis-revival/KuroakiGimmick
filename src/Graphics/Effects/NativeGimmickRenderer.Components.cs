// 按合成阶段调度对象定义中的绘制组件。

using KuroakiGimmick.Core;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Behaviors;

namespace KuroakiGimmick.Graphics;

/// <summary>通用场景阶段，由定义组合绘制能力，无需按对象名分派。</summary>
public enum GimmickComponentStage
{
    /// <summary>生成遮罩前。</summary>
    BeforeMask,
    /// <summary>房间背景绘制后。</summary>
    AfterRoom,
    /// <summary>绘制曲绘前。</summary>
    BeforeJacket,
    /// <summary>后方粒子层。</summary>
    BackParticles,
    /// <summary>前方粒子层。</summary>
    FrontParticles,
    /// <summary>绘制曲绘后。</summary>
    AfterJacket,
    /// <summary>中间斩击层。</summary>
    NeutralSlashes,
    /// <summary>绘制游戏区域前。</summary>
    BeforePlayfield,
    /// <summary>后处理开始前。</summary>
    BeforePost,
    /// <summary>早期 GUI 阶段。</summary>
    EarlyGui,
    /// <summary>常规 GUI 阶段。</summary>
    Gui,
    /// <summary>结尾 GUI 阶段。</summary>
    EndingGui,
    /// <summary>最上方遮盖层。</summary>
    Cover
}

public sealed partial class NativeGimmickRenderer
{
    // Scratch belongs to this renderer, not the session: parallel exporters own separate renderers.
    readonly List<NativeSpriteCommand> behaviorSprites = [];
    readonly List<NativeTextCommand> behaviorText = [];
    readonly List<NativeRectCommand> behaviorRects = [];

    void DrawBehaviorSprites(Session session)
    {
        if (behaviorSprites.Count == 0) return;
        Prepare(session);
        foreach (var cmd in behaviorSprites)
            DrawBehaviorSprite(cmd);
    }

    void DrawBehaviorSprite(NativeSpriteCommand cmd, bool linear = false)
    {
        if (Image(cmd.Sprite, cmd.Frame, linear: linear) is not { } texture) return;
        if (current!.Sprites.TryGetValue(cmd.Sprite, out var spec))
            canvas.SceneSprite(cmd, texture, new(spec.Width, spec.Height), new(spec.OriginX, spec.OriginY));
        else if (cmd.StretchToScreen)
            canvas.SceneSprite(cmd, texture, new(texture.Width, texture.Height), default);
    }

    readonly List<SceneStageCommand> orderedStage = [];
    static readonly IReadOnlyDictionary<string, double> emptyGlobals = new Dictionary<string, double>();

    // The emitter owns logical geometry and ordering. Only the host knows the selected
    // font atlas and the texture captured for a named application surface.
    void ExecuteStage(SceneFrame frame, string stage,
        Action<NativeTextCommand>? drawText = null, Action<NativeSurfaceCommand>? drawSurface = null, bool linearPortraits = false)
    {
        frame.CollectStageCommands(stage, orderedStage);
        foreach (var cmd in orderedStage)
        {
            if (cmd.Sprite is { } sprite) DrawBehaviorSprite(sprite, linearPortraits && !sprite.StretchToScreen);
            else if (cmd.Rectangle is { } rect) canvas.SceneRectangle(rect);
            else if (cmd.Line is { } line)
            {
                bool inverse = line.Blend is "invert" or "inverse-destination-zero";
                if (inverse) canvas.Blend(BlendFactor.InverseDestinationColor,
                    line.Blend == "invert" ? BlendFactor.InverseSourceColor : BlendFactor.Zero);
                try
                {
                    canvas.Line(line.Start.X, line.Start.Y, line.End.X, line.End.Y, line.Width,
                        Color.GameMaker(line.ColorBgr).Alpha(line.Alpha));
                }
                finally { if (inverse) canvas.Blend(BlendFactor.SourceAlpha, BlendFactor.InverseSourceAlpha); }
            }
            else if (cmd.Text is { } label)
                (drawText ?? throw new InvalidOperationException("Missing text atlas for stage " + stage))(label);
            else if (cmd.Surface is { } surface)
                (drawSurface ?? throw new InvalidOperationException("Missing surface resolver for stage " + stage))(surface);
        }
    }

    void DrawTargetTrack(Session session, double time, GameUiRenderer ui)
    {
        behaviorSprites.Clear();
        behaviorText.Clear();
        int order = 0;
        NativeBehaviorEmitter.EmitTargetTrack(session.NativeGimmick.Data, name => session.Timeline.Get(name, time),
            behaviorSprites, behaviorText, ref order);
        foreach (var label in behaviorText) ui.DrawBehaviorLabel(session, label);
        DrawBehaviorSprites(session);
        canvas.Flush();
    }

    void DrawSpriteLyricsText(Session session, double time)
    {
        if (!session.NativeGimmick.HasBehavior("lyric-sprite")) return;
        behaviorSprites.Clear();
        int order = 0;
        NativeBehaviorEmitter.EmitLyricSprite(PersistentSpriteTextState.Sample(session.Timeline.Callbacks, time),
            behaviorSprites, ref order);
        DrawBehaviorSprites(session);
    }

    /// <summary>依次遍历已声明组件，在当前合成阶段分派绘制。</summary>
    /// <param name="stage">组件的绘制阶段。</param>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    /// <param name="target">接收组件绘制的目标。</param>
    /// <param name="ui">绘制游戏文字和 HUD 的渲染器。</param>
    public void DrawComponents(GimmickComponentStage stage, Session session, double time, Target target, GameUiRenderer ui)
    {
        if (session.NativeGimmick.Data is not { } definition) return;
        foreach (var component in definition.Behaviors)
        {
            switch ((component.Type, stage))
            {
                case ("masked-starfield", GimmickComponentStage.BeforeMask):
                    DrawMaskedStarFieldBehindMask(target, session, time);
                    DrawMaskedStarFieldLateDust(target, session, time);
                    break;
                case ("sprite-dialogue", GimmickComponentStage.AfterRoom):
                    DrawSpriteDialogueBackground(session, time);
                    break;
                case ("jacket-particles", GimmickComponentStage.BeforeJacket):
                    DrawLayeredParticlesSlashes(session, time, false);
                    break;
                case ("jacket-particles", GimmickComponentStage.BackParticles):
                    DrawLayeredParticlesParticles(session, time, false);
                    break;
                case ("jacket-particles", GimmickComponentStage.FrontParticles):
                    DrawLayeredParticlesParticles(session, time, true);
                    break;
                case ("side-starfield", GimmickComponentStage.AfterJacket):
                    DrawSideStarFieldBackground(session, time);
                    break;
                case ("jacket-particles", GimmickComponentStage.NeutralSlashes):
                    DrawLayeredParticlesSlashes(session, time, true);
                    break;
                case ("crt-console", GimmickComponentStage.BeforePlayfield):
                    DrawOperationConsoleScene(session, time);
                    ui.DrawOperationConsoleText(session, time);
                    break;
                case ("sprite-dialogue", GimmickComponentStage.BeforePost):
                    DrawSpriteDialogueForeground(session, time);
                    break;
                case ("price-dialogue", GimmickComponentStage.BeforePost):
                    DrawPriceDialogue(session, time, ui, GimmickStages.Scene);
                    break;
                case ("jacket-particles", GimmickComponentStage.BeforePost):
                    DrawLayeredParticlesFinal(session, time);
                    break;
                case ("side-starfield", GimmickComponentStage.EarlyGui):
                    DrawSideStarFieldStars(session, time, true);
                    break;
                case ("instruction-panel", GimmickComponentStage.EarlyGui):
                    DrawInputInstructionsEndBlip(session, time);
                    break;
                case ("target-track", GimmickComponentStage.Gui):
                    DrawTargetTrack(session, time, ui);
                    break;
                case ("instruction-panel", GimmickComponentStage.Gui):
                    DrawInputMappings(session, time, ui);
                    break;
                case ("side-starfield", GimmickComponentStage.Gui):
                    DrawSideStarFieldStars(session, time, false);
                    DrawSideStarFieldEndBlip(session, time);
                    break;
                case ("price-dialogue", GimmickComponentStage.Gui):
                    DrawPriceDialogue(session, time, ui, GimmickStages.Gui);
                    break;
                case ("jacket-particles", GimmickComponentStage.EndingGui):
                    DrawLayeredParticlesEndingGui(session, time);
                    break;
                case ("instruction-panel", GimmickComponentStage.Cover):
                    DrawInputInstructionsCover(session, time);
                    break;
            }
        }
    }
}
