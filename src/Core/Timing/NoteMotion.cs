// 将宿主 Timeline 的音符与图片时间偏移查询转发至公共 NoteMovement 公式。

namespace KuroakiGimmick.Core;

public static class NoteMotion
{
    public static double ScrollMultiplier(double scrollSpeed, double laneScroll, double velocity) =>
        NoteMovement.ScrollMultiplier(scrollSpeed, laneScroll, velocity);

    public static double FutureDistance(double alignment, double yOffset, double driven, double beatsPerSecond,
        double scroll, double wave, double boostTime, double boostDistance, bool custom) =>
        NoteMovement.FutureDistance(alignment, yOffset, driven, beatsPerSecond, scroll, wave, boostTime, boostDistance, custom);

    public static double X(Timeline t, double time, int lane, double distance) =>
        t.NoteX(time, lane, distance);

    public static double XFromValues(double beatAtTime, double distance, double xOffset, double beatMotion) =>
        NoteMovement.XFromValues(beatAtTime, distance, xOffset, beatMotion);

    public static double YFromScroll(double distance, double yOffset, double driven, double beatsPerSecond, double scroll, double wave) =>
        NoteMovement.YFromScroll(distance, yOffset, driven, beatsPerSecond, scroll, wave);

    public static double Y(Timeline t, double time, int lane, double distance) =>
        t.NoteY(time, lane, distance);
}
