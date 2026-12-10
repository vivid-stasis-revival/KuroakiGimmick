// 分别绘制价格对话的场景元素和 GUI。

using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    Session? multigrodeOwner;
    PriceDialogueState? multigrodeState;
    PriceDialogueState Multigrode(Session session)
    {
        if (!ReferenceEquals(multigrodeOwner, session))
        {
            multigrodeOwner = session;
            multigrodeState = new(session.Timeline, session.Chart, session.NativeGimmick.Data!.DialogueTable.Count);
        }
        return multigrodeState!;
    }
    void DrawPriceDialogue(Session session, double time, GameUiRenderer ui, string stage)
    {
        Prepare(session);
        if (current?.Data is not { } definition) return;
        var state = Multigrode(session);
        var falling = PriceDialogueState.FallingPricePose(session.Timeline, session.Project.VisualDelayMs,
            session.Project.NoteAlignment, time);
        behaviorSprites.Clear();
        behaviorText.Clear();
        int order = 0;
        NativeBehaviorEmitter.EmitPriceDialogue(definition, name => session.Timeline.Get(name, time),
            state.Fruits, state.Banana, state.BodyIndexAt(time), falling.Y, falling.Alpha,
            behaviorSprites, behaviorText, ref order, bodyAbovePrices: true);
        var frame = new KenomaGMK.Graphics.Scene.SceneFrame(time * 1000, session.Timeline.Bpm.Beat(time),
            false, false, [], emptyGlobals, behaviorSprites, []) { Text = behaviorText };
        if (session.GameUi.Data == null)
            session.NativeGimmick.Fail("multigrode-font", "Original dialogue font is unavailable.");
        ExecuteStage(frame, stage, label => ui.DrawBehaviorLabel(session, label));
        canvas.Flush();
    }
}
