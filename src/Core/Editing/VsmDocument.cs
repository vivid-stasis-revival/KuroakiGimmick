// 在保留来源文本的同时维护可编辑事件、循环和 proxy 声明。

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace KuroakiGimmick.Core.Editing;

/// <summary>
/// 一个源行对应一个可编辑片段。start:end:step 保持为一个重复片段，不把导入文件展开后重写。
/// 未知行、mpf、元数据、注释、BOM、换行均原样保留；只有七字段且严格可解析的 mods 行允许可视化编辑。
/// </summary>
public sealed partial class VsmDocument
{
    /// <summary>
    /// 一个可视化编辑单元。<c>Id</c> 是事件身份，跨编辑保持不变，决定它对应哪一源行——不要用行号或字段值当身份。
    /// Beat/Duration/RepeatStep 单位是拍；From/To 保留源文本原样（含 "_" 表示沿用当前值），不在此处转成数值。
    /// </summary>
    /// <param name="Id">编辑器内的事件标识。</param>
    /// <param name="Beat">起始拍。</param>
    /// <param name="Duration">持续拍数。</param>
    /// <param name="Ease">缓动名称。</param>
    /// <param name="From">源起值文本。</param>
    /// <param name="To">源终值文本。</param>
    /// <param name="Name">轨道或回调名称。</param>
    /// <param name="Proxy">目标 proxy 编号。</param>
    /// <param name="RepeatEnd">重复终点拍，null 表示不循环。</param>
    /// <param name="RepeatStep">重复步长，单位为拍。</param>
    /// <param name="ParenthesizedRepeat">是否保留括号形式的循环语法。</param>
    public sealed record Clip(Guid Id, double Beat, double Duration, string Ease, string From, string To,
        string Name, int Proxy, double? RepeatEnd = null, double RepeatStep = 1, bool ParenthesizedRepeat = false)
    {
        /// <summary>最后一次重复发生的拍。非重复片段就是 Beat 本身，不要把 Duration 算进来。</summary>
        public double LastBeat => RepeatEnd.HasValue ? Beat + (RepeatCount - 1) * RepeatStep : Beat;
        /// <summary>整个片段真正结束的拍，含最后一次重复的时长；负 Duration 按 0 处理。</summary>
        public double End => LastBeat + Math.Max(0, Duration);
        /// <summary>重复次数；1e-7 容差吸收浮点误差，上限一百万，防止病态区间展开成天文数字。</summary>
        public int RepeatCount => RepeatEnd is double end ? (int)Math.Min(ChartLoadLimits.CountLimit(1_000_000), Math.Floor((end - Beat) / RepeatStep + 1e-7) + 1) : 1;
        /// <summary>同一条轨道的判别键。proxy 必须参与其中——同名 mod 作用在不同 proxy 上是彼此独立的两条轨。</summary>
        public string TrackKey => $"{Proxy}:{Name}";
    }

    // record 是不可变的。历史快照因此可以共享未改动的行，不必复制上兆字节的文本。
    /// <summary>保留原始换行及解析结果的 VSM 行。</summary>
    /// <param name="Text">源行正文。</param>
    /// <param name="Ending">源换行符。</param>
    /// <param name="Event">解析出的事件，非事件行可为 null。</param>
    public sealed record Line(string Text, string Ending, Clip? Event);
    internal VsmDocument ForkForSave()
    {
        var copy = new VsmDocument { Encoding = Encoding, Preamble = Preamble.ToArray(), ProxyCountHint = ProxyCountHint };
        copy.Restore(Lines.ToArray());
        return copy;
    }
    List<Line> lines = [];
    /// <summary>按来源顺序保留的文本行与事件表示。</summary>
    public List<Line> Lines
    {
        get => lines;
        private set
        {
            lines = value;
            InvalidateLookup();
        }
    }
    /// <summary>源文件的编码，写回时照此还原。默认是不带 BOM 的 UTF-8 且对非法字节抛错，不做静默替换。</summary>
    public Encoding Encoding { get; private set; } = new UTF8Encoding(false, true);
    /// <summary>读到的 BOM 原始字节，写回时原样放在最前面；源文件没有 BOM 就不会凭空补一个。</summary>
    public byte[] Preamble { get; private set; } = [];
    /// <summary>新增 VSM 行时采用的换行符。</summary>
    public string NewLine { get; private set; } = "\n";
    /// <summary>源文档没写 !proxies 时，编辑器从当前谱面继承的 proxy 数量提示；只在作者首次创建 proxy 事件时使用。</summary>
    internal int ProxyCountHint { get; set; } = 1;
    /// <summary>可视化编辑的事件，按源行顺序给出。解析不了的行不在其中，但它们仍然存在于 Lines 里。</summary>
    public IEnumerable<Clip> Clips => Lines.Where(x => x.Event != null).Select(x => x.Event!);
    /// <summary>按行拼回完整源文本。逐行保留原换行符，因此未编辑的文件重新写出时与输入逐字节一致。</summary>
    public string Text => string.Concat(Lines.Select(x => x.Text + x.Ending));
    /// <summary>原样保留但无法可视化编辑的非空行数，用来在 UI 上提示“这份源里还有 N 行只能改源文本”。</summary>
    public int PreservedLineCount => GetPreservedLineCount();

    static VsmClipRow ToSyntax(Clip c) => new(c.Beat, c.Duration, c.Ease, c.From, c.To, c.Name, c.Proxy, c.RepeatEnd, c.RepeatStep, c.ParenthesizedRepeat);
    static Clip FromSyntax(VsmClipRow c, Guid id) => new(id, c.Beat, c.Duration, c.Ease, c.From, c.To, c.Name, c.Proxy, c.RepeatEnd, c.RepeatStep, c.ParenthesizedRepeat);

    /// <summary>识别并记住 BOM 与编码，写回时原样还原；64 MiB 上限先于解码生效。</summary>
    /// <param name="path">VSM 文件路径。</param>
    /// <returns>保留源行及换行符的文档。</returns>
    /// <exception cref="InvalidDataException">VSM 文件超过当前加载上限。</exception>
    public static VsmDocument Load(string path)
    {
        var (spec, text) = SourceEncoding.ReadAllText(path, ResourceLimits.VsmBytes, ResourceLimits.Unlimited);
        var doc = new VsmDocument { Encoding = spec.Encoding, Preamble = spec.Preamble };
        doc.Parse(text);
        return doc;
    }

    /// <summary>从已在内存里的文本建文档，不经过文件，因此保持默认编码与空 BOM。</summary>
    /// <param name="text">VSM 源文本。</param>
    /// <returns>解析得到的可编辑文档。</returns>
    public static VsmDocument FromText(string text)
    {
        var doc = new VsmDocument();
        doc.Parse(text);
        return doc;
    }

    /// <summary>
    /// 由已解析的 Chart 反向生成文本文档，供没有 VSM 源文件时使用；按 Order 输出以保留原声明顺序。
    /// </summary>
    /// <param name="chart">提供音符、演出事件及诊断的谱面。</param>
    /// <returns>从谱面事件构建的文档。</returns>
    public static VsmDocument FromChart(Chart chart)
    {
        var document = FromText(VsmSyntax.SerializeChart(chart));
        document.ProxyCountHint = chart.Proxies;
        return document;
    }

    void Parse(string text)
    {
        using var reader = new StringReader(text);
        Parse(reader);
    }

    void Parse(TextReader reader)
    {
        bool perFrame = false;
        // 逐行切分并把行尾单独留存，使 CRLF/CR/LF 混排的源文件也能原样写回。
        foreach (var source in SourceLines.Read(reader))
        {
            string line = source.Text, ending = source.Ending;
            string meaningful = Body(line).Trim();
            // 原版 read_mods_file 的 mode 只能 mods→mpf 走一次，没有写 "mods" 回去的路，
            // 所以这里也不认那个标记：mpf 之后的行一律当不透明文本保留。
            if (meaningful == "mpf") perFrame = true;
            // mpf 段内的行不解析成可编辑事件，只作为不透明文本保留。每行拿到自己的 Guid，成为此后稳定的事件身份。
            Lines.Add(new(line, ending, perFrame ? null : ParseClip(line, Guid.NewGuid())));
        }
        NewLine = Lines.FirstOrDefault(l => l.Ending.Length > 0)?.Ending ?? "\n";
    }

    static string Body(string text) => VsmSyntax.StripComment(text);

    /// <summary>
    /// 严格解析：只有恰好七个字段且每个字段都合法时才返回可视化编辑单元。
    /// 返回 null 表示"这行保持不透明"，它仍会被原样保留和导出，绝不是"删掉"。
    /// </summary>
    static Clip? ParseClip(string text, Guid id) =>
        VsmSyntax.TryParseClip(text, out var row, ResourceLimits.CountLimit(ResourceLimits.MaxEvents))
            ? FromSyntax(row, id) : null;

    /// <summary>源文件里的数值只接受普通/科学记数法，不接受编辑器那套分数与"拍+分数"输入。</summary>
    static double SourceNumber(string text) => VsmSyntax.ParseSourceNumber(text);

    public static string N(double n) => VsmSyntax.FormatNumber(n);
    public static double Canonical(double n) => VsmSyntax.CanonicalNumber(n);
    public static bool NearlyEqual(double a, double b, double epsilon = 1e-9) => VsmSyntax.NearlyEqual(a, b, epsilon);
    public static string Ui(double n) => VsmSyntax.FormatNumber(n);
    public static string UiValue(string value) => VsmSyntax.FormatUiValue(value);
    public static string Value(double n) => VsmSyntax.FormatValue(n);
    public static double Number(string text) => VsmSyntax.ParseEditorNumber(text);

    /// <summary>按事件身份查片段。找不到返回 null，通常意味着这条已被撤销或删除，调用方应当放弃本次操作而不是新建一条。</summary>
    /// <param name="id">来源事件 ID。</param>
    /// <returns>匹配的事件，未找到时为 null。</returns>
    public Clip? Find(Guid id)
    {
        int i = FindLineIndex(id);
        return i >= 0 ? Lines[i].Event : null;
    }
    /// <summary>诊断用的 1 基源行号；事件身份始终是 Id，行号会随插入删除变化，不要拿它做标识。</summary>
    /// <param name="id">来源事件 ID。</param>
    /// <returns>从 1 开始的源行号，未找到时为 0。</returns>
    public int SourceLine(Guid id) => FindLineIndex(id) + 1;
    /// <summary>整份行表回到快照。Line 是不可变 record，直接复用同一批对象即可，不必也不应深拷贝文本。</summary>
    /// <param name="snapshot">要恢复的文档快照。</param>
    public void Restore(Line[] snapshot)
    {
        Lines = snapshot.ToList();
        NewLine = Lines.FirstOrDefault(line => line.Ending.Length > 0)?.Ending ?? "\n";
    }
    /// <summary>按原编码写出，并在前面补回原始 BOM；未编辑的文档由此可逐字节还原。</summary>
    /// <returns>保留当前文档换行约定的字节。</returns>
    public byte[] Bytes() => SourceEncoding.EncodeWithPreamble(new(Encoding, Preamble), Text);
    /// <summary>
    /// 成品 VSM 文本。所有能够结构化解析的七字段事件与 mpf 时间都重新写成 canonical 数字；
    /// 注释、缩进、换行与无法识别的透明保留行完全不碰。
    /// </summary>
    public string NormalizedText
    {
        get
        {
            var output = new StringBuilder();
            bool perFrame = false;
            foreach (var line in Lines)
            {
                string meaningful = Body(line.Text).Trim();
                if (meaningful == "mpf")
                {
                    perFrame = true;
                    output.Append(line.Text).Append(line.Ending);
                    continue;
                }
                output.Append(perFrame ? NormalizedPerFrameLine(line) : NormalizedLine(line));
            }
            return output.ToString();
        }
    }
    string NormalizedLine(Line line) => line.Event is { } parsed
        ? VsmSyntax.NormalizeClipLine(line.Text, ToSyntax(parsed)) + line.Ending
        : line.Text + line.Ending;
    string NormalizedPerFrameLine(Line line) => VsmSyntax.NormalizePerFrameLine(line.Text) + line.Ending;
    static string RewriteTokens(Line line, string[] values) => VsmSyntax.RewriteCommaTokens(line.Text, values) + line.Ending;
    /// <summary>按源编码/BOM 输出 canonical VSM，供保存副本与所有正式导出统一使用。</summary>
    /// <returns>按规范换行写出的文档字节。</returns>
    public byte[] NormalizedBytes() => SourceEncoding.EncodeWithPreamble(new(Encoding, Preamble), NormalizedText);

    static Clip Canonicalize(Clip c, bool normalizeValues) =>
        FromSyntax(VsmSyntax.CanonicalizeClip(ToSyntax(c), normalizeValues), c.Id);

    static string[] Fields(Clip c) => VsmSyntax.ClipFields(ToSyntax(c));

    /// <summary>把片段写成一行 VSM 源文本。</summary>
    public static string Compose(Clip c) => VsmSyntax.ComposeClip(ToSyntax(c));

    /// <summary>提交前的取值校验；抛出的 FormatException 文案会直接显示给用户。</summary>
    static void Validate(Clip c) => VsmSyntax.ValidateClip(ToSyntax(c));

    /// <summary>就地改写同一源行，保持事件身份与行序不变；只重写真正变化的字段，其余字段连同原有空白和注释一并保留。</summary>
    /// <param name="next">替换现有事件的新内容。</param>
    /// <exception cref="InvalidOperationException">要替换的来源事件已不存在。</exception>
    public void Replace(Clip next)
    {
        int i = FindLineIndex(next.Id);
        if (i < 0) throw new InvalidOperationException("The source event no longer exists.");
        var line = Lines[i];
        var previous = line.Event!;
        // 拍/时长是编辑器自己算出来的，提交边界必须先 canonicalize；From/To 仍只改用户真正碰过的字段。
        next = Canonicalize(next, false) with
        {
            From = next.From == previous.From || next.From == "_" ? next.From : N(Number(next.From)),
            To = next.To == previous.To || next.To == "_" ? next.To : N(Number(next.To))
        };
        Validate(next);
        EnsureProxyDeclaration(next.Proxy);
        // EnsureProxyDeclaration 可能在本事件之前插入头字段，之后须按稳定 ID 重新定位索引。
        i = FindLineIndex(next.Id);
        ReplaceIndexedLine(i, RewriteLine(Lines[i], next));
    }

    static Line RewriteLine(Line line, Clip next)
    {
        var previous = line.Event!;
        string body = Body(line.Text), suffix = line.Text[body.Length..];
        string[] parts = body.Split(','), oldFields = Fields(previous), values = Fields(next);
        // 非数值字段仍按原样保留；作者数值一旦经过结构化编辑就必须与 canonical Event 保持一致。
        for (int f = 0; f < 7; f++)
        {
            string token = parts[f];
            // 事件一旦被编辑，已经带着二进制尾巴的旧 token 也同步收敛到 canonical 形式；
            // 否则 Event 已经是 7.91250856，Text 却还留着 7.9125085600016067，预览重建会再次把尾巴读回来。
            if (oldFields[f] == values[f] && token.Trim() == values[f]) continue;
            // 只替换 token 的实体部分，两侧原有的对齐空白原样保留。
            int left = token.Length - token.TrimStart().Length, right = token.Length - token.TrimEnd().Length;
            parts[f] = token[..left] + values[f] + (right > 0 ? token[^right..] : "");
        }
        return line with { Text = string.Join(',', parts) + suffix, Event = next };
    }

    /// <summary>即时读取源文档的 proxy 声明，UI 不必等异步 Session 重建才能访问新增下标。</summary>
    public int ProxyCount
    {
        get
        {
            foreach (var line in Lines)
            {
                string body = Body(line.Text).Trim();
                if (body.StartsWith("!proxies:", StringComparison.Ordinal) &&
                    int.TryParse(body[9..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) && count is >= 0 and <= 64)
                    return count;
            }
            return Math.Clamp(ProxyCountHint, 0, 64);
        }
    }

    /// <summary>
    /// 扩容 !proxies（最多 64），保留原头部的缩进、行末注释和换行。
    /// 不允许缩到已有事件使用的下标之下，也不会无端修改其它元数据。
    /// </summary>
    /// <param name="count">新的 proxy 数量。</param>
    /// <exception cref="FormatException">数量不在 0 至 64 之间，或无法涵盖已有 proxy 事件。</exception>
    public void SetProxyCount(int count)
    {
        if (count is < 0 or > 64 || Clips.Any(c => c.Proxy >= count))
            throw new FormatException("Proxy count must be 0..64 and include all existing proxy events.");
        int i = Lines.FindIndex(line => Body(line.Text).TrimStart().StartsWith("!proxies:", StringComparison.Ordinal));
        if (i >= 0)
        {
            var line = Lines[i];
            string body = Body(line.Text), suffix = line.Text[body.Length..];
            int colon = body.IndexOf(':');
            string original = body[(colon + 1)..];
            int spaces = original.Length - original.TrimStart().Length;
            int trailing = original.Length - original.TrimEnd().Length;
            Lines[i] = line with
            {
                Text = body[..(colon + 1)] + original[..spaces] + count.ToString(CultureInfo.InvariantCulture)
                + (trailing > 0 ? original[^trailing..] : "") + suffix
            };
        }
        else
        {
            int header = Lines.FindIndex(line => Body(line.Text).TrimStart().StartsWith("!obj:", StringComparison.Ordinal));
            if (header >= 0 && Lines[header].Ending.Length == 0)
                Lines[header] = Lines[header] with { Ending = NewLine };
            Lines.Insert(header >= 0 ? header + 1 : 0, new($"!proxies:{count}", NewLine, null));
        }
        // ProxyCountHint 是导入时的固定回退值，不能跟随可撤销的编辑更新。
        // 否则撤销新建 !proxies 后，UI 会继续显示撤销前的数量。
    }

    /// <summary>删除一个 proxy 并收紧后续编号，同时保留其余源词元。</summary>
    /// <param name="target">要移除的 proxy 编号。</param>
    /// <exception cref="ArgumentOutOfRangeException">要删除的 proxy 编号不在当前范围内。</exception>
    public void DeleteProxy(int target)
    {
        int count = ProxyCount;
        if (target < 0 || target >= count) throw new ArgumentOutOfRangeException(nameof(target));
        bool perFrame = false;
        for (int i = 0; i < Lines.Count; i++)
        {
            var line = Lines[i];
            string body = Body(line.Text);
            if (body.Trim() == "mpf") perFrame = true;
            if (perFrame) continue;
            string[] fields = body.Split(',');
            if (fields.Length != 7 || !int.TryParse(fields[6].Trim(), out int proxy) || proxy < target) continue;
            if (proxy == target)
            {
                Lines.RemoveAt(i--);
                continue;
            }
            string token = fields[6];
            int left = token.Length - token.TrimStart().Length, right = token.Length - token.TrimEnd().Length;
            fields[6] = token[..left] + (proxy - 1).ToString(CultureInfo.InvariantCulture) + (right > 0 ? token[^right..] : "");
            Lines[i] = line with
            {
                Text = string.Join(',', fields) + line.Text[body.Length..],
                Event = line.Event is { } clip ? clip with { Proxy = proxy - 1 } : null
            };
        }
        SetProxyCount(count - 1);
    }

    /// <summary>
    /// 只有作者真正创建/改成 proxy 级事件时才补 !proxies。Chart 的默认 proxy 数量只是编辑回退，
    /// 不能在完全没有 proxy 内容的文档里自动制造声明。
    /// </summary>
    void EnsureProxyDeclaration(int proxy)
    {
        if (proxy < 0 || HasProxyDeclaration()) return;
        int insert = Lines.FindIndex(line => Body(line.Text).TrimStart().StartsWith("!obj:", StringComparison.Ordinal));
        int count = Math.Clamp(Math.Max(proxy + 1, ProxyCountHint), 1, 64);
        if (insert >= 0 && Lines[insert].Ending.Length == 0)
            Lines[insert] = Lines[insert] with { Ending = NewLine };
        Lines.Insert(insert >= 0 ? insert + 1 : 0, new($"!proxies:{count}", NewLine, null));
    }

    /// <summary>
    /// 追加效果事件，不排序、不与已有行合并；新行的 Id 即其后续身份。
    /// 文件里已有 mpf 段时插到它前面：原版 read_mods_file 的 mode 只能 mods→mpf 单向切换，
    /// 没有写 "mods" 回去的办法，那一行只会被当成事件行切分然后越界崩掉。既有段落和注释一律不动。
    /// </summary>
    /// <param name="clip">要添加的演出事件。</param>
    public void Add(Clip clip)
    {
        clip = Canonicalize(clip, true);
        Validate(clip);
        EnsureProxyDeclaration(clip.Proxy);
        if (Lines.Count > 0 && Lines[^1].Ending.Length == 0) Lines[^1] = Lines[^1] with { Ending = NewLine };
        int mpf = Lines.FindIndex(line => Body(line.Text).Trim() == "mpf");
        var added = new Line(string.Join(',', Fields(clip)), NewLine, clip);
        if (mpf >= 0) Lines.Insert(mpf, added);
        else Lines.Add(added);
    }

    // The asynchronous preview may still hold the previous chart after an edit or undo.
    internal string ObjectName(string fallback)
    {
        foreach (var line in Lines)
        {
            if (line.Event != null) continue;
            string body = Body(line.Text).Trim();
            if (body == "mpf") break;
            if (body.StartsWith("!obj:", StringComparison.Ordinal)) fallback = body[5..].Trim();
        }
        return fallback;
    }

    /// <summary>仅限作者显式操作。保持文件结构与其它元数据完好：只替换值本身，原有缩进、行尾注释和行位置不变。</summary>
    /// <param name="key">头字段名称。</param>
    /// <param name="value">要写入的头字段内容。</param>
    /// <exception cref="FormatException">对象头字段的值不符合格式要求。</exception>
    public void SetHeader(string key, string value)
    {
        if (key != "obj" || string.IsNullOrWhiteSpace(value) || value.Any(c => c is '\r' or '\n' or ','))
            throw new FormatException("Invalid object header.");
        bool found = false;
        for (int i = 0; i < Lines.Count; i++)
        {
            if (Lines[i].Event != null) continue;
            string body = Body(Lines[i].Text).Trim();
            if (body == "mpf") break;
            if (body.StartsWith("!" + key + ":", StringComparison.Ordinal))
            {
                string raw = Lines[i].Text;
                int colon = raw.IndexOf(':'), comment = raw.IndexOf("//", StringComparison.Ordinal);
                string oldValue = comment >= 0 ? raw[(colon + 1)..comment] : raw[(colon + 1)..];
                int left = oldValue.Length - oldValue.TrimStart().Length;
                int right = oldValue.Length - oldValue.TrimEnd().Length;
                string suffix = right > 0 ? oldValue[^right..] : "";
                Lines[i] = Lines[i] with { Text = raw[..(colon + 1)] + oldValue[..left] + value + suffix + (comment >= 0 ? raw[comment..] : "") };
                found = true;
            }
        }
        if (!found) Lines.Insert(0, new("!" + key + ":" + value, NewLine, null));
    }
    /// <summary>
    /// 删除属于某张 VSP 图片的全部 mod 行。已解析事件与解析失败但仍能明确识别出第 6 列图片 mod 名的行都会删除；
    /// mpf 段之后不再按 mod 解释，因此绝不碰那里的不透明文本。
    /// </summary>
    /// <param name="imageId">目标图片 ID。</param>
    /// <returns>被移除的关联事件数。</returns>
    public int DeleteImageEvents(string imageId)
    {
        int removed = 0;
        bool perFrame = false;
        for (int i = 0; i < Lines.Count;)
        {
            string body = Body(Lines[i].Text).Trim();
            if (body == "mpf")
            {
                perFrame = true;
                i++;
                continue;
            }
            bool target = false;
            if (!perFrame)
            {
                if (Lines[i].Event is { } clip && CustomImages.TryMod(clip.Name, out _, out var parsedId))
                    target = string.Equals(parsedId, imageId, StringComparison.Ordinal);
                else if (VsmSyntax.TryExtractModName(body, out var rawName) && CustomImages.TryMod(rawName, out _, out var rawId))
                    target = string.Equals(rawId, imageId, StringComparison.Ordinal);
            }
            if (target)
            {
                Lines.RemoveAt(i);
                removed++;
            }
            else i++;
        }
        return removed;
    }

    /// <summary>整行删除，连同它的换行一起消失；其余行的文本与顺序不受影响，不做任何重排或重新格式化。</summary>
    /// <param name="id">来源事件 ID。</param>
    public void Delete(Guid id) => Lines.RemoveAll(l => l.Event?.Id == id);
}
