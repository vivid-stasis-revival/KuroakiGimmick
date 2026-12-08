using KuroakiGimmick.Core.Editing;

namespace KuroakiGimmick.Core;

internal static class MusicControlChecks
{
    internal static void Run()
    {
        int count = 0;
        void Check(bool value, string name)
        {
            if (!value) throw new InvalidDataException("Music control: " + name);
            count++;
        }
        void Near(double value, double expected, string name) => Check(Math.Abs(value - expected) < 1e-8, name);
        const string source = "!obj:obj_custom_gimmick\n-10,0,linear,1,430,!jumpto_beat,-1\n-0.05,0,linear,0,0.5,!playspeed,-1\n";
        Chart Parse(string text)
        {
            var chart = new Chart();
            HostCharts.ReplaceModsText(chart, text, "music.vsm");
            chart.Notes.Add(new(2, 3, 0, 2, new Dictionary<int, object> { [1] = 120d }));
            return chart;
        }
        var original = Parse(source.Replace("!jumpto_beat", "jumpto_beat").Replace("!playspeed", "playspeed"));
        var chart = Parse(source);
        var bpm = new BpmMap(chart, 60, 0);
        var map = new ChartPlaybackMap(chart, bpm, true);
        var baseline = new ChartPlaybackMap(original, bpm, true);
        Check(map.Controls.Count == 0 && !map.HasJumps, "commented rows produce no music controls");
        Near(map.RateAt(0), 1, "commented speed leaves playback unchanged");
        Near(map.Route(0, 600).ChartAt(0), 0, "commented jump leaves startup unchanged");
        Near(map.Route(0, 600).Duration, 600, "commented rows leave export duration unchanged");
        Near(baseline.RateAt(0), .5, "uncommented speed remains active");
        Near(baseline.Route(0, 600).ChartAt(0), 216, "uncommented jump remains active");
        Check(chart.Mods[0].Name == "!jumpto_beat" && chart.Mods[1].Name == "!playspeed", "evaluation preserves source names");
        Check(VsmDocument.FromText(source).Text == source, "editor preserves source text");
        chart.Mods.Add(new(700, 3, "linear", 0, 1, "!cover1", -1, 2));
        var timeline = HostTimeline.Create(chart, new ViewerProject { Bpm = 60, Profile = "core" }, 600);
        Check(!chart.Diagnostics.Any(d => d.Error || d.Message.Contains("Unsupported mod:")), "commented events do not report unsupported mods");
        Check(timeline.End == 600 && !timeline.Tracks.Keys.Any(k => k.Item1.StartsWith('!')),
            "commented non-music events neither create tracks nor extend the timeline");

        string root = Path.Combine(Path.GetTempPath(), "kg-music-controls-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "cgmk_config.json"), "{\"ENABLE_MUSIC_CONTROL\":false}");
            var disabledChart = original;
            var disabled = HostTimeline.Create(disabledChart, new ViewerProject { Gimmick = Path.Combine(root, "ENCORE.vsm"), Bpm = 60 }, 600);
            Check(disabled.MusicPlayback.Controls.Count == 0 && disabled.MusicPlayback.RateAt(0) == 1,
                "disabled music controls suppress both callbacks");
            Check(disabled.SourceNoOps.Count == 2 && !disabledChart.Diagnostics.Any(d => d.Message.Contains("Unsupported mod:")),
                "disabled controls retain source no-op reporting");
        }
        finally
        {
            Directory.Delete(root, true);
        }

        var invalidChart = Parse(source.Replace("1,430,!jumpto_beat", "1,-430,!jumpto_beat").Replace("0,0.5,!playspeed", "0,0,!playspeed"));
        var invalid = new ChartPlaybackMap(invalidChart, bpm, true);
        Check(invalidChart.Diagnostics.Count(d => d.Error) == 0 && !invalid.HasJumps,
            "commented controls skip validation");
        Near(invalid.Route(0, 10).Duration, 10, "commented invalid controls do not alter playback");
        Console.WriteLine("PASS music control: " + count + " checks");
    }
}
