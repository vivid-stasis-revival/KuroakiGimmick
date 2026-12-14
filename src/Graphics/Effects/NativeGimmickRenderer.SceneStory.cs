// 按背景与 GUI 阶段合成剧情序列。

using KuroakiGimmick.Core;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Sequence;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    Timeline? sceneStoryTimeline;
    double sceneStoryTime = double.NaN;
    readonly List<NativeSpriteCommand> sceneStorySprites = [];
    readonly List<NativeRectCommand> sceneStoryRects = [];

    void SampleSceneStory(Session session, double time)
    {
        Prepare(session);
        if (ReferenceEquals(sceneStoryTimeline, session.Timeline) && sceneStoryTime == time) return;
        sceneStorySprites.Clear();
        sceneStoryRects.Clear();
        sceneStoryTimeline = session.Timeline;
        sceneStoryTime = time;
        if (current?.Data?.Sequence is not { SceneActions.Count: > 0 } sequence) return;
        NativeSequenceEmitter.AppendPortraits(sequence.SceneActions,
            (at, trigger) => 1000 * (trigger == null ? at : Math.Max(at, session.Timeline.SequenceTriggerTime(trigger))),
            time * 1000, sceneStorySprites, sceneStoryRects);
    }

    internal bool HasStoryGui(Session session, double time)
    {
        if (session.NativeGimmick.Data?.Sequence is not { } sequence) return false;
        if (sequence.Story.Count > 0 && NativeStoryState.ActiveWindow(sequence, time,
            trigger => session.Timeline.SequenceTriggerTime(trigger) <= time) != null) return true;
        if (sequence.SceneActions.Count == 0) return false;
        SampleSceneStory(session, time);
        return sceneStorySprites.Exists(sprite => !sprite.StretchToScreen && sprite.Alpha > 0);
    }

    /// <summary>o_bg 在普通 Draw 阶段绘制，先于该对象 GUI-Begin 的后处理。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void DrawSequenceSceneBackground(Session session, double time)
    {
        SampleSceneStory(session, time);
        if (sceneStorySprites.Count == 0 && sceneStoryRects.Count == 0) return;
        foreach (var cmd in sceneStorySprites)
            if (cmd.StretchToScreen && SequenceTexture(session, cmd.Sprite, cmd.Frame) is { } image)
                canvas.Quad(image, new(0, 0, 320, 180), Color.GameMaker(cmd.ColorBgr).Alpha(cmd.Alpha));
        canvas.Flush();
    }

    /// <summary>剧情立绘和着色在 Draw GUI 中绘制，先于深度更小的文本框。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void DrawSequenceSceneGui(Session session, double time)
    {
        SampleSceneStory(session, time);
        if (sceneStorySprites.Count == 0 && sceneStoryRects.Count == 0) return;
        foreach (var cmd in sceneStorySprites)
            if (!cmd.StretchToScreen)
                DrawSequenceSprite(session, cmd.Sprite, cmd.Frame, cmd.Position.X, cmd.Position.Y,
                    cmd.Scale.X, cmd.Scale.Y, cmd.Alpha, time, linear: true);
        foreach (var cmd in sceneStoryRects)
            canvas.SceneRectangle(cmd);
        canvas.Flush();
    }
}
