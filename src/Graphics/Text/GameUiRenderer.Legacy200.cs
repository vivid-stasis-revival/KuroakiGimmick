using System.Globalization;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class GameUiRenderer
{
    const string LegacyCombo = "sp_lg_combofont";
    const string LegacyAcc = "sp_scorefont_acc_new";
    const string LegacyEx = "sp_scorefont_ex_new";
    readonly Dictionary<(string Sprite, int Frame), Texture?> legacyTextures = [];

    static bool LegacyHud(Session session, double time) =>
        session.Timeline.LegacyUiAt(time) && Legacy200Assets.Available;

    string LegacyFont => current!.Data!.Fonts.ContainsKey("fnt_phosphor") ? "fnt_phosphor" : "fnt_monacovs";

    // The CGM extension supplies combo sprites. The original score fonts and shell
    // may instead be present in an expanded GameUI pack. Cache missing frames too.
    Texture? LegacyImage(string sprite, int frame)
    {
        if (current!.Data!.Sprites.TryGetValue(sprite, out var declaration) &&
            (uint)frame < (uint)declaration.Frames.Count)
            return Image(declaration.Frames[frame]);
        var key = (sprite, frame);
        if (!legacyTextures.TryGetValue(key, out var image))
            legacyTextures[key] = image = Legacy200Assets.TryLoad(canvas.Gpu, sprite, frame);
        return image;
    }

    // cgm_legacy200_draw_sprite_text: only numeric HUD characters, including
    // accuracy punctuation. The old score and combo sheets share digit bounds.
    static (int X, int Y, int W, int H) LegacyGlyph(char c) => c switch
    {
        '1' => (13, 10, 7, 11),
        >= '0' and <= '9' => (12, 10, 9, 11),
        '%' => (11, 10, 12, 11),
        '-' => (13, 13, 7, 5),
        '.' => (14, 16, 1, 2),
        ' ' => (13, 16, 2, 1),
        _ => default
    };

    void LegacyDigits(string sprite, string text, float centerX, float y, int spacing, double alpha)
    {
        int width = 0;
        foreach (var c in text) width += LegacyGlyph(c).W + spacing;
        float x = centerX - Math.Max(0, width - spacing) * .5f;
        foreach (var c in text)
        {
            var b = LegacyGlyph(c);
            if (b.W == 0) continue;
            if (c != ' ')
            {
                int frame = c - ComboFirstChar;
                var image = LegacyImage(sprite, frame);
                var color = Color.White;
                if (image == null && sprite != LegacyCombo)
                {
                    // Older GameUI packs omit the two stock sprite fonts.
                    image = LegacyImage(LegacyCombo, frame);
                    color = Color.Hex(sprite == LegacyAcc ? 0xFFBFE9u : 0xABDFFFu);
                }
                if (image != null)
                {
                    // Support full 32x32 source frames and tightly cropped exports.
                    Rect uv = image.Width == b.W && image.Height == b.H ? new(0, 0, 1, 1)
                        : new(b.X / (float)image.Width, b.Y / (float)image.Height,
                            b.W / (float)image.Width, b.H / (float)image.Height);
                    canvas.Quad(image, new(x, y - 1 + b.Y, b.W, b.H), color.Alpha(alpha), uv);
                }
            }
            x += b.W + spacing;
        }
    }

    void DrawLegacyProxyHud(Session session, double time, double alpha)
    {
        var white = Color.White.Alpha(alpha);
        var black = Color.Hex(0).Alpha(alpha);
        var font = LegacyFont;
        var p = session.Project;
        if (LegacyImage("sp_gameplayoverlay", 0) is { } shell)
        {
            canvas.Clip(new(0, 0, 320, GameplayFooterY));
            canvas.Quad(shell, new(0, 0, 320, 180), white);
            canvas.Clip(null);
        }
        else
        {
            // Stock artwork is not part of the CGM patch. Retain its 320x180
            // geometry and leave the lower lane area visible through row 164.
            canvas.Fill(new(113, 0, 1, 164), black);
            canvas.Fill(new(207, 0, 1, 164), black);
            canvas.Fill(new(0, 164, 114, 1), black);
            canvas.Fill(new(207, 164, 113, 1), black);
            canvas.Fill(new(0, 1, 76, 15), black);
            canvas.Fill(new(0, 2, 35, 13), white);
            Text(font, "PAUSE", 3, 4, black, black);
            if (p.GameUiScore || p.GameUiExScore)
            {
                var pink = Color.Hex(0xFF006E).Alpha(alpha);
                var cyan = Color.Hex(0x00FFFF).Alpha(alpha);
                canvas.Fill(new(249, 1, 71, 37), black);
                canvas.Fill(new(250, 2, 70, 1), pink);
                canvas.Fill(new(250, 3, 1, 5), pink);
                canvas.QuadGradient(canvas.White, new(250, 8, 1, 23), pink, cyan, new(0, 0, 1, 1));
                canvas.Fill(new(250, 31, 1, 5), cyan);
                canvas.Fill(new(250, 36, 70, 1), cyan);
            }
        }
        // Legacy scores use the current judgements, not the modern rolling display.
        if (p.GameUiScore)
            LegacyDigits(LegacyAcc, Whole(session.EnhanceAuto?.CurrentScore(time) ?? session.Score.CurrentScore(time)),
                284, -3, -2, alpha);
        if (p.GameUiExScore)
            LegacyDigits(LegacyEx, Whole(session.EnhanceAuto?.At(time).Ex ?? session.Score.GameScore(time)),
                284, 13, -2, alpha);
        Text(font, "Escape", 38, 4, white, white);
    }

    void DrawLegacyFixedHud(Session session, double time, double alpha)
    {
        var white = Color.White.Alpha(alpha);
        var black = Color.Hex(0).Alpha(alpha);
        var font = LegacyFont;
        var song = session.Song;
        var footer = new Rect(0, GameplayFooterY, 320, 180 - GameplayFooterY);
        if (LegacyImage("sp_gameplayoverlay", 0) is { } shell)
        {
            canvas.Clip(footer);
            canvas.Quad(shell, new(0, 0, 320, 180), white);
            canvas.Clip(null);
        }
        else canvas.Fill(footer, white);
        Text(font, song.Name, 3, 168, black, black);

        // SongMetadata already resolves Backstage and Boundary Shatter aliases.
        var color = (song.DifficultyFrame switch
        {
            0 => Color.GameMaker(2227968),
            1 => Color.GameMaker(16749568),
            2 => Color.GameMaker(255),
            3 => Color.GameMaker(16711858),
            5 => Color.Hex(0xFF006E),
            _ => Color.GameMaker(8421504)
        }).Alpha(alpha);
        string level = "Level " + (song.Level == "17+++" ? AnimatedDifficultyFrame(time).ToString(CultureInfo.InvariantCulture) : song.Level);
        float width = Width(font, level), x = 312 - width;
        canvas.Fill(new(x, 154, 320 - x, 10), color);
        canvas.Fill(new(x, 153, 320 - x, 1), white);
        canvas.Fill(new(x - 1, 153, 1, 11), white);
        Text(font, level, 317 - width, 155, white, white);
        canvas.Fill(new(x - 1, 152, 321 - x, 1), black);
        canvas.Fill(new(x - 2, 152, 1, 11), black);
        if (x > 208)
        {
            canvas.Fill(new(208, 164, 112, 1), color);
            canvas.Fill(new(208, 163, x - 209, 1), white);
            canvas.Fill(new(208, 162, Math.Max(0, x - 210), 1), black);
        }
        else
        {
            canvas.Fill(new(x, 164, 320 - x, 1), color);
            canvas.Fill(new(x - 1, 164, 1, 1), white);
            canvas.Fill(new(x - 2, 163, 1, 2), black);
        }
    }
}
