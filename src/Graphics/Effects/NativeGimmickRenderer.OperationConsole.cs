using Slot = KenomaGMK.Graphics.Scene.RenderPipeline.Attachment;
// 绘制控制台剧情元素并管理滤镜链中间目标。

using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{

    /// <summary>原版 OLDTV 在 GUI-End 执行滤镜链；源计时器的增量为零，因此噪声偏移与卷积核保持初值。</summary>
    /// <param name="output">接收绘制结果的目标。</param>
    /// <param name="input">作为输入画面的纹理。</param>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    /// <returns>已执行对象滤镜链时为 true。</returns>
    public bool RenderFilterChain(Target output, Texture input, Session session, double time)
    {
        Prepare(session);
        if (current?.Data is not { SceneComposite: "filter-chain" } definition) return false;
        if (!GimmickLifecycle.At(definition.CompositeLifecycle, session.Timeline.Callbacks, time))
            return false;
        canvas.Flush();
        var grid=new KenomaGMK.Graphics.Scene.RenderPipeline.Extent(input.Width,input.Height);
        var filterChainA=attachments.ForPass(Slot.FilterA,grid);
        var filterChainB=attachments.ForPass(Slot.FilterB,grid);
        canvas.Pass(filterChainA, input, canvas.Basic);
        Texture source = KenomaGMK.Graphics.Scene.RenderPipeline.ExecuteChain(filterChainA.Texture,
            definition.CompositePasses.Count, slot => slot == 0 ? filterChainA : filterChainB,
            static target => target.Texture, (i, previous, target) =>
            {
                if (!ApplyShader(target, previous, session, time, definition.CompositePasses[i]))
                    canvas.Pass(target, previous, canvas.Basic);
                return target.Texture;
            });
        canvas.Pass(output, source, canvas.Basic);
        return true;
    }

    Timeline? consoleOwner;
    KenomaGMK.Graphics.Scene.NativeEffectEvent[] consoleEvents = [];
    bool PrepareConsole(Session session)
    {
        Prepare(session);
        if (current?.Data?.Console == null) return false;
        if (!ReferenceEquals(consoleOwner,session.Timeline))
        {
            consoleOwner=session.Timeline;
            consoleEvents=NativeOfflineBehaviorEmitter.ToEffectEvents(session.Timeline.Callbacks
                .Where(c=>c.Name is "self_gravefg" or "storycheck1" or "storycheck2").ToArray());
        }
        behaviorSprites.Clear();
        behaviorText.Clear();
        return true;
    }

    void DrawOperationConsoleScene(Session session, double time, GameUiRenderer ui)
    {
        if (!PrepareConsole(session) || current!.Behavior("crt-console") is not { } behavior) return;
        int order=0;
        NativeBehaviorEmitter.EmitConsoleScene(current.Data,behavior,mod=>session.Timeline.Get(mod,time),
            behavior.Flag("commands") ? OperationConsoleState.ActiveCommandIndices(session.Timeline,time) : [],
            consoleEvents,time*1000,behaviorSprites,behaviorText,ref order);
        DrawBehaviorSprites(session);
        string font=behavior.Text("font","fnt_stopmotion");
        if(session.GameUi.Data?.Fonts.ContainsKey(font)!=true)
            session.NativeGimmick.Fail("stopmotion-font","The original fnt_stopmotion atlas is missing.");
        else foreach(var label in behaviorText) ui.DrawBehaviorLabel(session,label,wordWrap:true);
        canvas.Flush();
    }

    public void DrawOperationConsoleHoldOverlay(Session session,double time)
    {
        if (!PrepareConsole(session)) return;
        int order=0;
        NativeBehaviorEmitter.EmitConsoleHold(consoleEvents,time*1000,mod=>session.Timeline.Get(mod,time),behaviorSprites,ref order);
        DrawBehaviorSprites(session);
        canvas.Flush();
    }

    public void DrawOperationConsoleStoryBackground(Session session,double time)
    {
        if (!PrepareConsole(session) || current!.Behavior("crt-console") is not { } behavior) return;
        int order=0;
        NativeBehaviorEmitter.EmitConsoleBackdrop(behavior,consoleEvents,time*1000,behaviorSprites,ref order);
        DrawBehaviorSprites(session);
        canvas.Flush();
    }
}
