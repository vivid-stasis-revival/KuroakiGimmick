namespace KuroakiGimmick.Core.Editing;

/// <summary>只在编辑器选取吸附目标时修正毫秒谱的拍位，不改音符、手填数值或已有 VSM。</summary>
internal static class TimelineSnap
{
    // 磁吸命中后按拍位量化，不再用毫秒阈值决定是否退回原始时间。
    internal static double NoteTarget(double beat)
    {
        // 1/16 和 1/12 的并集覆盖全部二分、三分档；不要用 1/48 引入额外细分。
        double straight = Math.Round(beat * 16) / 16;
        double triplet = Math.Round(beat * 12) / 12;
        return Math.Abs(beat - straight) <= Math.Abs(beat - triplet) ? straight : triplet;
    }

    internal static double Resolve(double beat, double step, double pixelsPerBeat, IBeatClock map, NoteIndex? magnet)
    {
        if (magnet?.NearestBeat(beat, map) is double note && Math.Abs(note - beat) * pixelsPerBeat <= 10)
            return VsmDocument.Canonical(NoteTarget(note));
        return VsmDocument.Canonical(step > 0 ? Math.Round(beat / step) * step : beat);
    }
}
