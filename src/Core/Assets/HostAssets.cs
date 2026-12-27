using System.Runtime.CompilerServices;
using StbImageSharp;

namespace KuroakiGimmick.Core;

/// <summary>将 KenomaGMK 的公共定义目录、资源配置、图像预算及桌面限制策略接入 K/G 工程与宿主路径。</summary>
public static class HostAssets
{
    [ModuleInitializer]
    internal static void Initialize()
    {
#if KG_MOBILE || KG_SWITCH
        ResourceLimits.AllowUnlimited = false;
#else
        ResourceLimits.DefaultUnlimitedProvider = static () => OptimizationEngineSettings.Current.UnlimitedChartSize;
#endif
        HostCatalogSource.RegisterHost(typeof(HostAssets).Assembly, static () => Paths.Assets);
        GimmickCatalog.RegisterBuiltInManifests(typeof(HostAssets).Assembly, "KuroakiGimmick.Assets.Gimmicks.");
        BpmMap.NativeSegmentBuilder = static (chart, bpm, offsetMs, fixedBpm) =>
            RustEngineBridge.TryBuildBpm(chart, bpm, offsetMs, fixedBpm, out var segments) ? segments : null;
    }

    /// <summary>StbImageSharp 图像尺寸探测委托。</summary>
    public static readonly ImageSizeReader ReadImageSize =
        static stream => ImageInfo.FromStream(stream) is { } info ? (info.Width, info.Height) : null;

    /// <summary>按当前工程策略创建的图像解码预算检查器。</summary>
    public static KenomaGMK.Core.ImageResourceBudget ImageBudget() => new(ReadImageSize, ResourceLimits.Unlimited);

    /// <summary>从工程配置及歌曲目录解析原版歌曲上下文。</summary>
    public static NativeSongContext ResolveSongContext(ViewerProject project, string? songRoot) =>
        NativeSongContext.Resolve(
            songRoot,
            project.SongName,
            project.NativeSongId,
            project.NativeRoom,
            project.NativeObscureInfo,
            project.NativeDisablePause,
            project.NativePlauditeTrueEnding,
            project.NativeInBetweenspace,
            project.GimmickContext,
            project.Chart ?? project.Gimmick,
            ResourceLimits.Unlimited);

    /// <summary>加载、校验并解析工程对象定义与外部资源包。</summary>
    public static NativeGimmickProfile LoadNativeGimmick(ViewerProject project, Chart chart, string? assetsRoot = null)
    {
        string? songRoot = SongFiles.Root(project);
        return NativeGimmickProfile.Load(chart, new NativeGimmickProfile.LoadOptions
        {
            SongRoot = songRoot,
            ExplicitDefinitionPath = project.GimmickDefinition,
            Profile = project.Profile,
            AssetsRoot = assetsRoot ?? Paths.Assets,
            SongContext = ResolveSongContext(project, songRoot),
            PlayMode = project.PlayMode,
            NativeRoom = project.NativeRoom,
            StoryPlayerName = project.NativeStoryContext?.PlayerName,
            ReadImageSize = ReadImageSize,
            Unlimited = ResourceLimits.Unlimited
        });
    }

    /// <summary>解析当前工程对应的房间滤镜及资源配置；未关联歌曲目录时返回空配置。</summary>
    public static GameFxProfile LoadGameFx(ViewerProject project, Chart chart, NativeGimmickProfile? native = null)
    {
        string? songRoot = SongFiles.Root(project);
        if (songRoot == null) return new GameFxProfile();
        return GameFxProfile.Load(chart, new GameFxProfile.LoadOptions
        {
            SongRoot = songRoot,
            ExplicitPath = project.FxProfile,
            RoomPreset = project.RoomPreset,
            AssetsRoot = Paths.Assets,
            GimmickExtrasRoot = project.GimmickAssets,
            Difficulty = SongFiles.Difficulty(project.Chart ?? project.Gimmick ?? ""),
            Native = native,
            EnableDistortBg = SongFiles.Config(project, "ENABLE_DISTORT_BG"),
            EnableNonBaseFx = SongFiles.Config(project, "ENABLE_NON_BASE_FX"),
            JacketGlow = SongFiles.Config(project, "JACKET_GLOW", false),
            ReadImageSize = ReadImageSize,
            Unlimited = ResourceLimits.Unlimited
        });
    }

    /// <summary>解析当前工程及谱面的封面纹理与乘色配置。</summary>
    public static JacketAssets LoadJackets(ViewerProject project, Chart chart, NativeGimmickProfile? native = null) =>
        JacketAssets.Load(
            chart,
            SongFiles.Root(project),
            project.Jacket,
            project.JacketAnimated,
            SongFiles.ConfigString(project, "JACKET_MANAGE_MODE", "plaudite"),
            SongFiles.Config(project, "JACKET_GLOW", false),
            Paths.Assets,
            ReadImageSize,
            native,
            ResourceLimits.Unlimited);

    /// <summary>按时间轴上的棋盘刷新轨道与工程资源目录构造棋盘状态。</summary>
    public static Checkerboard LoadCheckerboard(ViewerProject project, Chart chart, Timeline timeline)
    {
        IReadOnlyList<ModSegment>? segments =
            timeline.Tracks.TryGetValue(("angelstar_checker_set", -1), out var track)
                ? track.Select(static s => s.Data).ToArray()
                : null;
        return Checkerboard.Load(
            chart.ObjectName,
            SongFiles.Config(project, "ENABLE_ANGELSTAR_CHECKER"),
            timeline.Native,
            segments,
            chart,
            Paths.Assets,
            project.GimmickAssets,
            ReadImageSize,
            requireTiles: true,
            unlimited: ResourceLimits.Unlimited);
    }

    /// <summary>按当前时间轴对有界标量绑定求值。</summary>
    public static double Value(this GimmickScalar scalar, Timeline timeline, double time) =>
        timeline.EvaluateScalar(scalar, time);

    /// <summary>按当前时间轴对绘制属性绑定求值。</summary>
    public static double Value(this GimmickDrawing drawing, string property, double age, Timeline timeline, double time) =>
        timeline.EvaluateDrawing(drawing, property, age, time);

    /// <summary>在 custom 或 plaudite 模式下采样对应曲绘轨道，其余模式取 0。</summary>
    public static int IndexAt(this JacketAssets jackets, Timeline timeline, double time) =>
        jackets.Mode is "custom" or "plaudite" ? jackets.Index(timeline.Get(jackets.Mode + "_jacket", time)) : 0;

    /// <summary>取得当前时刻选中的曲绘路径，缺失时为 null。</summary>
    public static string? At(this JacketAssets jackets, Timeline timeline, double time) =>
        jackets.At(jackets.IndexAt(timeline, time));

    /// <summary>返回工程的 MPF 脚本解析根目录。</summary>
    public static string? MpfRoot(ViewerProject project) => project.MpfSourceRoot ?? SongFiles.Root(project);

    /// <summary>返回工程的 MPF 脚本难度选择器。</summary>
    public static string MpfDifficulty(ViewerProject project) => project.MpfSourceDifficulty
        ?? SongFiles.Difficulty(project.Chart ?? project.Gimmick ?? project.Images ?? "ENCORE.vsm");

    /// <summary>在临时工作目录接管 VSM 路径前记录原曲目与难度身份，避免 SaveCopy 丢失 MPF 查找基准。</summary>
    public static void PreserveMpfSources(ViewerProject project)
    {
        project.MpfSourceRoot ??= MpfRoot(project);
        project.MpfSourceDifficulty ??= MpfDifficulty(project);
    }

    /// <summary>按工程关联的原目录和难度解析适用的 .vsmpf 外部脚本。</summary>
    public static MpfSourceCatalog.Result ResolveMpfSources(ViewerProject project) =>
        MpfSourceCatalog.FindFiles(MpfRoot(project), MpfDifficulty(project));
}
