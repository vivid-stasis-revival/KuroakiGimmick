using System.Text.RegularExpressions;
using KuroakiGimmick.Core.Documentation;

namespace KuroakiGimmick.Core.Editing;

/// <summary>mod 选择器与文档右键菜单共用的一套校验与事件构造，两处入口必须走同一份规则，否则同一操作会写出不同的事件。</summary>
internal static class GimmickAuthoring
{
    static VsmReference.Entry Cgmk(string name, string summary) => new()
    {
        Id = "cgmk." + name, Name = name, Kind = "mod", Scope = "custom", Category = "CGMK 1.15", Summary = summary
    };

    static readonly VsmReference.Entry[] extraGimmicks =
    [
        Cgmk("drawstop", "隐藏距判定线小于该毫秒距离的来袭音符（含 VSV 和纵向偏移）。"),
        Cgmk("df_grid_col", "立即设置网格颜色，value2 为 RGB 整数。"),
        Cgmk("slash_anycol_new", "一次生成 value1 条斩击，value2 为 RGB 或 _ 继承 set_slash_col。"),
        Cgmk("fx_inv", "反色强度，0 原色、1 反色。"),
        Cgmk("cosp", "纵向余弦波周期，默认 1，0 禁用。"),
        Cgmk("slash_anycol_close_time", "彩色斩击收束秒数，生成时采样。"),
        Cgmk("lr_slash_close_time", "侧边斩击收束秒数，生成时采样。"),
        Cgmk("lr_slash_col", "侧边斩击颜色，RGB 整数。"),
        Cgmk("fx_crt", "≥1 开启 CRT，要求 ENABLE_NON_BASE_FX。"),
        Cgmk("fx_crt_tube", "显像管遮罩，默认 0.2。"),
        Cgmk("fx_crt_scanline", "扫描线，默认 0.75。"),
        Cgmk("fx_crt_noise", "噪声，默认 0。"),
        Cgmk("fx_crt_chromatic", "色散，默认 0.1。"),
        Cgmk("fx_crt_distortion", "复合信号畸变，默认 0.07。"),
        Cgmk("fx_crt_bleeding", "色溢，默认 0.1。"),
        Cgmk("fx_crt_sharpness", "锐度，默认 0。"),
        Cgmk("fx_crt_dirt", "污渍，默认 0。"),
        new() { Id = "cgmk.changeskin", Kind = "mod", Name = "changeskin", Scope = "custom",
            Category = "CGMK 1.14.2 / Legacy200", Summary = "即时切换音符皮肤：0 正常、1 stopmotion、2 extendnova、3 stargazers、4 legacy200。不切换界面或背景粒子。添加时自动启用 ENABLE_SKIN_CHANGE。" },
        new() { Id = "cgmk.uimode", Kind = "mod", Name = "uimode", Scope = "custom",
            Category = "CGMK / Legacy200", Summary = "0 现代界面，1 旧版界面。即时切换 HUD、轨道、按键光柱和命中反馈，不改变音符皮肤或背景粒子。" },
        new() { Id = "cgmk.bgparticles200", Kind = "mod", Name = "bgparticles200", Scope = "custom",
            Category = "CGMK / Legacy200", Summary = "0 使用曲绘遮罩，1 使用旧版背景粒子。保留 particle_alpha 等控制，与 uimode 和 changeskin 独立。" },
        new() { Id = "frollsy.lr_slash", Kind = "mod", Name = "lr_slash", Scope = "custom",
            Category = "LR Extra Gimmicks", Summary = "竖向斜线：value1 为条数（_ = 1），value2 为 RGB 颜色（_ = 当前色）；收束时长使用 lr_slash_close_time。" },
        new() { Id = "frollsy.lr_slash_color", Kind = "mod", Name = "lr_slash_color", Scope = "custom",
            Category = "LR Extra Gimmicks", Summary = "设置后续竖向斜线颜色：value1 忽略，value2 为 GameMaker 打包颜色（255 = 红色），_ 不改变当前色；初始颜色为白色。" },
        new() { Id = "compat.lr_sides_blue", Kind = "mod", Name = "lr_sides_blue", Scope = "custom",
            Category = "Lorelei / DF", Summary = "生成一对蓝色侧条，从轨道中央向外减速展开并淡出；duration、value1、value2 不影响生成。" },
        new() { Id = "compat.lr_sides_red", Kind = "mod", Name = "lr_sides_red", Scope = "custom",
            Category = "Lorelei / DF", Summary = "生成一对红色侧条，从轨道中央向外减速展开并淡出；duration、value1、value2 不影响生成。" },
        new() { Id = "compat.lr_sides_rev_blue", Kind = "mod", Name = "lr_sides_rev_blue", Scope = "custom",
            Category = "Lorelei / DF", Summary = "生成一对蓝色侧条，从屏幕外侧向内减速移动并淡出；原生 First Breath 中此项没有绘制回调。" },
        new() { Id = "compat.lr_sides_rev_red", Kind = "mod", Name = "lr_sides_rev_red", Scope = "custom",
            Category = "Lorelei / DF", Summary = "生成一对红色侧条，从屏幕外侧向内减速移动并淡出。" },
        new() { Id = "cgmk.sc_firework", Kind = "mod", Name = "sc_firework", Scope = "custom",
            Category = "CGMK 1.14.1", Summary = "发射烟花：value1 为上升拍数（_ = 1，最小 0），跨 BPM 变化积分；value2 为爆炸 Y（_ = 随机 20–90）；duration 忽略。" },
        new() { Id = "cgmk.sc_firework_color", Kind = "mod", Name = "sc_firework_color", Scope = "custom",
            Category = "CGMK 1.14.1", Summary = "value1 设置飞行星星颜色，value2 设置爆炸颜色，使用 RGB 整数；_ 保留原色。已爆炸粒子保留出生颜色。" },
        new() { Id = "cgmk.set_resolution", Kind = "mod", Name = "set_resolution", Scope = "custom",
            Category = "CGMK 1.14.1", Summary = "value2 四舍五入并限制为 1–8；_ 或 1 恢复默认分辨率，其余为 320×180 的倍率。开销为倍率平方。" },
        new() { Id = "cgmk.chorus_greenleft_overlay", Kind = "mod", Name = "chorus_greenleft_overlay", Scope = "custom",
            Category = "CGMK 1.14.1", Summary = "左两条 chip 轨和左 bumper 的 Allison 皮肤覆盖，0–1；归零恢复当前皮肤。" },
        new() { Id = "compat.df_countdown", Kind = "mod", Name = "df_countdown", Scope = "global",
            Category = "Lorelei / DF", Summary = "大于 0 时以两位小数替换顶部连击读数，显示 COUNTDOWN，并将判定精灵下移以避让标题；用 duration 和 value1/value2 编排倒计时。" }
    ];

    public static VsmReference.Entry? Entry(string name) => extraGimmicks.FirstOrDefault(e => e.Name == name)
        ?? VsmReference.Shared.MatchMod(name).FirstOrDefault()?.Entry;

    public static VsmReference.Entry[] Search(string query)
    {
        string[] words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return VsmReference.Shared.Search(query, "mod").Concat(extraGimmicks.Where(e =>
            words.All(word => (e.Name + " " + e.Category + " " + e.Summary).Contains(word, StringComparison.OrdinalIgnoreCase)))).ToArray();
    }

    public static bool IsIdentifier(string name) => name.Length is > 0 and <= 256 &&
        Regex.IsMatch(name, @"^[\p{L}_][\p{L}\p{M}\p{N}_:.\-]*$");

    // Only interactive additions seed the mask. Imports, paste and source editing stay literal.
    static readonly (string Name, string Value)[] maskDefaults =
    [
        ("starspawner_timer", "3"), ("starspd_low", "0.8"),
        ("starspd_high", "1.6"), ("active_startrans", "1")
    ];

    public static string? MaskDefault(string name) => name switch
    {
        "startrans_alpha" or "starspd_multiplier" => "1",
        _ => Array.Find(maskDefaults, item => item.Name == name).Value
    };

    public static bool FirstMask(VsmDocument vsm, string name)
    {
        if (MaskDefault(name) == null) return false;
        // Timer and speed also drive coloured stars. Never start a second effect
        // when adjusting an existing coloured starfield.
        bool shared = name is not ("active_startrans" or "startrans_alpha");
        return !vsm.Clips.Any(c => c.Proxy == -1 && (c.Name == "active_startrans" ||
            shared && (c.Name == "active_starchgcol" || c.Name.StartsWith("starchgcol_", StringComparison.Ordinal))));
    }

    /// <summary>Called inside the same editor transaction as any explicit OBJ switch.</summary>
    public static void AddAuthored(EditorDocument editor, VsmDocument.Clip clip, string obj)
    {
        if (obj != "obj_custom_gimmick" || MaskDefault(clip.Name) == null)
        {
            editor.Vsm.Add(clip);
            return;
        }
        if (clip.Proxy != -1) throw new FormatException("This mod requires GLOBAL (-1).");
        editor.Windows.Root["ENABLE_STARPARTICLE"] = true;
        if (!FirstMask(editor.Vsm, clip.Name))
        {
            editor.Vsm.Add(clip);
            return;
        }
        var existing = editor.Vsm.Clips.Where(c => c.Proxy == -1).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        // Keep the selected clip's identity, easing and values. Activate last.
        if (!maskDefaults.Any(item => item.Name == clip.Name)) editor.Vsm.Add(clip);
        foreach (var (name, value) in maskDefaults)
        {
            if (name == clip.Name) editor.Vsm.Add(clip);
            else if (!existing.Contains(name))
                editor.Vsm.Add(new(Guid.NewGuid(), clip.Beat, 0, "linear", "0", value, name, -1));
        }
    }

    // CGMK 将这些名称注册到全局字典，但 Draw_74 在每个 proxy 实例上读取值。
    internal static string? TargetScope(string? name, string? documented) =>
        name is "prtrX" or "prtrY" or "prtrD" or "prsy" ? "proxy" : documented;

    /// <summary>
    /// 按 mod 的作用域推荐 proxy 目标：proxy 级钳到 0..count-1，global 与 custom 级固定 -1（GLOBAL），其余允许 -1..count-1。
    /// 这里只是给 UI 一个合理初值，真正的合法性由 <see cref="Create"/> 强制。
    /// </summary>
    public static int SuggestedProxy(VsmReference.Entry? entry, int current, int count) =>
        TargetScope(entry?.Name, entry?.Scope) switch
        {
            "proxy" => Math.Clamp(current, 0, Math.Max(0, count - 1)),
            "global" or "custom" => -1,
            _ => Math.Clamp(current, -1, Math.Max(-1, count - 1))
        };

    /// <summary>
    /// 校验并构造一条 VSM 事件。名字必须是实际 mod 名，<c>[lane]</c>/<c>[tid]</c>/<c>[image]</c> 这类占位符要先替换掉。
    /// proxy 只能是 -1（GLOBAL）或已声明的 proxy 下标，上限 63；作用域与 proxy 不匹配时直接拒绝，不做静默修正。
    /// 取值里的 "_" 原样保留（表示沿用当前值），其余数值统一规范化写法。
    /// </summary>
    public static VsmDocument.Clip Create(string name, double beat, double duration, string ease,
        string from, string to, int proxy, int proxyCount, VsmReference.Entry? template = null)
    {
        name = name.Trim();
        if (!IsIdentifier(name))
            throw new FormatException("Enter the actual mod name; replace [lane], [tid] or [image] first.");
        // beat 与 duration 单位都是拍，duration 不可为负。
        if (!double.IsFinite(beat) || Math.Abs(beat) > 1e8 || !double.IsFinite(duration) || duration < 0 || duration > 1e8)
            throw new FormatException("Beat must be finite; duration must be 0..100000000 beats.");
        if (proxy < -1 || proxy > 63 || proxy >= proxyCount)
            throw new FormatException("Proxy must be GLOBAL (-1) or an existing declared proxy.");
        // 模板自带的匹配正则带 100 ms 超时，防止文档里一条病态 pattern 把 UI 卡死。
        if (template is { MatchPattern.Length: > 0 } &&
            !new Regex(template.MatchPattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)).IsMatch(name))
            throw new FormatException("The name does not match the selected template (check identifier / lane range).");
        var scope = TargetScope(name, (template ?? Entry(name))?.Scope);
        if ((scope == "global" || CustomScope.IsPresentationCallback(name)) && proxy != -1)
            throw new FormatException("This mod requires GLOBAL (-1).");
        if (scope == "proxy" && proxy < 0) throw new FormatException("This mod requires a proxy target.");
        ease = Easings.Normalize(ease.Trim());
        if (!Easings.IsKnown(ease)) throw new FormatException("Unknown easing.");
        string Val(string s) => s.Trim() == "_" ? "_" : VsmDocument.N(VsmDocument.Number(s));
        return new(Guid.NewGuid(), beat, duration, ease, Val(from), Val(to), name, proxy);
    }
}
