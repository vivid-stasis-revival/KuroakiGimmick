using KenomaGMK.Native;

namespace KuroakiGimmick.Core;

/// <summary>将 K/G 工程配置、MPF 脚本解析、噪声纹理探测与公共原生轨道求值接入 <see cref="GimmickTimeline"/>。</summary>
public static class HostTimeline
{
    public static Timeline Create(Chart chart, ViewerProject project, double duration,
        GameFxProfile? fx = null, NativeGimmickProfile? native = null) =>
        new(chart, new GimmickTimeline.Options
        {
            Duration = duration,
            ScrollWarp = chart.ObjectName == "obj_custom_gimmick"
                ? KenomaGMK.Core.VsvScroll.Load(SongFiles.Root(project), SongFiles.Difficulty(project.Chart ?? project.Gimmick ?? ""), chart.Diagnostics.Add)
                : null,
            BaseBpm = project.Bpm,
            OffsetMs = project.OffsetMs,
            ScrollSpeed = project.ScrollSpeed,
            Difficulty = SongFiles.Difficulty(project.Chart ?? project.Gimmick ?? ""),
            Config = (name, fallback) => SongFiles.Config(project, name, fallback),
            MpfSources = HostAssets.ResolveMpfSources(project),
            Native = native,
            Fx = fx,
            HasNoiseTexture = File.Exists(Path.Combine(Paths.Assets, "GameFX", "sp_noise2.png")),
            NativeMode = OptimizationEngineSettings.EngineMode,
            NativeDiagnostic = Console.Error.WriteLine
        });

    internal static void SelfTest()
    {
        string? old = Environment.GetEnvironmentVariable("KG_RUST_ENGINE");
        try
        {
            Environment.SetEnvironmentVariable("KG_RUST_ENGINE", "verify");
            var charts = new[]
            {
                new Chart { ObjectName = "obj_custom_gimmick", Proxies = 8 },
                new Chart { ObjectName = "obj_base_gimmick", Proxies = 8 }
            };
            int order = 0;
            foreach (var chart in charts)
            {
                foreach (string ease in TrackSnapshot.TrackEaseNames)
                    chart.Mods.Add(new ModEvent(0, 4, ease, -2.0, 5.0, "mod_test_" + ease, -1, order++));
                chart.Mods.Add(new ModEvent(0, 0, "linear", 0, 1, "pra", 4, order++));
                chart.Mods.Add(new ModEvent(0, 0, "linear", 0, 7, "pra", 4, order++));
                chart.Mods.Add(new ModEvent(2, 4, "linear", 573613, 6, "scrollspeed", -1, order++));
                chart.Mods.Add(new ModEvent(3, 2, "inQuad", 573613, 573613, "scrollspeed", -1, order++));
                var timeline = Create(chart, new ViewerProject { Bpm = 120, ScrollSpeed = 3 }, 2);
                if (timeline.NativeTracks is not NativeTrackRuntime nativeTracks || !nativeTracks.Active)
                    throw new InvalidOperationException("Native Kenoma timeline runtime was not initialized.");
                foreach (double time in new[] { 0.0, .001, .125, .5, .75, 1.0, 1.5, 2.0, 3.0, -.1, .25 })
                {
                    timeline.PrepareFrame(time);
                    if (!nativeTracks.Active)
                        throw new InvalidDataException("Native timeline parity check silently fell back to managed.");
                    double expectedPra = time < 0 ? 0 : 7;
                    if (!nativeTracks.TryGet("pra", 4, time, out double nativePra))
                        throw new InvalidDataException($"Native timeline proxy=4 track missing at {time:R}.");
                    if (!Close(nativePra, expectedPra) || !Close(timeline.Get("pra", time, 4), expectedPra))
                        throw new InvalidDataException($"Native timeline proxy tie order changed at {time:R}: expected {expectedPra:R}, native {nativePra:R}.");
                    if (!Close(timeline.Get("pra", time, 5), 0))
                        throw new InvalidDataException("Native timeline default proxy state changed.");
                }
                foreach (double speed in new[] { 1.2, 5.0, 3.0, 2.46 })
                {
                    timeline.SetScrollSpeed(speed);
                    var rebuilt = Create(chart, new ViewerProject { Bpm = 120, ScrollSpeed = speed }, 2);
                    foreach (double time in new[] { -.1, 0, 1, 1.25, 1.5, 1.75, 2.5, 4 })
                    {
                        timeline.PrepareFrame(time);
                        rebuilt.PrepareFrame(time);
                        if (!nativeTracks.Active || !Close(timeline.Get("scrollspeed", time), rebuilt.Get("scrollspeed", time)))
                            throw new InvalidDataException("Live scroll speed disagrees with rebuilt timeline or invalidates native verification.");
                    }
                }
            }
            Console.WriteLine("PASS NativeTimeline: 31 easings, reverse seek, tied events, proxy isolation, live scroll/inherited endpoints, managed/native parity");
        }
        finally
        {
            Environment.SetEnvironmentVariable("KG_RUST_ENGINE", old);
        }
        static bool Close(double a, double b) =>
            a == b || (double.IsNaN(a) && double.IsNaN(b))
            || (double.IsFinite(a) && double.IsFinite(b) && Math.Abs(a - b) <= 1e-8 * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b))));
    }
}
