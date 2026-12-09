// 编辑器参考线与拾取的薄包装，几何、裁剪、投影与遮罩均由 KenomaGMK 共享实现求值。

using System.Numerics;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

/// <summary>场景与编辑器参考线共用的 proxy 姿态，源裁剪边界保留方向。</summary>
public readonly record struct ProxyGeometry
{
    readonly KenomaGMK.Graphics.Scene.ProxyEffectFrame frame;

    private ProxyGeometry(KenomaGMK.Graphics.Scene.ProxyEffectFrame frame) => this.frame = frame;

    /// <summary>源裁剪区域的横向起边，可与右边界反向。</summary>
    public float Left => frame.SourceRect.X;
    /// <summary>源裁剪区域的横向终边。</summary>
    public float Right => frame.SourceRect.Z;
    /// <summary>源裁剪区域的纵向起边。</summary>
    public float Top => frame.SourceRect.Y;
    /// <summary>源裁剪区域的纵向终边。</summary>
    public float Bottom => frame.SourceRect.W;
    /// <summary>proxy 的采样不透明度。</summary>
    public double Alpha => frame.RawAlpha;
    /// <summary>当前时刻的横向位置。</summary>
    public double X => frame.X;
    /// <summary>当前时刻的纵向位置。</summary>
    public double Y => frame.Y;
    /// <summary>当前时刻的平面旋转角。</summary>
    public float Angle => frame.Angle;
    /// <summary>水平缩放倍率。</summary>
    public double ScaleX => frame.ScaleX;
    /// <summary>垂直缩放倍率。</summary>
    public double ScaleY => frame.ScaleY;
    /// <summary>变换使用的局部原点。</summary>
    public Vector2 Origin => frame.Origin;
    /// <summary>当前 proxy 是否采用透视投影。</summary>
    public bool Projective => frame.Projective;
    /// <summary>当前几何状态是否满足绘制条件。</summary>
    public bool Renderable => frame.Renderable;
    /// <summary>平面仿射变换矩阵。</summary>
    public Matrix3x2 Affine => frame.Transform;
    /// <summary>将源点变换到齐次空间的投影矩阵。</summary>
    public Matrix4x4 Projection => frame.Projection;
    /// <summary>将两端取最小值、尺寸取绝对值后的源裁剪矩形。</summary>
    public Rect Source => new(Math.Min(Left, Right), Math.Min(Top, Bottom), Math.Abs(Right - Left), Math.Abs(Bottom - Top));
    /// <summary>保留翻转方向的归一化源纹理区域，以 320×180 为基准。</summary>
    public Rect UV => new(Left / 320, Top / 180, (Right - Left) / 320, (Bottom - Top) / 180);

    /// <summary>参考线与拾取共用的轨道区域，排除宽裁剪中额外露出的背景和界面。</summary>
    public Rect TrackRegion(double waveX = 0, double waveY = 0)
    {
        var crop = frame.TrackCrop(waveX, waveY);
        return new(crop.Left, crop.Top, Math.Max(0, crop.Right - crop.Left), Math.Max(0, crop.Bottom - crop.Top));
    }

    /// <summary>从指定 proxy 的轨道与默认规则采样当前几何状态。</summary>
    public static ProxyGeometry Sample(Timeline timeline, double time, int target, bool custom) =>
        new(KenomaGMK.Graphics.Scene.ProxyEffectFrame.Evaluate(
            target,
            timeline.Native?.Data?.ProxyMode00 == true,
            custom,
            timeline.DegreeProxyTilt,
            timeline.Get("rotdir", time),
            name => timeline.Get(name, time, target)));

    internal void ApplyProjection(Shader shader)
    {
        var m = Projection;
        shader.Vec4("proxyRowX", new(m.M11, m.M21, m.M31, m.M41));
        shader.Vec4("proxyRowY", new(m.M12, m.M22, m.M32, m.M42));
        shader.Vec4("proxyRowW", new(m.M14, m.M24, m.M34, m.M44));
    }

    /// <summary>计算尚未按 W 分量归一化的投影坐标。</summary>
    public Vector4 Homogeneous(Vector2 source) => frame.Geometry.Homogeneous(source);
    /// <summary>将源点投影到画布，检查 W 分量和输出坐标的有效性。</summary>
    public bool TryProject(Vector2 source, out Vector2 point) => frame.Geometry.TryProject(source, out point);
    /// <summary>反转投影矩阵以恢复源坐标，不可逆或投影无效时返回 false。</summary>
    public bool TryUnproject(Vector2 point, out Vector2 source) => frame.Geometry.TryUnproject(point, out source);
    /// <summary>先裁剪再除以 W，避免跨过相机平面的透视边缘产生无穷坐标。</summary>
    public bool ClipSegment(Vector2 sourceA, Vector2 sourceB, out Vector2 a, out Vector2 b) =>
        frame.Geometry.ClipSegment(sourceA, sourceB, out a, out b);
    /// <summary>在齐次空间裁剪源区域的可见多边形，再进行透视除法。</summary>
    public int ClipRegion(Rect source, Span<Vector2> output) =>
        frame.Geometry.ClipRegion(new(source.X, source.Y, source.X + source.W, source.Y + source.H), output);
}

/// <summary>遮罩使用整块画布的 UV，委托 KenomaGMK.Graphics.ProxyMask 统一求值。</summary>
public readonly record struct ProxyMask(float Left, float Right, float Top, float Bottom,
    float FadeLeft, float FadeRight, float FadeTop, float FadeBottom)
{
    KenomaGMK.Graphics.ProxyMask Shared => new(Left, Right, Top, Bottom, FadeLeft, FadeRight, FadeTop, FadeBottom);

    /// <summary>从目标 proxy 的裁剪和淡化轨道采样遮罩。</summary>
    public static ProxyMask Sample(Timeline timeline, double time, int target)
    {
        var m = KenomaGMK.Graphics.ProxyMask.Sample(name => timeline.Get(name, time, target));
        return new(m.Left, m.Right, m.Top, m.Bottom, m.FadeLeft, m.FadeRight, m.FadeTop, m.FadeBottom);
    }

    /// <summary>按源点到四条裁剪边的距离计算合成后的遮罩不透明度。</summary>
    public float AlphaAt(Vector2 source) => Shared.AlphaAt(source);

    internal void Apply(Shader shader)
    {
        shader.Float("cl", Left);
        shader.Float("cr", Right);
        shader.Float("ct", Top);
        shader.Float("cb", Bottom);
        shader.Float("fl", FadeLeft);
        shader.Float("fr", FadeRight);
        shader.Float("ft", FadeTop);
        shader.Float("fb", FadeBottom);
    }
}
