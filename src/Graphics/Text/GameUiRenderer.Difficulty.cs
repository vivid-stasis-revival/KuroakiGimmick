using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class GameUiRenderer
{
    /// <summary>
    /// 等级文字到数字精灵帧号。0-18 是普通等级，"9+" 到 "17+" 接在其后，因此带加号的映射为 plus+10；
    /// 认不出的写法返回 -1。
    /// </summary>
    /// <param name="level">等级文字。</param>
    /// <returns>对应的原版数字帧，不支持时返回 -1。</returns>
    public static int DifficultyNumberFrame(string? level)
    {
        if (string.IsNullOrEmpty(level))
        {
            return -1;
        }
        if (level.EndsWith('+') && int.TryParse(level.AsSpan(0, level.Length - 1), out int plus) && plus is >= 9 and <= 17)
        {
            return plus + 10;
        }
        return int.TryParse(level, out int number) && number is >= 0 and <= 18 ? number : -1;
    }

    // cc Draw_0: 17+++ 每帧 irandom(25)。按时间取样，预览、回拖及分段导出保持一致。
    internal static int AnimatedDifficultyFrame(double time)
    {
        uint tick = unchecked((uint)(long)Math.Floor(time * 60));
        uint hash = unchecked((tick + 1) * 0x9e3779b9u);
        hash = unchecked((hash ^ (hash >> 16)) * 0x85ebca6bu);
        return (int)((hash ^ (hash >> 13)) % 26);
    }

    /// <summary>信息卡与游玩 HUD 使用同一套精灵。静态卡片上特殊文字保留原文，由调用方排版。</summary>
    public bool DrawDifficultyBadge(Session session, string level, float x, float y, float scale)
    {
        Use(session.GameUi);
        return DrawBadge(session.Song.DifficultyFrame, level, x, y, scale, 1, null, 0);
    }

    internal static int ComposedLevelWidth(string level)
    {
        // 取原版 14×6 精灵最右侧的单字：1 宽 4，其余宽 5，9+ 的加号宽 3。
        if (level.Length is 0 or > 5) return 0;
        int digits = level.Length - (level.EndsWith('+') ? 1 : 0);
        if (digits is < 1 or > 4) return 0;
        int width = digits - 1 + (digits == level.Length ? 0 : 4);
        for (int i = 0; i < digits; i++)
        {
            if (!char.IsAsciiDigit(level[i])) return 0;
            width += level[i] == '1' ? 4 : 5;
        }
        return width;
    }

    bool DrawBadge(int frame, string level, float x, float y, float scale, double alpha, string? font, double time)
    {
        if (current?.Data == null || !current.Data.Sprites.ContainsKey("sp_newdifficultyindicator") ||
            !current.Data.Sprites.TryGetValue("sp_newdifficultynumbers", out var numbers)) return false;

        int number = level == "17+++" && font != null ? AnimatedDifficultyFrame(time) : DifficultyNumberFrame(level);
        bool exact = number >= 0 && number < numbers.Frames.Count;
        int width = !exact && numbers is { Width: 14, Height: 6, Frames.Count: >= 20 }
            ? ComposedLevelWidth(level) : 0;
        if (!exact && width == 0 && font == null) return false;

        var white = Color.White.Alpha(alpha);
        var shadow = Color.Hex(0).Alpha(.3 * alpha);
        Sprite("sp_newdifficultyindicator", frame, x, y, white, scale);
        Sprite("sp_newdifficultylevel", frame, x + 4 * scale, y + 4 * scale, shadow, scale);
        Sprite("sp_newdifficultylevel", frame, x + 3 * scale, y + 3 * scale, white, scale);
        if (exact)
        {
            Sprite("sp_newdifficultynumbers", number, x + 27 * scale, y + 3 * scale, shadow, scale);
            Sprite("sp_newdifficultynumbers", number, x + 26 * scale, y + 2 * scale, white, scale);
        }
        else if (width > 0)
        {
            // 等级区 [25,41)，保留一像素阴影。0 帧为空白，数字 0 从 10 帧裁取。
            float sx = scale * Math.Min(1f, 16f / width);
            float left = x + (width <= 15 ? 40 : 41) * scale - width * sx;
            for (int pass = 0; pass < 2; pass++)
            {
                float offset = pass == 0 ? scale : 0;
                float pen = left + offset;
                foreach (char digit in level)
                {
                    int index = digit switch { '0' => 10, '+' => 19, _ => digit - '0' };
                    int w = digit switch { '1' => 4, '+' => 3, _ => 5 };
                    canvas.Quad(Image(numbers.Frames[index]), new(pen, y + 2 * scale + offset, w * sx, 6 * scale),
                        pass == 0 ? shadow : white, new Rect((14 - w) / 14f, 0, w / 14f, 1));
                    pen += (w + 1) * sx;
                }
            }
        }
        else
        {
            Text(font!, level, x + 26 * scale, y + scale, white, white, scale: scale, maxWidth: 16 * scale);
        }
        return true;
    }
}
