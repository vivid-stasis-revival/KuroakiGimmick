using KuroakiGimmick.Core;
using KenomaGMK.Runtime.Behaviors;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    static readonly NativeInputContext defaultInput = new();

    static NativeInputContext ComponentInputs(Session session, NativeOfflineBehaviorState state)
    {
        var inputs = session.Project.NativeInput ?? defaultInput;
        if (state.Instructions != null && inputs.Device == "keyboard" && session.GameUi.Data == null)
            session.NativeGimmick.Fail("tutorial-font", "Original input-label font is unavailable.");
        if (session.NativeGimmick.Behavior("crt-console") is { } console &&
            session.GameUi.Data?.Fonts.ContainsKey(console.Text("font", "fnt_stopmotion")) != true)
            session.NativeGimmick.Fail("stopmotion-font", "The original fnt_stopmotion atlas is missing.");
        return inputs;
    }
}
