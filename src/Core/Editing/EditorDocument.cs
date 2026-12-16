// 将工程、VSM、VSP 与窗口编辑的变更纳入撤销历史和保存流程。

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using KuroakiGimmick.Core.Windows;

namespace KuroakiGimmick.Core.Editing;

/// <summary>
/// 编辑会话持有的是源文档（VSM 文本、cgmk JSON、VSP 文本、文本轨源串），不是渲染器对象——这里没有任何 GPU 资源，
/// 与 Session/SceneRenderer 的分层不能合并。一次提交的操作对应一次撤销单位；viewer 的显示设置不算编辑内容，不进撤销栈。
/// 保存 SGV 会发布独立资源快照；旧版 JSON 的显式保存调用仍可写出编辑器伴生文件。
/// </summary>
public sealed partial class EditorDocument
{
    /// <summary>一次撤销点的全量快照。Lines 是不可变 record 数组，未改动的行在快照间共享，不会真的复制整份文本。</summary>
    sealed record Snapshot(VsmDocument.Line[] Lines, string Windows, TimelineMarker[] Markers, string ImageText, string TextSources, string[] TrackOrder, string Label);
    /// <summary>会话已解析的歌曲根目录曲绘（包含 Plaudite 的根目录回退），不含共享安装素材。</summary>
    internal string[] SongJacketNames { get; }
    /// <summary>原版剧情与插段实际从本歌曲目录加载的音频路径，保留相对名称供工作副本继续解析。</summary>
    internal string[] SongPerformanceAudio { get; }
    /// <summary>实际选中的原版对象依赖的自定义资源清单，SGV 收集前据此提示。</summary>
    internal string? CustomResourcePack { get; }
    readonly List<Snapshot> undo = [], redo = [];
    /// <summary>上次保存时各伴生文件的 SHA-256。再次保存前比对，用来发现文件在编辑器之外被改过。</summary>
    readonly Dictionary<string, string> savedHashes = new(StringComparer.Ordinal);
    string cleanWindows, cleanImages, cleanTexts;
    VsmDocument.Line[] cleanVsmLines = [];
    TimelineMarker[] cleanMarkers;
    string[] cleanTrackOrder;
    readonly List<TimelineMarker> markers = [];
    /// <summary>工程时间轴上的编辑器书签。</summary>
    public IReadOnlyList<TimelineMarker> Markers => markers;
    /// <summary>本次编辑会话导入的资源路径。</summary>
    public string[] ImportedPaths { get; private set; }
    /// <summary>用于保留源行和修改演出事件的文档。</summary>
    public VsmDocument Vsm { get; private set; }
    /// <summary>与当前 VSP 文本同步的可编辑图片文档。</summary>
    public VspDocument Images { get; private set; }
    /// <summary>当前可编辑的窗口动作配置。</summary>
    public WindowMotionConfig Windows { get; private set; }
    /// <summary>当前编辑会话持有的工程配置。</summary>
    public ViewerProject Project { get; private set; }
    /// <summary>关联的已保存工程路径。</summary>
    public string? SavedProjectPath { get; private set; }
    /// <summary>标识编辑状态变化的修订号。</summary>
    public long Revision { get; private set; }
    /// <summary>标识 VSM 内容版本的修订号。</summary>
    public long VsmRevision { get; private set; }
    /// <summary>源内容及轨道布局与保存快照逐一比对；撤销回到保存点后重新变为干净。</summary>
    long dirtyRevision = 0;
    bool cachedDirty;
    /// <summary>文档相对于保存状态是否存在更改。</summary>
    public bool Dirty
    {
        get
        {
            if (dirtyRevision != Revision)
            {
                cachedDirty = VsmTextChanged() || Windows.Serialize() != cleanWindows || !markers.SequenceEqual(cleanMarkers)
                    || Images.Text != cleanImages || TextSnapshot() != cleanTexts || !Project.EditorTrackOrder.SequenceEqual(cleanTrackOrder);
                dirtyRevision = Revision;
            }
            return cachedDirty || packageResourceChanged;
        }
    }
    bool VsmTextChanged()
    {
        if (Vsm.Lines.Count != cleanVsmLines.Length) return !VsmDocument.TextEquals(Vsm.Lines, cleanVsmLines);
        for (int i = 0; i < cleanVsmLines.Length; i++)
            if (Vsm.Lines[i].Text != cleanVsmLines[i].Text || Vsm.Lines[i].Ending != cleanVsmLines[i].Ending) return true;
        return false;
    }
    /// <summary>是否存在可撤销的编辑。</summary>
    public bool CanUndo => undo.Count > 0;
    /// <summary>是否存在可重做的编辑。</summary>
    public bool CanRedo => redo.Count > 0;
    /// <summary>最近可撤销操作的显示名称。</summary>
    public string UndoLabel => undo.Count > 0 ? undo[^1].Label : "";
    /// <summary>下一项可重做操作的显示名称。</summary>
    public string RedoLabel => redo.Count > 0 ? redo[^1].Label : "";

    /// <summary>
    /// 从一个已装载的 Session 派生编辑会话：拷贝工程配置，再把各源文档原样读进来。
    /// 这里只读文本、不碰渲染资源；任何一份源读不动就直接抛错，宁可不让编辑，也不能把损坏的文件当成空文档交给用户改。
    /// </summary>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <exception cref="InvalidDataException">窗口配置或其关联文件无法用于编辑。</exception>
    public EditorDocument(Session session) : this(session, false) { }

    /// <summary>交互编辑器启用本机草稿，离线转换和临时文档可跳过草稿发布。</summary>
    internal EditorDocument(Session session, bool enableCrashRecovery)
    {
        recoveryEnabled = enableCrashRecovery;
        Project = session.Project.Copy();
        CustomResourcePack = session.NativeGimmick.Data?.ResourcePack;
        string? songDirectory = SongFiles.Root(Project);
        SongPerformanceAudio = songDirectory == null ? [] : session.NativeGimmick.Resources
            .Where(pair => pair.Key.StartsWith("audio/", StringComparison.Ordinal) ||
                pair.Key.StartsWith("interlude-audio/", StringComparison.Ordinal))
            .Select(pair => Path.GetRelativePath(songDirectory, pair.Value).Replace('\\', '/'))
            .Where(name => !Path.IsPathRooted(name) && !name.StartsWith("../", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal).ToArray();
        SongJacketNames = session.Jackets.Files.Values.Where(file =>
            Path.GetDirectoryName(file) == SongFiles.Root(Project)).Select(file => Path.GetFileName(file)!).ToArray();
        OriginalSongRoot = Project.Chart == null ? Project.MpfSourceRoot ?? SongFiles.Root(Project) : SongFiles.Root(Project);
        Project.EditorTrackOrder = Project.EditorTrackOrder.Where(k => !string.IsNullOrWhiteSpace(k) && !k.Any(char.IsControl)).Distinct(StringComparer.Ordinal).ToList();
        cleanTrackOrder = Project.EditorTrackOrder.ToArray();
        ImportedPaths = new[] { Project.Chart, Project.Gimmick, Project.WindowMotion, Project.Images, Project.Audio, Project.Jacket, session.ProjectPath }
            .Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => Path.GetFullPath(p!)).ToArray();
        // 标记要满足全部条件才收下：标签单行且不超过 128 字、拍值有限、ID 不重复、与已有标记至少差 1e-9 拍。外部改坏的条目静默丢弃，不让它污染时间轴。
        foreach (var marker in Project.EditorMarkers ?? [])
            if (marker != null && marker.Label is { Length: <= 128 } && !marker.Label.Any(char.IsControl) && double.IsFinite(marker.Beat) && Math.Abs(marker.Beat) <= 1e8 &&
                markers.All(m => m.Id != marker.Id && Math.Abs(m.Beat - marker.Beat) > 1e-9)) markers.Add(marker);
        cleanMarkers = markers.ToArray();
        // 没挂 gimmick 时从谱面现有 mod 反推一份 VSM 文本，保证编辑器始终有一份可改的源，而不是空白。
        Vsm = Project.Gimmick != null ? VsmDocument.Load(Project.Gimmick) : VsmDocument.FromChart(session.Chart);
        Vsm.ProxyCountHint = session.Chart.Proxies;
        // 读取失败的 cgmk 绝不能变成一份“空但看起来可编辑”的配置：这里重跑一次 Parse 让错误浮出来，Session 没能装载就拒绝进入编辑。
        var configPath = WindowMotionConfig.Discover(Project);
        if (configPath != null)
        {
            WindowMotionConfig.Parse(File.ReadAllText(configPath), configPath);
            if (session.WindowMotion.Path == null)
                throw new InvalidDataException("Window config or its linked FILE could not be loaded. Repair that source before editing it.");
        }
        Windows = session.WindowMotion.Copy();
        // standalone 配置的事件直接在根上，内嵌配置则在固定的 EventsKey 下；类型不是数组说明这份 JSON 另有用途，不替换、直接报错。
        string eventsKey = Windows.Standalone ? "events" : WindowMotionConfig.EventsKey;
        if (Windows.Root[eventsKey] != null && Windows.Root[eventsKey] is not JsonArray)
            throw new InvalidDataException("Window event data is not an array; refusing to replace it.");
        Images = VspDocument.FromSession(session);
        foreach (var track in CustomText.Load(Project, new Chart(), enabled: true).Tracks) texts.Add(track.Id, track.SourceText);
        cleanTexts = TextSnapshot();
        cleanVsmLines = Vsm.Lines.ToArray();
        cleanWindows = Windows.Serialize();
        cleanImages = Images.Text;
        if (session.ProjectPath is { } projectPath)
        {
            SavedProjectPath = Path.GetFullPath(projectPath);
            if (SavedProjectPath.EndsWith(".sgv", StringComparison.OrdinalIgnoreCase))
            {
                if (Project.PackageHash != null) savedHashes[SavedProjectPath] = Project.PackageHash;
                return;
            }
            try
            {
                ProjectBackups.MigrateHistory(SavedProjectPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine("[backup migration] " + ex.Message);
            }
            foreach (string file in ProjectBackups.Files(SavedProjectPath)) savedHashes[file] = Hash(file);
        }
    }

    /// <summary>取一次全量快照作为撤销点。Lines 只复制数组本身，行对象是共享的不可变 record。</summary>
    Snapshot Capture(string label) => new(Vsm.Lines.ToArray(), Windows.Serialize(), markers.ToArray(), Images.Text, TextSnapshot(), Project.EditorTrackOrder.ToArray(), label);
    /// <summary>整体还原源内容和布局，避免文本、配置与轨道顺序处于不一致的中间态。Revision 自增用于重建缓存。</summary>
    void Restore(Snapshot s)
    {
        if (!Vsm.Lines.SequenceEqual(s.Lines)) VsmRevision++;
        Vsm.Restore(s.Lines);
        Windows = WindowMotionConfig.Parse(s.Windows, Windows.Path);
        markers.Clear();
        markers.AddRange(s.Markers);
        Images.Restore(s.ImageText);
        RestoreTexts(s.TextSources);
        Project.EditorTrackOrder = s.TrackOrder.ToList();
        Revision++;
    }
    /// <summary>
    /// 所有改动的唯一入口：先取快照，change 抛异常就整体回滚，保证文档不会停在改了一半的状态。
    /// 内容没有真正变化时不压栈，免得撤销栈被空操作填满；栈上限 64，超出丢最旧的一条。任何一次成功改动都会清空重做栈。
    /// </summary>
    /// <param name="label">撤销历史中的操作名称。</param>
    /// <param name="change">要作为一次编辑执行的修改。</param>
    public void Change(string label, Action change)
    {
        var before = Capture(label);
        bool vsmChanged;
        try
        {
            change();
            vsmChanged = !before.Lines.SequenceEqual(Vsm.Lines);
            // 新建 changeskin（包括粘贴与源码编辑）还要在 CGMK 注册；开关和事件归入同一个撤销步骤。
            if (vsmChanged && !WindowMotionConfig.Flag(Windows.Root, "ENABLE_SKIN_CHANGE"))
            {
                // 源码编辑会为未变的事件重新分配 ID，所以按作者写入的数值和数量比较，避免无关编辑覆盖显式关闭状态。
                var previousSkins = before.Lines.Where(line => line.Event?.Name == "changeskin")
                    .GroupBy(line => line.Event! with { Id = Guid.Empty }).ToDictionary(group => group.Key, group => group.Count());
                foreach (var skin in Vsm.Clips.Where(clip => clip.Name == "changeskin"))
                {
                    var key = skin with { Id = Guid.Empty };
                    if (previousSkins.GetValueOrDefault(key) == 0)
                    {
                        Windows.Root["ENABLE_SKIN_CHANGE"] = true;
                        break;
                    }
                    previousSkins[key]--;
                }
            }
        }
        catch
        {
            Restore(before);
            throw;
        }
        if (!vsmChanged && before.Windows == Windows.Serialize() && before.Markers.SequenceEqual(markers) && before.ImageText == Images.Text && before.TextSources == TextSnapshot() && before.TrackOrder.SequenceEqual(Project.EditorTrackOrder)) return;
        undo.Add(before);
        if (undo.Count > 64) undo.RemoveAt(0);
        redo.Clear();
        if (vsmChanged) VsmRevision++;
        Revision++;
        QueueRecovery();
    }
    /// <summary>撤销：先把当前状态压进重做栈再回滚，标签跟着操作走，这样重做菜单显示的是同一次操作的名字。</summary>
    public void Undo()
    {
        if (!CanUndo) return;
        var last = undo[^1];
        undo.RemoveAt(undo.Count - 1);
        redo.Add(Capture(last.Label));
        Restore(last);
        QueueRecovery();
    }
    /// <summary>重做：与 Undo 完全对称，两边共用同一套快照，反复撤销/重做不会丢信息。</summary>
    public void Redo()
    {
        if (!CanRedo) return;
        var last = redo[^1];
        redo.RemoveAt(redo.Count - 1);
        undo.Add(Capture(last.Label));
        Restore(last);
        QueueRecovery();
    }
    /// <summary>在某一拍打标记，单位是拍。同一拍（容差 1e-9）已有标记就复用它的 Id，不制造重合的两个标记。</summary>
    /// <param name="beat">书签所在拍。</param>
    /// <returns>新建书签的标识。</returns>
    /// <exception cref="FormatException">书签拍数无效。</exception>
    public Guid Mark(double beat)
    {
        if (!double.IsFinite(beat) || Math.Abs(beat) > 1e8) throw new FormatException("Invalid marker beat.");
        var existing = markers.FirstOrDefault(m => Math.Abs(m.Beat - beat) <= 1e-9);
        if (existing != null) return existing.Id;
        int labelIndex = 1;
        while (markers.Any(m => m.Label == "M" + labelIndex)) labelIndex++;
        var marker = new TimelineMarker(Guid.NewGuid(), beat, "M" + labelIndex);
        Change("Mark beat " + VsmDocument.N(beat), () => markers.Add(marker));
        return marker.Id;
    }
    /// <summary>按书签标识从工程中移除标记。</summary>
    /// <param name="id">书签标识。</param>
    public void RemoveMarker(Guid id) => Change("Delete marker", () => markers.RemoveAll(m => m.Id == id));
    /// <summary>改标签不换 Id，也不动拍号。标签限单行 128 字以内，控制字符会破坏工程文件与时间轴绘制。</summary>
    /// <param name="id">书签标识。</param>
    /// <param name="label">新的书签名称。</param>
    /// <exception cref="FormatException">标签不是符合长度限制的单行文本。</exception>
    public void RenameMarker(Guid id, string label)
    {
        if (label.Length > 128 || label.Any(char.IsControl)) throw new FormatException("Use a single-line label up to 128 characters.");
        Change("Rename marker", () =>
{
    int i = markers.FindIndex(m => m.Id == id);
    if (i >= 0) markers[i] = markers[i] with { Label = label };
});
    }
    /// <summary>就地替换第 index 条窗口事件。DeepClone 后再放入，避免调用方留着同一个 JsonObject 继续改动 DOM。</summary>
    /// <param name="index">被替换的窗口动作索引。</param>
    /// <param name="value">新的窗口动作 JSON。</param>
    /// <exception cref="InvalidOperationException">目标窗口事件已不存在。</exception>
    public void ReplaceWindow(int index, JsonObject value)
    {
        var events = Windows.EnsureEvents();
        if (index < 0 || index >= events.Count) throw new InvalidOperationException("Window event no longer exists.");
        CheckWindow(value);
        events[index] = value.DeepClone();
        Windows.EnsureCount(WindowMotionConfig.Integer(value, "w") + 1);
    }
    /// <summary>追加一条窗口事件并返回它在数组中的下标；同时把窗口总数撑到能容纳 "w" 指定的索引。</summary>
    /// <param name="value">待添加的窗口动作 JSON。</param>
    /// <returns>新动作在列表中的索引。</returns>
    public int AddWindow(JsonObject value)
    {
        CheckWindow(value);
        Windows.EnsureCount(WindowMotionConfig.Integer(value, "w") + 1);
        var a = Windows.EnsureEvents();
        a.Add(value.DeepClone());
        return a.Count - 1;
    }
    /// <summary>写入前的取值校验：t 与 duration 单位是秒且必须有限，duration 不可为负；窗口索引固定 0..63，这是 ECG WindowMovement schema 的上限。</summary>
    static void CheckWindow(JsonObject e)
    {
        double t = WindowMotionConfig.Number(e, "t"), duration = WindowMotionConfig.Duration(e);
        if (!double.IsFinite(t) || !double.IsFinite(duration) || Math.Abs(t) > 1e8 || duration < 0 || duration > 1e8)
            throw new FormatException("Window timing must be finite; duration must be non-negative.");
        if (WindowMotionConfig.Integer(e, "w") is < 0 or > 63) throw new FormatException("Window index must be 0..63.");
    }

    /// <summary>
    /// 按时间给窗口事件排序后交出一份副本。ThenBy 原下标使排序稳定：同一时刻的事件保持作者写下的先后，不能重排——它们的先后决定最终生效的那一条。
    /// 未知字段随 DOM 一同保留，这里只是换顺序，不做裁剪。
    /// </summary>
    /// <returns>根据编辑快照生成的窗口动作配置。</returns>
    public WindowMotionConfig CompiledWindows()
    {
        var c = Windows.Copy();
        if (c.Events == null) return c;
        var ordered = c.Events.Select((node, i) => (node: node?.DeepClone(), i))
            .OrderBy(x => x.node is JsonObject e ? WindowMotionConfig.Number(e, "t") : double.PositiveInfinity)
            .ThenBy(x => x.i).ToArray();
        c.Events.Clear();
        foreach (var item in ordered) c.Events.Add(item.node);
        return c;
    }

    /// <summary>
    /// 写出工程文件、VSM/cgmk 配置，以及本次编辑产生的 VSP 与图片伴生文件。全部内容先在内存里备齐，再一次性落盘；中途失败按提交的逆序回滚。
    /// 进程被强杀时恢复数据保留在应用数据目录的 ProjectHistory/&lt;id&gt;/tmp 下，不是跨文件原子事务。
    /// 保存只记录对外部素材的引用与设置，绝不复制或修改歌曲目录里的原始音频、封面与图片。
    /// </summary>
    /// <param name="path">工程副本的目标路径。</param>
    /// <param name="resolveImageNameConflicts">是否允许处理图片文件名冲突。</param>
    /// <returns>已保存的工程路径。</returns>
    /// <exception cref="IOException">现有配套文件与预期来源冲突或无法发布工程副本。</exception>
    /// <exception cref="InvalidDataException">生成的 VSM 无法重新解析。</exception>
    public string SaveCopy(string path, bool resolveImageNameConflicts = false)
    {
        path = Path.GetFullPath(path);
        if (!path.EndsWith(".sgv.json", StringComparison.OrdinalIgnoreCase))
            return SavePackage(path, resolveImageNameConflicts: resolveImageNameConflicts, lightweight: Project.SaveLightweight).ProjectPath!;
        return SaveLegacyCopy(path, resolveImageNameConflicts, Project);
    }

    /// <summary>旧版工程继续引用歌曲源文件。解包缓存与独立 MPF 草稿须先转为持久的工程伴生文件。</summary>
    internal string SaveLegacyCopy(string path, bool resolveImageNameConflicts, ViewerProject settings)
    {
        path = Path.GetFullPath(path);
        string working = ProjectBackups.WorkingFolder(path);
        if (ChartExport.Inside(path, Path.Combine(ProjectBackups.UserDirectory, "ProjectWorkspaces")))
            throw new IOException("Choose a permanent destination outside the project workspace.");
        string persistent = Path.Combine(working, "sources-" + Guid.NewGuid().ToString("N"));
        var moved = new Dictionary<string, string>(StringComparer.Ordinal);
        var p = settings.Copy();
        p.MpfSourceRoot = Project.MpfSourceRoot;
        p.MpfSourceDifficulty = Project.MpfSourceDifficulty;
        string? song = Project.PackageDirectory == null ? null : Path.Combine(Project.PackageDirectory, "song");
        string? mpf = p.MpfSourceRoot;
        bool published = false;
        try
        {
            void CopyTree(string from, string to)
            {
                if ((File.GetAttributes(from) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Linked project resource: " + from);
                moved[from] = to;
                if (Directory.Exists(from))
                {
                    Directory.CreateDirectory(to);
                    foreach (var entry in Directory.EnumerateFileSystemEntries(from))
                        CopyTree(entry, Path.Combine(to, Path.GetFileName(entry)));
                }
                else File.Copy(from, to);
            }
            if (song != null) CopyTree(song, Path.Combine(persistent, "song"));
            // 旧版清单的 VSM、VSP、字幕、配置会由 WriteLegacyCopy 重新生成。
            // 另外迁移导入图片及从 SGV 提取的源目录，原件留给其它清单和未完成的恢复事务。
            if (SavedProjectPath is { } previous && previous.EndsWith(".sgv.json", StringComparison.OrdinalIgnoreCase))
            {
                string old = ProjectBackups.OldWorkingFolder(previous);
                if (Directory.Exists(old) && (Project.Gimmick != null && ChartExport.Inside(Project.Gimmick, old)
                    || Project.Images != null && ChartExport.Inside(Project.Images, old)))
                {
                    foreach (string folder in Directory.EnumerateDirectories(old))
                    {
                        string name = Path.GetFileName(folder);
                        if (name.EndsWith(".editor-assets", StringComparison.OrdinalIgnoreCase) ||
                            name.StartsWith("sources-", StringComparison.Ordinal))
                            CopyTree(folder, Path.Combine(persistent, name));
                    }
                }
            }
            if (privateMpf && mpf != null && !moved.ContainsKey(mpf) &&
                ChartExport.Inside(mpf, Path.Combine(ProjectBackups.UserDirectory, "ProjectWorkspaces")))
                CopyTree(mpf, Path.Combine(persistent, "mpf"));
            string? Durable(string? value) => value == null ? null : moved.GetValueOrDefault(value, value);
            p.Chart = Durable(p.Chart);
            p.Audio = Durable(p.Audio);
            p.Jacket = Durable(p.Jacket);
            p.FxProfile = Durable(p.FxProfile);
            p.GameUi = Durable(p.GameUi);
            p.GimmickAssets = Durable(p.GimmickAssets);
            p.GimmickDefinition = Durable(p.GimmickDefinition);
            p.MpfSourceRoot = Durable(mpf);
            p.PackageDirectory = p.PackageHash = null;
            string result = WriteLegacyCopy(path, resolveImageNameConflicts, p, moved);
            published = true;
            OriginalSongRoot = Durable(OriginalSongRoot);
            return result;
        }
        finally
        {
            if (!published && Directory.Exists(persistent) && !File.Exists(path))
                Directory.Delete(persistent, true);
        }
    }

    string WriteLegacyCopy(string path, bool resolveImageNameConflicts, ViewerProject p, Dictionary<string, string> relocated)
    {
        string dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        string stem = Path.GetFileName(path)[..^9];
        string working = ProjectBackups.WorkingFolder(path);
        string vsmPath = Path.Combine(working, stem + ".editor.vsm");
        string windowsPath = Path.Combine(working, stem + ".editor_cgmk_config.json");
        var outputWindows = CompiledWindows().AsInlineGameConfig();
        HostAssets.PreserveMpfSources(p);
        p.Version = 1;
        p.CreatedWith = null;
        p.EditorMarkers = markers.ToList();
        p.EditorTrackOrder = Project.EditorTrackOrder.ToList();
        p.Gimmick = vsmPath;
        p.WindowMotion = windowsPath;
        // 保存/导出的 VSM 一律使用 canonical 作者数值；编辑会话本身仍保留未触碰源行，避免无关改动污染撤销历史。
        string normalizedVsm = Vsm.NormalizedText;
        byte[] normalizedVsmBytes = Vsm.NormalizedBytes();
        // 用正式的读取器把生成的 VSM 文本再解一遍，任何源文件落盘之前先确认它读得回来；解析成功不等于渲染成功，但解析失败一定不该写出去。
        var check = new Chart();
        HostCharts.ReplaceModsText(check, normalizedVsm, vsmPath);
        if (check.Mods.Count == 0 && Vsm.Clips.Any()) throw new InvalidDataException("Generated VSM could not be read.");
        var files = new Dictionary<string, byte[]>();
        foreach (string file in ProjectBackups.LegacyFiles(path))
        {
            if (!savedHashes.TryGetValue(file, out var hash) || Hash(file) != hash)
                throw new IOException("Legacy companion changed or belongs to another project. Use Save As: " + file);
        }
        string legacyAssets = Path.Combine(dir, stem + ".editor-assets") + Path.DirectorySeparatorChar;
        foreach (string file in ProjectBackups.LegacyFiles(path).Where(f => f.StartsWith(legacyAssets, StringComparison.Ordinal)))
        {
            string target = Path.Combine(working, Path.GetRelativePath(dir, file));
            files[target] = File.ReadAllBytes(file);
            relocated[file] = target;
        }
        if (Images.HasContent)
        {
            string imageText = Images.PrepareSave(working, stem, files, relocated, resolveImageNameConflicts);
            p.Images = Path.Combine(working, stem + ".editor.vsp");
            p.ImagePathsRelativeToVsp = true;
            files[p.Images] = Encoding.UTF8.GetBytes(imageText);
        }
        else
        {
            p.Images = null;
            p.ImagePathsRelativeToVsp = false;
        }
        p.TextFiles = new(StringComparer.Ordinal);
        int textIndex = 0;
        foreach (var pair in texts)
        {
            string target = Path.Combine(working, stem + ".editor-texts", "text-" + textIndex++ + ".txt");
            files[target] = Encoding.UTF8.GetBytes(pair.Value);
            p.TextFiles.Add(pair.Key, target);
        }
        // 歌曲素材相对于清单保存，应用内的持久伴生文件保持绝对路径。
        string? Rel(string? value) => ProjectBackups.Reference(dir, value);
        var jsonProject = p.Copy();
        jsonProject.Chart = Rel(p.Chart);
        jsonProject.Gimmick = Rel(p.Gimmick);
        jsonProject.WindowMotion = Rel(p.WindowMotion);
        jsonProject.Audio = Rel(p.Audio);
        jsonProject.Images = Rel(p.Images);
        jsonProject.Jacket = Rel(p.Jacket);
        jsonProject.FxProfile = Rel(p.FxProfile);
        jsonProject.GameUi = Rel(p.GameUi);
        jsonProject.GimmickAssets = Rel(p.GimmickAssets);
        jsonProject.GimmickDefinition = Rel(p.GimmickDefinition);
        jsonProject.MpfSourceRoot = Rel(p.MpfSourceRoot);
        jsonProject.TextFiles = p.TextFiles.ToDictionary(x => x.Key, x => Rel(x.Value)!);
        files[vsmPath] = normalizedVsmBytes;
        files[windowsPath] = Encoding.UTF8.GetBytes(outputWindows.Serialize());
        files[path] = Encoding.UTF8.GetBytes(AppJson.Serialize(jsonProject, ViewerProject.Json));
        // 写任何一个文件之前把三条禁止项全查一遍：不许盖掉参考谱面；不许盖掉编辑器之外被改过的文件；不许盖掉不是本会话写出的同名伴生文件。
        foreach (string target in files.Keys)
        {
            if (Project.Chart != null && Path.GetFullPath(target) == Path.GetFullPath(Project.Chart))
                throw new IOException("Refusing to overwrite the reference chart.");
            if (File.Exists(target) && savedHashes.TryGetValue(target, out var hash) && Hash(target) != hash)
                throw new IOException("File changed outside the editor. Use Save As: " + target);
            if (File.Exists(target) && !savedHashes.ContainsKey(target))
                throw new IOException("A companion file already exists. Choose a new project name: " + target);
        }
        string RewriteImages(string text) => VspDocument.Rewrite(text, value =>
        {
            string full = Path.GetFullPath(value.Replace('\\', Path.DirectorySeparatorChar), Images.ResourceRoot);
            return relocated.TryGetValue(full, out var target) ? Path.GetRelativePath(Images.ResourceRoot, target) : value;
        });
        string savedImageText = relocated.Count == 0 ? Images.Text : RewriteImages(Images.Text);
        var savedUndo = relocated.Count == 0 ? null : undo.Select(s => s with { ImageText = RewriteImages(s.ImageText) }).ToArray();
        var savedRedo = relocated.Count == 0 ? null : redo.Select(s => s with { ImageText = RewriteImages(s.ImageText) }).ToArray();
        ProjectBackups.Write(path, files);
        if (relocated.Count > 0)
        {
            Images.Restore(savedImageText);
            for (int i = 0; i < undo.Count; i++) undo[i] = savedUndo![i];
            for (int i = 0; i < redo.Count; i++) redo[i] = savedRedo![i];
        }
        // 全部就位之后才更新哈希与四份 clean 基线，Dirty 随即变回 false；任何一步失败都不会走到这里，脏状态原样保留。
        foreach (string target in files.Keys) savedHashes[target] = Hash(target);
        Project = p;
        SavedProjectPath = path;
        cleanVsmLines = Vsm.Lines.ToArray();
        cleanWindows = Windows.Serialize();
        cleanMarkers = markers.ToArray();
        cleanImages = Images.Text;
        cleanTexts = TextSnapshot();
        cleanTrackOrder = Project.EditorTrackOrder.ToArray();
        dirtyRevision = Revision;
        cachedDirty = packageResourceChanged = false;
        try
        {
            ProjectBackups.ArchiveLegacy(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("[save migration] " + ex.Message);
        }
        ProjectBackups.Prune(path);
        FinishRecovery();
        return path;
    }
    /// <summary>整文件 SHA-256，只用来判断文件是否被编辑器之外改动过，不参与任何安全判定。</summary>
    static string Hash(string path, CancellationToken token = default)
    {
        using var stream = File.OpenRead(path);
        return ProjectBackups.CopyAndHash(stream, null, token);
    }
}
