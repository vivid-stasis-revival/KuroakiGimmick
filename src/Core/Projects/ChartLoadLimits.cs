namespace KuroakiGimmick.Core;

/// <summary>桌面平台可选的加载上限策略；实际状态统一托管于 <see cref="KenomaGMK.Core.ResourceLimits"/>。</summary>
public static class ChartLoadLimits
{
    /// <summary>当前加载上下文是否允许超过常规谱面限制。</summary>
    public static bool Unlimited => ResourceLimits.Unlimited;

    /// <summary>检查当前加载策略是否拒绝超过指定上限的大小。</summary>
    public static bool Exceeds(long size, long limit) => ResourceLimits.Exceeds(size, limit);

    /// <summary>在无限制模式返回 int.MaxValue，否则采用指定数量上限。</summary>
    public static int CountLimit(int limit) => ResourceLimits.CountLimit(limit);

    internal static IDisposable Capture() => Override(Unlimited);

    internal static IDisposable Override(bool unlimited) => ResourceLimits.OverrideUnlimited(unlimited);
}
