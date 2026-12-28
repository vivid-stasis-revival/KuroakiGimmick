// 合成模拟桌面并管理其渲染目标。

using static KenomaGMK.Runtime.Behaviors.NativeSurfaceBehaviors.DesktopFrame;
using KenomaGMK.Runtime.Behaviors;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    Target? desktopTitle;
    Session? desktopTitleOwner;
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
        var clock = text?.DesktopClock(session, time) ?? ("", 0f);
        if (surfaceBehaviors.Desktop(session.Timeline, time, clock.Item1, clock.Item2) is not { } desktop)
            return false;
        desktopTitle ??= new(canvas.Gpu, TitleWidth, TitleHeight);
        if (!ReferenceEquals(desktopTitleOwner, session) && desktop.Title is { } title)
        {
            desktopTitleOwner = session;
            canvas.Begin(desktopTitle, TitleWidth, TitleHeight, TitleWidth, TitleHeight, new(0, 0, 0, 0));
            text?.DrawDesktopTitle(session, title);
            canvas.Flush();
        }
        canvas.Begin(output, output.Texture.Width, output.Texture.Height, 320, 180, Color.Hex(0));
        ExecuteStage(desktop.Commands, GimmickStages.Desktop, label =>
        {
            if (label.Transform is { } matrix)
                canvas.SceneSurface(desktopTitle.Texture, TitleRect, matrix, label.Alpha);
            else text?.DrawBehaviorLabel(session, label);
        }, surface =>
        {
            if (desktop.WindowShader == null || !ApplyShader(output, input, session, time, desktop.WindowShader, surface: surface))
                canvas.SceneSurface(input, surface.SourceRect, surface.Transform, surface.Alpha);
        });
        canvas.Flush();
        return true;
    }
    void DisposeDesktopTargets()
    {
        desktopTitle?.Dispose();
        desktopTitle = null;
        desktopTitleOwner = null;
    }
}
