// 合成模拟桌面并管理其渲染目标。

using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Behaviors;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    Target? desktopFiltered, desktopTitle;
    Session? desktopTitleOwner;
    readonly List<NativeSurfaceCommand> desktopSurfaces = [];
    readonly List<SceneStageCommand> orderedStage = [];
    /// <summary>使用对象的桌面配置将窗口内容合成到输出目标。</summary>
    /// <param name="output">接收绘制结果的目标。</param>
    /// <param name="input">作为输入画面的纹理。</param>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    /// <param name="text">绘制游戏文字和 HUD 的渲染器。</param>
    /// <returns>已渲染模拟桌面时为 true。</returns>
    public bool RenderDesktopComposite(Target output, Texture input, Session session, double time, GameUiRenderer? text)
    {
        Prepare(session);
        if (current?.Data?.Desktop is not { } spec) return false;
        desktopFiltered ??= new(canvas.Gpu, input.Width, input.Height);
        if (desktopFiltered.Texture.Width != input.Width || desktopFiltered.Texture.Height != input.Height)
        {
            canvas.Flush();
            desktopFiltered.Resize(input.Width, input.Height);
        }
        if (spec.WindowShader == null || !ApplyShader(desktopFiltered, input, session, time, spec.WindowShader))
            canvas.Pass(desktopFiltered, input, canvas.Basic);
        behaviorSprites.Clear();
        behaviorRects.Clear();
        behaviorText.Clear();
        desktopSurfaces.Clear();
        double beat = session.Timeline.Bpm.Beat(time);
        var clock = text?.DesktopClock(session, time) ?? ("", 0f);
        int order = 0;
        NativeBehaviorEmitter.EmitDesktop(current.Data, beat, session.Timeline.Difficulty, clock.Item2,
            name => session.Timeline.Get(name, time), clock.Item1, behaviorSprites, behaviorRects, behaviorText,
            desktopSurfaces, ref order);
        var frame = new SceneFrame(time * 1000, beat, false, false, [], noMaskGlobals, behaviorSprites, [])
        { Text = behaviorText, Rectangles = behaviorRects, Surfaces = desktopSurfaces };
        frame.CollectStageCommands("desktop", orderedStage);

        desktopTitle ??= new(canvas.Gpu, 324, 196);
        if (!ReferenceEquals(desktopTitleOwner, session) && behaviorText.Find(t => t.Transform.HasValue) is { } title)
        {
            desktopTitleOwner = session;
            canvas.Begin(desktopTitle, 324, 196, 324, 196, new(0, 0, 0, 0));
            text?.DrawDesktopTitle(session, title.Text);
            canvas.Flush();
        }
        canvas.Begin(output, output.Texture.Width, output.Texture.Height, 320, 180, Color.Hex(0));
        foreach (var cmd in orderedStage)
        {
            if (cmd.Sprite is { } sprite) DrawBehaviorSprite(sprite);
            else if (cmd.Rectangle is { } rect) canvas.SceneRectangle(rect);
            else if (cmd.Surface is { Source: "application" } surface)
                canvas.SceneSurface(desktopFiltered.Texture, surface.SourceRect, surface.Transform, surface.Alpha);
            else if (cmd.Text is { Transform: { } matrix })
                canvas.SceneSurface(desktopTitle.Texture, new(-2, -14, 324, 196), matrix, 1);
            else if (cmd.Text is { } label) text?.DrawBehaviorLabel(session, label);
        }
        canvas.Flush();
        return true;
    }
    void DisposeDesktopTargets()
    {
        desktopFiltered?.Dispose();
        desktopTitle?.Dispose();
        desktopFiltered = desktopTitle = null;
        desktopTitleOwner = null;
    }
}
