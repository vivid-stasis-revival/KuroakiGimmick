using KuroakiGimmick.Graphics;

namespace KuroakiGimmick.Core;

internal static class NoteFeedbackChecks
{
    internal static void Run()
    {
        static void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidDataException("Note feedback: " + name);
        }
        var defaults = AppJson.Deserialize<ViewerSettings>("{}")!;
        Check(defaults.HitSoundFile == "" && defaults.LaneBeamOpacity == 0, "off for old settings");
        var chart = new Chart();
        void Add(double time, int type, int lane, double? end = null) =>
            chart.Notes.Add(new(time, type, lane, end ?? time, Note.EmptyExtra));
        Add(.1, 0, 0);
        Add(.1, 0, 3);
        Add(.102, 0, 1);
        Add(.4, 6, 2);
        Add(1, 2, 2, 2);
        Add(3, 1, 0);
        var bpm = new BpmMap(chart, 120, 0);
        var score = new ScoreState(chart, bpm);
        var sound = new NoteHitSound(new AudioData([.8f, .6f, .4f, .2f], 1000, 1), .5, true);
        var mixer = new NoteHitMixer(new(score), null, 0, sound);
        var pcm = new float[3200];
        mixer.Mix(pcm.AsSpan(0, 101), 0, 1000, 1);
        mixer.Mix(pcm.AsSpan(101), 101, 1000, 1);
        Check(pcm[99] == 0 && pcm[100] == .4f && pcm[101] == .3f && pcm[102] == .4f && pcm[106] == 0,
            "chord, block boundary and retrigger");
        Check(pcm[435] == 0 && pcm[1000] == .4f && pcm[1500] == .4f && pcm[2000] == .4f && pcm[3000] == .4f,
            "mine, head/tick/tail and wide");
        float[] seek = new float[8];
        mixer.Mix(seek, 103, 1000, 1);
        Check(seek.All(x => x == 0), "seek should not replay an earlier hit");
        Array.Clear(pcm);
        new NoteHitMixer(new(score), null, .01, sound with { HoldTicks = false }).Mix(pcm, 0, 1000, 1);
        Check(pcm[1010] == .4f && pcm[1510] == 0 && pcm[2010] == .4f, "tick switch and timeline offset");
        var index = new NoteIndex(chart.Notes, bpm);
        Span<(float Width, float Height)> beams = stackalloc (float, float)[4];
        SceneRenderer.SampleBeams(index, 1.03125, beams);
        Check(beams[2] == (1f, .875f), "cubic rise");
        SceneRenderer.SampleBeams(index, 1.9, beams);
        Check(beams[2] == (1f, 1f), "hold duration");
        SceneRenderer.SampleBeams(index, 2.125, beams);
        Check(beams[2] == (.125f, 1f), "release narrows over 250 ms");
        SceneRenderer.SampleBeams(index, 3.0625, beams);
        Check(beams[0].Width == 1 && beams[1].Width == 1 && beams[2].Width == 0, "wide mapping");
        SceneRenderer.SampleBeams(index, .5, beams);
        Check(beams[2].Width == 0, "no mine beam on reverse seek");

        var auto = new EnhanceAutoPlan(index, bpm, score);
        Check(!defaults.EnhanceAuto, "EnhanceAuto is opt-in");
        Check(auto.Mask(.105) == 11 && auto.Mask(.14) == 0 && auto.Mask(1.9) == 4 && auto.Mask(2) == 0,
            "independent keys, tap release and hold");
        Check(auto.Mask(3.01) is 1 or 2 && auto.Mask(.4) == 0, "one key per bumper, no mine press");
        var conflict = new Chart();
        void At(double t, int type, int lane, double? end = null) =>
            conflict.Notes.Add(new(t, type, lane, end ?? t, Note.EmptyExtra));
        At(0, 2, 0, .8); // key 0 held, bumper L must take 1
        At(.1, 1, 0);
        At(.2, 1, 0); At(.2, 1, 1); At(.2, 1, 2);
        At(.3, 0, 0); // break hold, hit chip, keep key down for .5 tick
        At(.4, 1, 1); At(.4, 6, 1); // avoid the mine
        At(.6, 1, 2); At(.61, 0, 2); // leave key 2 available
        At(1, 0, 2); At(1, 0, 2); // distinct downs inside the AC window
        At(1.2, 0, 3);
        var ideal = new ScoreState(conflict, bpm);
        var planned = new EnhanceAutoPlan(new NoteIndex(conflict.Notes, bpm), bpm, ideal);
        Check(planned.Mask(.101) == 3 && planned.Mask(.201) == 15, "hold and simultaneous bumper assignment");
        Check(planned.Mask(.401) == 5 && planned.Mask(.601) == 9 && planned.Mask(.615) == 13, "avoid mine and look ahead");
        Check(planned.MissCount == 0 && planned.Final.Count == ideal.NoteCount && planned.Final.Good == 1 &&
            planned.Last(.2995) is { Tier: 3, Nominal: .8 } && planned.Last(.501) is { Tier: 0, Hit.Kind: ScoreState.HitKind.HoldTick } &&
            planned.Combo(.501) > 0 && planned.Accuracy(1.21) < 100 && planned.At(.81) == planned.At(.79),
            "one GOOD on release, chip and recovered tick, no repeated tail at the end");
        Check(planned.Mask(.101) == 3 && planned.Mask(1.005) == 4, "reverse seek and repeated presses");
        Array.Clear(pcm);
        new NoteHitMixer(new(ideal, planned), null, 0, sound).Mix(pcm, 0, 1000, 1);
        Check(pcm[299] == .4f && pcm[300] == .4f && pcm[500] == .4f && pcm[800] == 0, "release, re-press and tick sounds without a second tail");
        CheckTimingWindows(bpm, sound);
        var reverse = new Chart();
        reverse.Notes.Add(new(2, 2, 1, .5, Note.EmptyExtra));
        var reverseIndex = new NoteIndex(reverse.Notes, bpm);
        var reverseScore = new ScoreState(reverse, bpm);
        var reversePlan = new EnhanceAutoPlan(reverseIndex, bpm, reverseScore);
        Check(reversePlan.PressCount == 1 && reversePlan.Mask(.5) == 0 && reversePlan.Mask(1.999) == 0 &&
            reversePlan.Mask(2) == 2 && reversePlan.Mask(2.04) == 0 && reversePlan.Combo(1.99) == 0 &&
            reversePlan.Final is { ACritical: 2, Count: 2 } && reversePlan.Combo(2) == 2, "reverse hold: tap at the later anchor");
        SceneRenderer.SampleBeams(reverseIndex, .51, beams);
        Check(beams[1].Width == 0, "reverse hold must not light the earlier end");
        SceneRenderer.SampleBeams(reverseIndex, 2.02, beams);
        Check(beams[1].Width == 1 && beams[1].Height > 0, "reverse hold uses a tap beam");
        foreach (var hits in new PlayedHits[] { new(reverseScore), new(reverseScore, reversePlan) })
        {
            Array.Clear(pcm);
            new NoteHitMixer(hits, null, 0, sound).Mix(pcm, 0, 1000, 1);
            Check(pcm[500] == 0 && pcm[2000] == .4f && pcm.Count(x => x != 0) == 4,
                "reverse hold: a single audible attack and no premature tail or ticks");
        }
        Console.WriteLine("PASS reverse hold: actual head, two judgements, one key edge, one sound and no early beam");
        Console.WriteLine("PASS EnhanceAuto: chord matching, mine avoidance, lookahead, hold conflicts, score, seek and hit sound");

        var temp = Directory.CreateTempSubdirectory("kg-hits-");
        try
        {
            string wav = Path.Combine(temp.FullName, "Two.WAV");
            NativeSequenceAudio.WriteFloatWave(wav, new AudioData([.125f, -.5f], 48000, 1));
            File.WriteAllText(Path.Combine(temp.FullName, "ignored.mp3"), "");
            File.WriteAllText(Path.Combine(temp.FullName, "Note 1.ogg"), "");
            Check(NoteHitSound.Files(temp.FullName).SequenceEqual(new[] { "Note 1.ogg", "Two.WAV" }), "file list");
            var decoded = NoteHitSound.Load(temp.FullName, "Two.WAV");
            Check(decoded.Rate == 48000 && Math.Abs(decoded.Samples[0] - .125f) < .0001, "WAV decode");
            string settings = Path.Combine(temp.FullName, "settings.json");
            File.WriteAllText(settings, """{"DjAuto":true}""");
            Check(ViewerSettings.Load(settings).EnhanceAuto, "migrate the previous autoplay preference");
            File.WriteAllText(settings, """{"DjAuto":true,"EnhanceAuto":false}""");
            Check(!ViewerSettings.Load(settings).EnhanceAuto, "explicit EnhanceAuto preference wins");
            new ViewerSettings { HitSoundFile = "Two.WAV", HitSoundVolume = .45, HitSoundHoldTicks = false,
                LaneBeamOpacity = .65, EnhanceAuto = true }.Persist(settings);
            var restored = ViewerSettings.Load(settings);
            Check(restored.HitSoundFile == "Two.WAV" && restored.HitSoundVolume == .45 && !restored.HitSoundHoldTicks &&
                restored.LaneBeamOpacity == .65 && restored.EnhanceAuto, "device preference persistence");
        }
        finally { temp.Delete(true); }
        Console.WriteLine("PASS note feedback: hit mix/retrigger/seek, hold ticks, beam timing, WAV, list and settings");
    }
    static void CheckTimingWindows(IBeatClock bpm, NoteHitSound sound)
    {
        static void Expect(bool ok, string reason)
        {
            if (!ok) throw new InvalidDataException("EnhanceAuto: " + reason);
        }
        foreach (int type in new[] { 0, 8 })
            foreach (var (ms, grade) in new[] { (-151, 4), (-150, 3), (-111, 3), (-110, 2), (-71, 2),
                (-70, 1), (-36, 1), (-35, 0), (35, 0), (36, 1), (70, 1), (71, 2), (110, 2), (111, 3),
                (150, 3), (151, 3), (199, 3), (200, 4) })
                Expect(EnhanceAutoPlan.Grade(type, ms / 1000d) == grade, $"type {type} at {ms} ms");
        Expect(EnhanceAutoPlan.Grade(1, -.2) == 0 && EnhanceAutoPlan.Grade(1, .199) == 0 &&
            EnhanceAutoPlan.Grade(2, -.150) == 0 && EnhanceAutoPlan.Grade(2, .150) == 4, "untimed bumper and hold windows");

        var chart = new Chart();
        void Add(double time, int type, int lane, double? end = null) =>
            chart.Notes.Add(new(time, type, lane, end ?? time, Note.EmptyExtra));
        void Pair(double start, double offset, int lane)
        {
            Add(start, 2, lane, start + 1.16);
            Add(start + offset, 0, lane);
        }
        Pair(0, .960, 0);    // earliest full tail at 1010 ms; first new down at 1011 ms
        Pair(1.5, .930, 1);
        Pair(3, .890, 2);
        Pair(4.5, .820, 3);  // late GOOD beyond 150 ms
        Pair(6, .300, 0);    // release and re-press before both pending ticks
        Add(7.5, 0, 3);
        Add(8, 0, 0); Add(8, 6, 0); // must go early, not late
        var perfect = new ScoreState(chart, bpm);
        EnhanceAutoPlan Make() => new(new NoteIndex(chart.Notes, bpm), bpm, perfect);
        var plan = Make();
        Expect(plan.Final is { ACritical: 22, Critical: 2, Great: 1, Good: 3, Miss: 0 } &&
            plan.Final.Count == perfect.NoteCount, "grades including recovered hold ticks, tails and mine");
        Expect(plan.Last(1.015) is { Tier: 1, Key: 0 } && plan.Last(2.515)?.Tier == 2 &&
            plan.Last(4.015)?.Tier == 3 && plan.Last(5.515)?.Tier == 3 && plan.Last(6.2995)?.Tier == 3 && plan.Last(6.51)?.Tier == 0 &&
            plan.Last(7.99) is { Tier: 1, Hit.Lead: > 35 }, "late and early timing recovery");
        Expect(plan.Combo(4.01) == plan.Combo(4.02) && plan.Combo(4.02) > 0 && plan.Combo(6.51) == plan.Combo(6.29) + 2,
            "GOOD holds combo and both chip and recovered tick count");
        Expect(plan.Final.Ex == 71 && Math.Abs(plan.Accuracy(9) - 2625d / 28) < 1e-7 &&
            Math.Abs(plan.CurrentScore(9) - 26.47 * perfect.NoteValue) < .001 &&
            Math.Abs(plan.MinusScore(9) - plan.CurrentScore(9)) < .001 &&
            Math.Abs(plan.Rolling(9, false) - plan.CurrentScore(9)) < .001 && plan.Rolling(9, true) == 71,
            "6222 score, EX, minus, accuracy and rolling numbers");
        var samples = new float[8200];
        new NoteHitMixer(new(perfect, plan), null, 0, sound).Mix(samples, 0, 1000, 1);
        Expect(samples[960] == 0 && samples[1011] == .4f && samples[2511] == .4f && samples[4011] == .4f &&
            samples[5511] == .4f && samples[6300] == .4f && samples[7964] == .4f && samples[8000] == 0,
            "audio follows actual press, not nominal time");
        Expect(plan.Mask(.96) == 1 && plan.Mask(1.0105) == 0 && plan.Mask(1.012) == 1 &&
            plan.Visibility(1, chart.Notes[1]).End > 1 && plan.Visibility(11, chart.Notes[11]).End < 8,
            "key release gap and note visibility");
        Expect(plan.Report(2.515).ToJsonString() == Make().Report(2.515).ToJsonString(), "repeatable after seeking");

        chart.Notes.Clear();
        Add(0, 2, 0, 2); Add(0, 2, 2, 2);
        Add(.2, 1, 0); Add(.2, 8, 1);
        var chord = new EnhanceAutoPlan(new NoteIndex(chart.Notes, bpm), bpm, new ScoreState(chart, bpm));
        Expect(chord.MissCount == 0 && chord.PressCount == 3 && chord.Mask(.21) == 7,
            "shared physical edge on adjacent bumpers");
        chart.Notes.Clear();
        Add(0, 2, 0, 1.8);
        Add(.5, 6, 0);
        var interrupted = new EnhanceAutoPlan(new NoteIndex(chart.Notes, bpm), bpm, new ScoreState(chart, bpm));
        var window = interrupted.Visibility(0, chart.Notes[0]);
        Expect(Math.Abs(window.DimAt - .465) < 1e-9 && window.End == 1.8 &&
            interrupted.Mask(.49) == 0 && interrupted.Mask(.54) == 1 &&
            interrupted.Last(.54) is { Tier: 0, Nominal: .5, Hit.Kind: ScoreState.HitKind.HoldTick } &&
            interrupted.Last(.54)?.Time > .535 && interrupted.Final is { Good: 1, Miss: 0, Count: 6 },
            "mine interrupts hold: dim and replay pending tick only on re-press");
        for (int i = 1; i <= 4; i++) Add(.5 + i * .06, 6, 0);
        var blocked = new EnhanceAutoPlan(new NoteIndex(chart.Notes, bpm), bpm, new ScoreState(chart, bpm));
        Expect(blocked.Last(.701) is { Tier: 4, Nominal: .5 } && blocked.Combo(.701) == 0 &&
            blocked.Last(1.01) is { Tier: 0, Nominal: 1 } && blocked.Final is { Good: 1, Miss: 1 },
            "200ms timeout loses one piece, later ticks remain playable");
        Array.Clear(samples);
        new NoteHitMixer(new(new ScoreState(chart, bpm), blocked), null, 0, sound).Mix(samples, 0, 1000, 1);
        Expect(samples[500] == 0 && samples[700] == 0 && samples[1000] == .4f, "missed tick stays silent");

        // Unraveling Stasis ENCORE: K3 is in tail grace but K4 is free.
        foreach (int type in new[] { 1, 8 })
        {
            chart.Notes.Clear();
            Add(141.12108, 2, 2, 141.390);
            Add(141.12108, 2, 1, 141.390);
            Add(141.25561, type, 2);
            Add(141.4574, 0, 2);
            var nested = new EnhanceAutoPlan(new NoteIndex(chart.Notes, bpm), bpm, new ScoreState(chart, bpm));
            Expect(nested.Last(141.27) is { Key: 3, Tier: 0 } && nested.Mask(141.27) == 14 &&
                nested.Mask(141.30) == 6 && nested.Key(2, 141.30).Start == 141.12108 &&
                nested.Visibility(0, chart.Notes[0]).End == 141.390 &&
                nested.Combo(141.27) == 3 && nested.Combo(141.39) == 5 && nested.Final.ACritical == 6,
                $"bumper {type} should use the free key without judging a hold tail early");
        }
        // Unraveling ENCORE B495: four pairs followed by two left bumpers.
        double[] rollTimes = [133.18384, 133.25113, 133.31839, 133.38566, 133.45290, 133.52019];
        chart.Notes.Clear();
        for (int i = 0; i < rollTimes.Length; i++)
        {
            if (i < 4) Add(rollTimes[i], 1, 2);
            Add(rollTimes[i], 1, 0);
        }
        var roll = new EnhanceAutoPlan(new NoteIndex(chart.Notes, bpm), bpm, new ScoreState(chart, bpm));
        Expect(roll.Final.ACritical == 10 && roll.PressCount == 10, "double bumper roll counts");
        for (int i = rollTimes.Length - 1; i >= 0; i--)
            Expect(roll.Mask(rollTimes[i] + .005) == ((i < 4 ? 5 : 1) << (i % 2)),
                $"independent bumper alternation on reverse seek at {rollTimes[i]}");
        chart.Notes.Clear();
        Add(0, 8, 1); Add(.067, 1, 1); Add(.134, 8, 1);
        var middle = new EnhanceAutoPlan(new NoteIndex(chart.Notes, bpm), bpm, new ScoreState(chart, bpm));
        Expect(middle.Mask(.005) == 2 && middle.Mask(.072) == 4 && middle.Mask(.139) == 2,
            "middle timing and ordinary bumpers alternate together");
        Console.WriteLine("PASS EnhanceAuto windows: 6222 boundaries, early/late, grade weights, combo, audio, visibility, replay, bumper rolls");
    }
}
