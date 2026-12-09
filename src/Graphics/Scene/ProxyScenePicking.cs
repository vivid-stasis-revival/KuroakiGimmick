using System.Numerics;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

internal static class ProxyScenePicking
{
    internal enum Intent
    {
        Pass, Reserve, Pick
    }

    // 拾取独立于 SDL 事件联合体与 GPU 资源，以便无显示环境也能检查输入优先级；画布、拖动及 HUD 由调用方另行判断。
    internal static Intent Resolve(bool gridActive, bool forceProxy, int clicks, bool authorObjectHit)
    {
        if (!gridActive) return Intent.Pass;
        if (clicks < 2) return forceProxy ? Intent.Reserve : Intent.Pass;
        return authorObjectHit && !forceProxy ? Intent.Pass : Intent.Pick;
    }

    internal static int? Pick(Timeline timeline, double time, bool custom, int count, Vector2 logical, int? onlyProxy = null) =>
        KenomaGMK.Graphics.Scene.ProxyEffectFrame.Pick(
            count,
            timeline.Native?.Data?.ProxyMode00 == true,
            custom,
            timeline.DegreeProxyTilt,
            timeline.Get("rotdir", time),
            (p, name) => timeline.Get(name, time, p),
            logical,
            onlyProxy);
}
