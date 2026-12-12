using System.Text.Json.Nodes;

namespace KuroakiGimmick.Core;

// 只读事件表。按实际触发时刻做前缀统计，拖动、音频回调和多个导出线程可以共享。
internal sealed partial class EnhanceAutoPlan
{
    internal readonly record struct Result(ScoreState.Hit Hit, int Tier, int Key, double Nominal, int Order)
    {
        internal double Time => Hit.Time;
    }

    internal readonly record struct Totals(int ACritical, int Critical, int Great, int Good, int Miss, int Combo)
    {
        internal int Count => ACritical + Critical + Great + Good + Miss;
        internal long Ex => 3L * ACritical + 2L * Critical + Great;
        internal double Points => 1.01 * ACritical + Critical + .75 * Great + .5 * Good;
        internal double Accuracy => Count == 0 ? 100 : (100d * (ACritical + Critical) + 75d * Great + 50d * Good) / Count;
        internal Totals Add(int tier) => tier switch
        {
            0 => this with { ACritical = ACritical + 1, Combo = Combo + 1 },
            1 => this with { Critical = Critical + 1, Combo = Combo + 1 },
            2 => this with { Great = Great + 1, Combo = Combo + 1 },
            3 => this with { Good = Good + 1 }, // GOOD 不增加连击，也不断连。
            _ => this with { Miss = Miss + 1, Combo = 0 }
        };
    }

    readonly record struct Checkpoint(Totals Counts, double Score, double Ex);
    readonly List<Result> results;
    readonly Checkpoint[] totals;
    internal Result? Worst { get; }
    internal Totals Final => totals[^1].Counts;
    internal int MissCount => Final.Miss;
    int IndexAt(double time) => SortedSearch.UpperBound(results, time, static r => r.Time);
    internal Totals At(double time) => totals[IndexAt(time)].Counts;
    internal Result? Last(double time)
    {
        int i = IndexAt(time);
        return i > 0 ? results[i - 1] : null;
    }
    internal double? LastJudgement(double time) => Last(time)?.Time;
    internal long Combo(double time) => At(time).Combo;
    internal double Accuracy(double time) => At(time).Accuracy;
    internal double CurrentScore(double time) => At(time).Points * noteValue;
    internal double MinusScore(double time)
    {
        var s = At(time);
        return ScoreState.MaxScore - (1.01 * s.Count - s.Points) * noteValue;
    }

    readonly double noteValue, rollRate;
    Checkpoint[] BuildResults(List<Result> events)
    {
        events.Sort(static (a, b) =>
        {
            int c = a.Time.CompareTo(b.Time);
            if (c == 0) c = a.Hit.Lane.CompareTo(b.Hit.Lane);
            return c == 0 ? a.Order.CompareTo(b.Order) : c;
        });
        var prefix = new Checkpoint[events.Count + 1];
        for (int i = 0; i < events.Count; i++)
        {
            var p = prefix[i];
            double dt = i == 0 ? 0 : events[i].Time - events[i - 1].Time;
            prefix[i + 1] = new(p.Counts.Add(events[i].Tier),
                Math.Min(p.Counts.Points * noteValue, p.Score + dt * rollRate),
                Math.Min(p.Counts.Ex, p.Ex + dt * 60));
        }
        return prefix;
    }

    internal double Rolling(double time, bool ex)
    {
        int i = IndexAt(time);
        if (i == 0) return 0;
        double dt = time - results[i - 1].Time;
        var p = totals[i];
        return ex ? Math.Min(p.Counts.Ex, p.Ex + dt * 60) :
            Math.Min(p.Counts.Points * noteValue, p.Score + dt * rollRate);
    }

    internal IEnumerable<(ScoreState.Hit Hit, int Tier)> HitsBetween(double from, double to, bool holdTicks)
    {
        int start = SortedSearch.LowerBound(results, from, static r => r.Time);
        for (int i = start; i < results.Count && results[i].Time <= to; i++)
        {
            var r = results[i];
            if (r.Tier < 4 && (holdTicks || r.Hit.Kind != ScoreState.HitKind.HoldTick))
                yield return (r.Hit, r.Tier);
        }
    }

    internal static readonly string[] TierNames = ["A.CRITICAL", "CRITICAL", "GREAT", "GOOD", "FAILED"];

    internal JsonObject Report(double? time)
    {
        var issues = new JsonArray();
        foreach (var r in results)
        {
            if (r.Tier == 0) continue;
            if (issues.Count == 256) break;
            issues.Add(new JsonObject
            {
                ["noteIndex"] = r.Order, ["lane"] = r.Hit.Lane, ["key"] = r.Key < 0 ? null : r.Key,
                ["noteMs"] = Math.Round(r.Nominal * 1000, 4), ["judgedMs"] = Math.Round(r.Time * 1000, 4),
                ["offsetMs"] = r.Key < 0 ? null : Math.Round((r.Time - r.Nominal) * 1000, 4),
                ["grade"] = TierNames[r.Tier]
            });
        }
        return new JsonObject
        {
            ["aCritical"] = Final.ACritical, ["critical"] = Final.Critical, ["great"] = Final.Great,
            ["good"] = Final.Good, ["miss"] = Final.Miss,
            ["lastGrade"] = time is double at && Last(at) is { } last ? TierNames[last.Tier] : null,
            ["issues"] = issues, ["truncated"] = Final.Count - Final.ACritical > issues.Count
        };
    }
}

/// <summary>预览、导出和音效共用同一批实际命中事件。关闭模拟时仍走公共的压缩判定流。</summary>
internal readonly record struct PlayedHits(ScoreState Perfect, EnhanceAutoPlan? Plan = null)
{
    internal IEnumerable<(ScoreState.Hit Hit, int Tier)> HitsBetween(double from, double to, bool holdTicks = true,
        bool preview = false, int layers = DensePreview.DefaultStackLayers)
    {
        if (Plan != null) return Plan.HitsBetween(from, to, holdTicks);
        return Perfect.HitsBetween(from, to, holdTicks, preview, layers).Select(static h => (h, ScoreState.Tier));
    }
}
