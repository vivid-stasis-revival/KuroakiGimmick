// 测量精灵字体，绘制独立于 application proxy 的固定连击和判定 HUD。

using System.Globalization;
using KenomaGMK.Graphics.Scene;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

// 对应 o_combodisplay、o_judgement_ingame 与 obj_judgement_display 三个独立对象。
// 它们在原版里各自带状态（补间进度、上次判定、淡出计时），这里统一改写成"距上次判定多久"的闭式，
// 因为预览要支持拖时间轴：任何跨帧累加的量在跳转后都会停在错误的位置。
public sealed partial class GameUiRenderer
{
    /// <summary>原版 font_add_sprite(sp_combofont_newer, 32, true, -7)：首帧对应空格，字距是负的，字形描边有意互相压边。</summary>
    const string ComboFont = "sp_combofont_newer";
    const int ComboFirstChar = GameplayHudLayout.FirstGlyph;
    GameUiAssets.Sprite? ComboAtlas => current?.Data?.Sprites.GetValueOrDefault(ComboFont);

    readonly struct HudSink(GameUiRenderer owner, Session session, string font, double time) : IGameplayHudSink
    {
        public void Sprite(string name, int frame, float x, float y, double alpha, float scale, uint rgb) =>
            owner.Sprite(name, frame, x, y, Color.Hex(rgb).Alpha(alpha), scale);

        public void Text(string text, float x, float y, uint rgb, double alpha, bool centered, bool credits)
        {
            var color = Color.Hex(rgb).Alpha(alpha);
            owner.Text(credits ? "fnt_credits" : font, text, x, y, color, color, centered);
        }

        public void Overlay(bool footer, double alpha)
        {
            owner.canvas.Clip(footer ? new Rect(0, GameplayFooterY, 320, 180 - GameplayFooterY)
                : new Rect(0, 0, 320, GameplayFooterY));
            owner.Sprite("sp_gameplayoverlay2024", 0, 0, 0, Color.White.Alpha(alpha));
            owner.canvas.Clip(null);
        }

        public void Title(float x, float y, double alpha)
        {
            var info = session.Song;
            owner.Text(font, info.Name, x, y, Color.Hex(0xFF006E).Alpha(alpha), Color.Hex(0xD800FF).Alpha(alpha));
            if (info.Artist.Length == 0) return;
            var white = Color.White.Alpha(alpha);
            owner.Text(font, "/", x + owner.Width(font, info.Name + " "), y, white, white);
            owner.Text(font, info.Artist, x + owner.Width(font, info.Name + " / "), y,
                Color.Hex(0xB200FF).Alpha(alpha), Color.Hex(0x1F1FFF).Alpha(alpha));
        }

        public void CustomBadge(float x, float y, double alpha) =>
            owner.DrawBadge(session.Song.DifficultyFrame, session.Song.Level, x, y, 1, alpha, font, time);

        public void LegacyDigits(string text, float x, float y) => owner.LegacyDigits(LegacyCombo, text, x, y, 0, 1);
        public void Graph(int y) => throw new NotSupportedException("No replay timing samples in preview");

        public void Digit(int frame, float x, float y)
        {
            var atlas = owner.ComboAtlas!;
            var b = atlas.Bounds![frame];
            owner.canvas.Quad(owner.Image(atlas.Frames[frame]), new(x, y + b[1] - atlas.OriginY, b[2], b[3]), Color.White,
                new(b[0] / (float)atlas.Width, b[1] / (float)atlas.Height, b[2] / (float)atlas.Width, b[3] / (float)atlas.Height));
        }
    }

    /// <summary>原版 o_combodisplay 的 event_user(2)：顶部大号数字按 op_minusscore 切换内容。</summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    /// <returns>按当前 HUD 模式生成的顶部计数文本。</returns>
    public static string ComboText(Session session, double time) =>
        NativeHudCounter.At(session.Timeline, time)?.Text ?? StandardComboText(session, time);

    static string StandardComboText(Session session, double time)
    {
        var score = session.Score;
        var plan = session.EnhanceAuto;
        return session.Project.GameUiCombo switch
        {
            1 => session.PlayedCombo(time).ToString(CultureInfo.InvariantCulture),
            2 => (plan?.At(time).Ex ?? score.GameScore(time)).ToString(CultureInfo.InvariantCulture),
            3 => Whole(plan?.CurrentScore(time) ?? score.CurrentScore(time)),
            4 => Whole(plan?.MinusScore(time) ?? ScoreState.MaxScore),
            // string_format(value, 3, 2) 的整数位补空格，而 100 本来就是三位，结果就是 "100.00"。
            5 => (plan?.Accuracy(time) ?? ScoreState.Accuracy).ToString("0.00", CultureInfo.InvariantCulture) + "%",
            _ => ""
        };
    }

    /// <summary>原版 string(round(x))：GameMaker 的 round 在 .5 处取偶，与 Math.Round 的默认行为一致。</summary>
    static string Whole(double value) => GameplayHudLayout.Whole(value);
    /// <summary>
    /// 每次判定时从连击数两侧向外喷的钻尘落点：原版 160 ± (string_width(combo_text) / 2 + 6)。
    /// 粒子本身由 SceneRenderer 画（钻尘纹理在那边），这里只负责把宽度算出来；数字不显示时返回 null。
    /// </summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    /// <returns>可见连击区域的粒子偏移，不显示时为 null。</returns>
    public float? ComboDustOffset(Session session, double time)
    {
        Use(session.GameUi);
        if (!session.Project.GameUiEnabled || session.Project.GameUiCombo <= 0 || current?.Data == null
            || session.Timeline.Get("hide_combo", time) != 0)
        {
            return null;
        }
        string text = ComboText(session, time);
        return GameplayHudRenderer.Measure(text, ComboAtlas?.Bounds, out _) is { } advance
            ? (float)GameplayHudLayout.DustOffset(advance) : null;
    }
}
