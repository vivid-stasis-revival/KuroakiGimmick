namespace KuroakiGimmick.Core.Editing;

/// <summary>只在编辑器选取吸附目标时修正毫秒谱的拍位，不改音符、手填数值或已有 VSM。</summary>
internal static class TimelineSnap
{
    // VSC 按毫秒记录音符和变速点。允许少量累计误差，但在高速段不能把整个细分拍吞掉。
    const double MaxTimeError = .003;
    const double MaxBeatError = 1.0 / 64;

    internal static double NoteTarget(double beat, IBeatClock map)
    {
        // 音符磁吸可以落在当前粗网格之间。1/16 和 1/12 的并集覆盖编辑器全部二分、三分档。
        double straight = Math.Round(beat * 16) / 16;
        double triplet = Math.Round(beat * 12) / 12;
        double grid = Math.Abs(beat - straight) <= Math.Abs(beat - triplet) ? straight : triplet;
        return Math.Abs(beat - grid) <= MaxBeatError && Math.Abs(map.Time(grid) - map.Time(beat)) <= MaxTimeError
            ? grid : beat;
    }

    internal static double Resolve(double beat, double step, double pixelsPerBeat, IBeatClock map, NoteIndex? magnet)
    {
        if (magnet?.NearestBeat(beat, map) is double note && Math.Abs(note - beat) * pixelsPerBeat <= 10)
            return VsmDocument.Canonical(step > 0 ? NoteTarget(note, map) : note);
        return VsmDocument.Canonical(step > 0 ? Math.Round(beat / step) * step : beat);
    }
}
