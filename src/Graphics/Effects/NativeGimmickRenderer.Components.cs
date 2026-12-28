// 按合成阶段调度对象定义中的绘制组件。

using KuroakiGimmick.Core;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Behaviors;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    // Scratch belongs to this renderer, not the session: parallel exporters own separate renderers.
    readonly List<NativeSpriteCommand> behaviorSprites = [];

    // Preview metadata only. A GUI image bypasses the gameplay surface. Record the
    // submitted texture, never a declared but inactive sprite or a shader sampler.
    internal RenderPipeline.Extent? GuiArtworkSize { get; private set; }
    internal void BeginGuiArtwork() => GuiArtworkSize = null;

    void RecordGuiArtwork(Texture texture, double x, double y, double width, double height)
    {
        var screen = RenderPipeline.LogicalExtent;
        if (texture.Width <= screen.Width || texture.Height <= screen.Height ||
            width == 0 || height == 0 || Math.Max(x, x + width) <= 0 || Math.Min(x, x + width) >= screen.Width ||
            Math.Max(y, y + height) <= 0 || Math.Min(y, y + height) >= screen.Height) return;
        if (GuiArtworkSize is not { } currentSize || texture.Width * texture.Height >= currentSize.Width * currentSize.Height)
            GuiArtworkSize = new(texture.Width, texture.Height);
    }

    void DrawBehaviorSprites(Session session)
    {
        if (behaviorSprites.Count == 0) return;
        Prepare(session);
        foreach (var cmd in behaviorSprites)
            DrawBehaviorSprite(cmd);
    }

    void DrawBehaviorSprite(NativeSpriteCommand cmd)
    {
        if (Image(cmd.Sprite, cmd.Frame, linear: cmd.LinearSampling) is not { } texture) return;
        if (current!.Sprites.TryGetValue(cmd.Sprite, out var spec))
            canvas.SceneSprite(cmd, texture, new(spec.Width, spec.Height), new(spec.OriginX, spec.OriginY));
        else if (cmd.StretchToScreen)
            canvas.SceneSprite(cmd, texture, new(texture.Width, texture.Height), default);
        else return;

        if (cmd.Stage != GimmickStages.Gui || cmd.Alpha <= 0) return;
        if (cmd.StretchToScreen)
            RecordGuiArtwork(texture, 0, 0, 320, 180);
        else if (spec != null)
            RecordGuiArtwork(texture, cmd.Position.X - spec.OriginX * cmd.Scale.X, cmd.Position.Y - spec.OriginY * cmd.Scale.Y,
                spec.Width * cmd.Scale.X, spec.Height * cmd.Scale.Y);
    }

    readonly List<SceneStageCommand> orderedStage = [];

    // The emitter owns logical geometry and ordering. Only the host knows the selected
    // font atlas and the texture captured for a named application surface.
    void ExecuteStage(SceneFrame frame, string stage,
        Action<NativeTextCommand>? drawText = null, Action<NativeSurfaceCommand>? drawSurface = null)
    {
        frame.ExecuteStage(stage, orderedStage, new Canvas.StageSink<NativeGimmickRenderer>(canvas,this,
            static (renderer,cmd) => renderer.DrawBehaviorSprite(cmd),drawText,drawSurface));
    }

    // One absolute-time sample supplies all component stages. Do not share the scratch
    // lists used by legacy emitters: they are cleared between scene and GUI passes.
    sealed class ComponentBatch(Session session)
    {
        readonly NativeOfflineBehaviorState state = new(session.Timeline, session.Chart, session.Duration, stagedParticles: true);
        public NativeOfflineBehaviorState State => state;
        readonly NativeOfflineBehaviorState.ComponentBatch batch = new();

        public SceneFrame Sample(double time)
        {
            var inputs = ComponentInputs(session, state);
            if (state.Prices != null && session.GameUi.Data == null)
                session.NativeGimmick.Fail("multigrode-font", "Original dialogue font is unavailable.");
            return batch.Evaluate(state, time, name => session.Timeline.Get(name, time),
                session.Project.VisualDelayMs, session.Project.NoteAlignment, session.NativeApplicationProxyEnabled,
                inputs.Device, inputs.KeyboardLabels ?? NativeInputContext.DefaultKeys, inputs.GamepadIcons,
                session.Project.NativeTutorialCover);
        }
    }

    Timeline? componentTimeline;
    ComponentBatch? componentBatch;
    SceneFrame? componentFrame;

    void DrawComponentBatch(GimmickComponentStage stage, Session session, double time, GameUiRenderer ui)
    {
        if (stage == GimmickComponentStage.BeforeMask) componentFrame = null;
        var pass = KenomaGMK.Runtime.Effects.SceneComposition.ComponentPass(stage);
        if (pass == null || SampleComponentFrame(session, time) is not { } frame) return;
        ExecuteStage(frame, pass, label => ui.DrawBehaviorLabel(session, label));
        canvas.Flush();
    }

    ComponentBatch ComponentsFor(Session session)
    {
        if (!ReferenceEquals(componentTimeline, session.Timeline))
        {
            Prepare(session);
            componentTimeline = session.Timeline;
            componentBatch = new ComponentBatch(session);
            componentFrame = null;
        }
        return componentBatch!;
    }

    SceneFrame? SampleComponentFrame(Session session, double time)
    {
        var batch = ComponentsFor(session);
        if (!batch.State.HasComponents) return null;
        if (componentFrame == null || componentFrame.TimeMs != time * 1000)
            componentFrame = batch.Sample(time);
        return componentFrame;
    }

    /// <summary>依次遍历已声明组件，在当前合成阶段分派绘制。</summary>
    /// <param name="stage">组件的绘制阶段。</param>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    /// <param name="target">接收组件绘制的目标。</param>
    /// <param name="ui">绘制游戏文字和 HUD 的渲染器。</param>
    public void DrawComponents(GimmickComponentStage stage, Session session, double time, Target target, GameUiRenderer ui)
    {
        if (session.NativeGimmick.Data == null) return;
        DrawComponentBatch(stage, session, time, ui);
        if (ParticlesFor(session) is not { } particles) return;
        var sink = new ParticleSink(this, target);
        particles.Draw(stage, time, ref sink);
    }
}
