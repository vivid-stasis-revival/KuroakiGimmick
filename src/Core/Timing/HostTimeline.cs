namespace KuroakiGimmick.Core;

/// <summary>将 K/G 工程配置、MPF 脚本解析、噪声纹理探测与 Rust 轨道求值桥接入公共 <see cref="GimmickTimeline"/>。</summary>
public static class HostTimeline
{
    public static Timeline Create(Chart chart, ViewerProject project, double duration,
        GameFxProfile? fx = null, NativeGimmickProfile? native = null) =>
        new(chart, new GimmickTimeline.Options
        {
            Duration = duration,
            BaseBpm = project.Bpm,
            OffsetMs = project.OffsetMs,
            ScrollSpeed = project.ScrollSpeed,
            Difficulty = SongFiles.Difficulty(project.Chart ?? project.Gimmick ?? ""),
            Config = (name, fallback) => SongFiles.Config(project, name, fallback),
            MpfSources = HostAssets.ResolveMpfSources(project),
            Native = native,
            Fx = fx,
            HasNoiseTexture = File.Exists(Path.Combine(Paths.Assets, "GameFX", "sp_noise2.png")),
            NativeTrackFactory = static timeline => RustTimelineBridge.Create(timeline.Tracks, timeline.Initial)
        });
}
