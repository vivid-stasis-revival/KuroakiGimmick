namespace KuroakiGimmick.Core;

/// <summary>结合 Rust 快速解析路径与 <see cref="KenomaGMK.Core"/> 权威解码器的宿主谱面读写入口。</summary>
public static class HostCharts
{
    internal const string TrailingCommentWarning = KenomaGMK.Core.VsmReader.TrailingCommentWarning;

    public static Chart LoadVsc(string path) =>
        RustEngineBridge.TryLoadVsc(path, out var native) && native is not null ? native : LoadVscOriginal(path);

    internal static Chart LoadVscOriginal(string path) =>
        KenomaGMK.Core.VscReader.Load(path,
            ResourceLimits.Unlimited ? long.MaxValue : ResourceLimits.ChartBytes);

    public static Chart LoadVsb(string path, string? definitionPath = null, string profile = "auto") =>
        RustEngineBridge.TryLoadVsb(path, definitionPath, profile, out var native) && native != null
            ? native : LoadVsbOriginal(path, definitionPath, profile);

    internal static Chart LoadVsbOriginal(string path, string? definitionPath = null, string profile = "auto")
    {
        string? root = Path.GetDirectoryName(path);
        return KenomaGMK.Core.VsbReader.Load(path,
            name => GimmickCatalog.ReadExtraMods(name, root, definitionPath, profile, Paths.Assets, ResourceLimits.Unlimited),
            ResourceLimits.Unlimited ? long.MaxValue : ResourceLimits.ChartBytes,
            ResourceLimits.CountLimit(ResourceLimits.MaxEvents));
    }

    public static void ReplaceMods(Chart chart, string path)
    {
        if (RustEngineBridge.TryApplyVsmFile(chart, path)) return;
        ReplaceModsOriginal(chart, path);
    }

    public static void ReplaceModsText(Chart chart, string text, string source)
    {
        if (RustEngineBridge.TryApplyVsm(chart, text, source)) return;
        ReplaceModsTextOriginal(chart, text, source);
    }

    internal static void ReplaceModsOriginal(Chart chart, string path) =>
        KenomaGMK.Core.VsmReader.ReplaceMods(chart, path,
            ResourceLimits.Unlimited ? long.MaxValue : ResourceLimits.VsmBytes,
            ResourceLimits.CountLimit(ResourceLimits.MaxEvents));

    internal static void ReplaceModsTextOriginal(Chart chart, string text, string source) =>
        KenomaGMK.Core.VsmReader.ReplaceModsText(chart, text, source,
            ResourceLimits.CountLimit(ResourceLimits.MaxEvents));
}
