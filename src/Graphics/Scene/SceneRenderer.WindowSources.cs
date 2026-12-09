// 捕获窗口动作所引用的场景画面。

using System.Numerics;
using KuroakiGimmick.Core;
using KuroakiGimmick.Core.Windows;

namespace KuroakiGimmick.Graphics;

public sealed partial class SceneRenderer
{
    /// <summary>多窗口演出用的可选捕获目标；没有窗口绑定的曲目不分配它。</summary>
    Target? windowField;
    /// <summary>为本帧准备透明捕获目标；分辨率变化时跟随场景一起缩放。</summary>
    void BeginWindowCapture(Session session)
    {
        if ((session.WindowMotion.Bindings?.Count ?? 0) == 0) return;
        windowField ??= new Target(canvas.Gpu, RenderWidth, RenderHeight);
        if (windowField.Texture.Width != RenderWidth) windowField.Resize(RenderWidth, RenderHeight);
        canvas.Begin(windowField, RenderWidth, RenderHeight, 320, 180, new Color(0, 0, 0, 0));
        canvas.Flush();
    }
    /// <summary>把透明轨道还原为直通 alpha 后留作窗口源；与主合成共用 fieldComposite，避免透明度被乘两次。</summary>
    void CaptureWindowField(Session session)
    {
        if ((session.WindowMotion.Bindings?.Count ?? 0) == 0 || windowField == null) return;
        canvas.Begin(windowField, RenderWidth, RenderHeight, 320, 180);
        canvas.Quad(field.Texture, new(0, 0, 320, 180), Color.White, shader: fieldComposite);
        canvas.Flush();
    }
    /// <summary>
    /// 主源取最终合成结果，普通 proxy 绑定通过共享 KenomaGMK ProxyShaders 采样轨道目标。
    /// 未登记的 GameMaker surface id 直接返回 false，不拿主源顶替。
    /// </summary>
    public bool DrawWindowSource(Session session, double time, WindowPose pose, Rect rect)
    {
        if (pose.Proxy < 0)
        {
            if (pose.Source != 0) return false;
            canvas.Quad(Final.Texture, rect, Color.White);
            return true;
        }
        if (pose.Alpha <= 0 || pose.CropW == 0 || pose.CropH == 0 || rect.W == 0 || rect.H == 0)
            return true;
        int p = pose.Proxy;
        double M(string name) => session.Timeline.Get(name, time, p);
        float left = (float)pose.CropX, right = (float)(pose.CropX + pose.CropW);
        float top = (float)pose.CropY, bottom = (float)(pose.CropY + pose.CropH);
        if (pose.FlipX) (left, right) = (right, left);
        if (pose.FlipY) (top, bottom) = (bottom, top);
        var mask = KenomaGMK.Graphics.ProxyMask.Sample(M);
        float sx = rect.W / (right - left), sy = rect.H / (bottom - top);
        var map = Matrix3x2.CreateTranslation(-left, -top) * Matrix3x2.CreateScale(sx, sy)
            * Matrix3x2.CreateTranslation(rect.X, rect.Y);
        var draw = new KenomaGMK.Graphics.Scene.RenderPipeline.ProxyQuadDraw(
            new(left, top, right, bottom),
            new(1, 1, 1, (float)pose.Alpha),
            false,
            map,
            new Matrix4x4(map),
            new((float)M("shxs"), (float)M("shxp"), (float)M("shxa"), (float)session.Timeline.Bpm.Beat(time)),
            new((float)M("shys"), (float)M("shyp"), (float)M("shya"), 1f),
            mask.MaskStart,
            mask.MaskFade);
        canvas.DrawProxy(windowField?.Texture ?? field.Texture, draw);
        return true;
    }
}
