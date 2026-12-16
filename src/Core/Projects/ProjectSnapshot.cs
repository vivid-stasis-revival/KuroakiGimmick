using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using KuroakiGimmick.Core.Editing;
using KuroakiGimmick.Core.Windows;

namespace KuroakiGimmick.Core;

/// <summary>SGV 的编辑源快照。只冻结源文本和资源引用，二进制文件在后台写入独立歌曲目录。</summary>
internal sealed partial class ProjectSnapshot
{
    readonly ViewerProject project;
    readonly string? songRoot, customResourcePack;
    readonly HashSet<string> jacketNames;
    readonly string[] performanceAudio;
    readonly string vsm;
    readonly Encoding encoding;
    readonly byte[] preamble;
    readonly string vsp, imageRoot, vspSource;
    readonly bool hasVsp, resolveImageNameConflicts;
    readonly IReadOnlyDictionary<string, string> names, hashes, texts;
    readonly WindowMotionConfig config;
    readonly Dictionary<string, FileStream>? frozenMpf;
    readonly Dictionary<string, string> storyPaths = new(StringComparer.Ordinal);

    /// <summary>将已发布的剧情路径同步至撤销快照，保持其余源行及资源 ID 不变。</summary>
    internal bool RewritesStories => storyPaths.Any(pair => pair.Key != pair.Value);
    internal string RemapStoryLine(string text) => text.AsSpan().TrimStart().StartsWith("!") ?
        RewriteStories(text, token => storyPaths.GetValueOrDefault(token, token)) : text;

    static readonly JsonSerializerOptions Compact = new(ViewerProject.Json)
    {
        WriteIndented = false, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    ProjectSnapshot(EditorDocument doc, ViewerProject? settings, bool resolveConflicts)
    {
        project = (settings ?? doc.Project).Copy();
        project.MpfSourceRoot = doc.Project.MpfSourceRoot;
        project.MpfSourceDifficulty = doc.Project.MpfSourceDifficulty;
        project.CreatedWith = doc.Project.Version == 2 && doc.Project.CreatedWith is { Length: > 0 } created ? created : Paths.Version;
        project.EditorMarkers = doc.Markers.ToList();
        project.EditorTrackOrder = doc.Project.EditorTrackOrder.ToList();
        songRoot = doc.OriginalSongRoot ?? SongFiles.Root(project);
        customResourcePack = doc.CustomResourcePack;
        performanceAudio = doc.SongPerformanceAudio.ToArray();
        jacketNames = doc.SongJacketNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        vsm = doc.Vsm.Text;
        encoding = doc.Vsm.Encoding;
        preamble = doc.Vsm.Preamble.ToArray();
        vsp = doc.Images.Text;
        imageRoot = doc.Images.ResourceRoot;
        vspSource = doc.Images.SourcePath;
        hasVsp = doc.Images.HasContent || File.Exists(doc.Images.SourcePath);
        names = doc.Images.OriginalResourceNames();
        hashes = doc.Images.OriginalResourceHashes();
        texts = doc.TextSources.ToDictionary();
        config = doc.Windows.Copy();
        frozenMpf = doc.FrozenMpf;
        resolveImageNameConflicts = resolveConflicts;
    }

    /// <summary>在编辑线程冻结本次保存的内容，后台线程不再访问可变的文档集合。</summary>
    internal static ProjectSnapshot Capture(EditorDocument document, ViewerProject? settings = null,
        bool resolveImageNameConflicts = false) => new(document, settings, resolveImageNameConflicts);

    /// <summary>在调用者提供的新目录中写出工程及歌曲源，返回已重定位的工程副本。</summary>
    internal ViewerProject Write(string directory, CancellationToken cancellation = default, string? lightPackagePath = null)
    {
        cancellation.ThrowIfCancellationRequested();
        Directory.CreateDirectory(directory);
        if (Directory.EnumerateFileSystemEntries(directory).Any())
            throw new IOException("SGV snapshot requires an empty directory.");
        string song = Directory.CreateDirectory(Path.Combine(directory, "song")).FullName;
        var files = new ProjectSnapshotFiles(song, cancellation, resolveImageNameConflicts);
        string stem = project.Chart != null ? SongFiles.Difficulty(project.Chart) :
            project.MpfSourceDifficulty ?? SongFiles.Difficulty(project.Gimmick ?? project.Images ?? "ENCORE.vsm");
        stem = Component(stem);
        string mpfDifficulty = Component(project.MpfSourceDifficulty ?? stem);
        Unsupported(project, songRoot);
        if (customResourcePack != null) throw new InvalidDataException(
            "SGV 不支持自定义 Gimmick 资源包 / Unsupported custom Gimmick resource pack: " + customResourcePack);
        var p = project.Copy();
        p.Version = 2;
        p.MpfSourceRoot = "song";
        p.MpfSourceDifficulty = mpfDifficulty;
        p.LinkedFiles = lightPackagePath == null ? null : new(StringComparer.Ordinal);
        bool Link(string role, string? source)
        {
            // 解包缓存、旧工程伴生目录和应用内置资源都不能成为轻量工程的外部依赖。
            if (source == null || p.LinkedFiles == null ||
                ChartExport.Inside(source, ProjectBackups.UserDirectory) || ChartExport.Inside(source, Paths.Assets) ||
                project.PackageDirectory != null && ChartExport.Inside(source, project.PackageDirectory)) return false;
            string relative = Path.GetRelativePath(Path.GetDirectoryName(lightPackagePath!)!, source).Replace('\\', '/');
            if (Path.IsPathRooted(relative)) return false; // Windows 跨盘无法相对定位，改为随包携带。
            p.LinkedFiles.Add(role, relative);
            return true;
        }
        bool externalChart = Link(nameof(p.Chart), project.Chart);
        p.Chart = project.Chart == null || externalChart ? null : "song/" + files.Copy(project.Chart, Path.GetFileName(project.Chart));
        string NameFor(string source)
        {
            if (songRoot != null)
            {
                string name = Path.GetRelativePath(songRoot, source).Replace('\\', '/');
                if (!Path.IsPathRooted(name) && !ProjectSnapshotFiles.WorkingName(name))
                    return ProjectSnapshotFiles.Name(name);
            }
            return "assets/" + Component(names.GetValueOrDefault(source) ?? Path.GetFileName(source));
        }
        string? Resource(string? source) => source == null ? null : "song/" + files.Copy(source, NameFor(source));
        p.Audio = Link(nameof(p.Audio), project.Audio) ? null : Resource(project.Audio);
        p.Jacket = Link(nameof(p.Jacket), project.Jacket) ? null : Resource(project.Jacket);

        string Local(string token) => Path.GetFullPath(token.Replace('\\', Path.DirectorySeparatorChar),
            songRoot ?? Environment.CurrentDirectory);
        string? embeddedSong = project.Lightweight && project.PackageDirectory != null
            ? Path.Combine(project.PackageDirectory, "song") : null;
        string? AuthoredSource(string name) => embeddedSong != null && SongFiles.Existing(embeddedSong, name) is { } embedded
            ? embedded : songRoot == null ? null : SongFiles.Existing(songRoot, name);
        void Text(string relative, string value)
        {
            cancellation.ThrowIfCancellationRequested();
            using var stream = new FileStream(Path.Combine(song, ProjectSnapshotFiles.Name(relative)), FileMode.CreateNew);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.Write(value);
        }

        if (songRoot != null)
        {
            if (!externalChart)
                foreach (string relative in performanceAudio)
                    files.Copy(Path.Combine(songRoot, relative), relative);
            // 取与游戏相同的 ENCORE / SHATTER 字段覆盖结果，仅收集本难度实际适用的音频、试听与曲绘。
            var songInfo = SongInfo.Read(songRoot);
            var view = songInfo?.Effective(stem);
            var active = new[] { view?.AudioId, view?.PreviewId, view?.Jacket }.Where(n => !string.IsNullOrWhiteSpace(n))
                .ToHashSet(StringComparer.Ordinal);
            foreach (string name in new[] { "info.json", "song.json", SongInfo.ShatterFile })
            {
                if (name == SongInfo.ShatterFile && songInfo?.UsesShatter(stem) != true) continue;
                if (SongFiles.Existing(songRoot, name) is not { } path) continue;
                var info = ObjectFile(path, 4);
                foreach (var item in MetaReferences(info))
                {
                    string token = item.Node[item.Key]!.ToString();
                    string source = SongFiles.Existing(songRoot, token.Replace('\\', Path.DirectorySeparatorChar)) ?? Local(token);
                    string relative = NameFor(source);
                    if (lightPackagePath == null && active.Contains(token) && File.Exists(source)) files.Copy(source, relative);
                    if (relative != token) item.Node[item.Key] = relative;
                }
                Text(name, info.ToJsonString(Compact));
            }
            string sourceStem = Path.GetFileNameWithoutExtension(project.Chart ?? project.Gimmick ?? project.Images) ?? stem;
            foreach (string name in new[] { stem + ".vsv", sourceStem + ".vsv", "GLOBAL.vsv", stem + "_story.json", "story.json" }
                .Distinct(StringComparer.OrdinalIgnoreCase))
                if (AuthoredSource(name) is { } path) files.Copy(path, name);

            // 包含因旧式字幕优先而暂时隐藏的命名字幕。显式工作副本由下方的编辑快照覆盖。
            var subtitles = texts.Keys.Concat(project.TextFiles?.Keys.AsEnumerable() ?? []).Select(id => Subtitle(stem, id))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string path in Directory.EnumerateFiles(songRoot).Order(StringComparer.Ordinal))
            {
                string name = Path.GetFileName(path);
                bool caption = name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) &&
                    (name.Equals(stem + "_text.txt", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith(stem + "_text_", StringComparison.OrdinalIgnoreCase));
                bool jacket = IsCover(path) && (Regex.IsMatch(name, @"^jacket\[\d+\]", RegexOptions.IgnoreCase) ||
                    jacketNames.Contains(name) ||
                    project.Jacket == null && Path.GetFileNameWithoutExtension(path).Equals("jacket", StringComparison.OrdinalIgnoreCase));
                if ((caption && !subtitles.Contains(name)) || jacket && lightPackagePath == null) files.Copy(path, name);
            }
            string jackets = Path.Combine(songRoot, "Jackets");
            if (lightPackagePath == null && Directory.Exists(jackets))
                foreach (string path in Directory.EnumerateFiles(jackets).Where(IsCover).Order(StringComparer.Ordinal))
                    files.Copy(path, "Jackets/" + Path.GetFileName(path));
        }

        if (frozenMpf != null)
        {
            foreach (var (name, source) in frozenMpf)
            {
                cancellation.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.Combine(song, "cmpf"));
                using var output = new FileStream(Path.Combine(song, "cmpf", Component(name)), FileMode.CreateNew);
                source.CopyTo(output);
            }
        }
        else if (HostAssets.MpfRoot(project) is { } mpfRoot)
            foreach (string path in MpfSourceCatalog.FindProjectFiles(mpfRoot, mpfDifficulty))
                files.Copy(path, "cmpf/" + Path.GetFileName(path));

        // 保留 GLOBAL 回退和 _ENCORE_* 源文件名。V1 的 *.editor 临时命名才还原为原始难度。
        string AuthoredName(string? source, string ext) =>
            source == null || source.EndsWith(".editor" + ext, StringComparison.OrdinalIgnoreCase)
                ? stem + ext : Component(Path.GetFileName(source));
        p.Gimmick = "song/" + AuthoredName(project.Gimmick, ".vsm");
        string body = RewriteStories(vsm, token =>
        {
            if (embeddedSong != null && !Path.IsPathRooted(token) && !ProjectSnapshotFiles.WorkingName(token) &&
                File.Exists(Path.Combine(embeddedSong, token)))
                return storyPaths[token] = files.Copy(Path.Combine(embeddedSong, token), token);
            string source = Local(token);
            return storyPaths[token] = files.Copy(source, NameFor(source));
        });
        using (var stream = new FileStream(Path.Combine(directory, p.Gimmick), FileMode.CreateNew))
        {
            stream.Write(preamble);
            using var writer = new StreamWriter(stream, encoding);
            writer.Write(body);
        }
        p.Images = null;
        p.ImagePathsRelativeToVsp = externalChart;
        if (hasVsp || externalChart)
        {
            string imageName = AuthoredName(vspSource, ".vsp");
            p.Images = "song/" + imageName;
            string rewritten = VspDocument.Rewrite(vsp, token =>
            {
                string source = Path.GetFullPath(token.Replace('\\', Path.DirectorySeparatorChar), imageRoot);
                return files.Image(source, NameFor(source), hashes.GetValueOrDefault(source));
            });
            Text(imageName, rewritten);
        }
        p.WindowMotion = null;
        string? mergedWindowSource = null;
        if (config.Path != null || config.Root.Count != 0)
        {
            // 独立窗口文档保留全部扩展字段，另存同目录 CGMK；已由加载器合并的 FILE 指针则移除。
            string name = config.Standalone ? "window_movement.json" : stem + "_cgmk_config.json";
            if (config.Standalone && songRoot != null &&
                SongFiles.Existing(songRoot, stem + "_cgmk_config.json", "cgmk_config.json") is { } cgmk)
            {
                // 此时显式文档只覆盖窗口设置，其余 CGMK 仍是活动源，连它自己的 FILE 引用一并迁移。
                var fallback = ObjectFile(cgmk, 32);
                if (fallback["ECG_WINDOW_MOVEMENT_FILE"] is JsonValue fallbackLink)
                {
                    string source = Path.GetFullPath(fallbackLink.ToString(), Path.GetDirectoryName(cgmk)!);
                    if (source == config.Path) fallback["ECG_WINDOW_MOVEMENT_FILE"] = name;
                    else
                    {
                        string relative = NameFor(source);
                        if (relative.Equals(name, StringComparison.OrdinalIgnoreCase)) relative = "assets/" + name;
                        fallback["ECG_WINDOW_MOVEMENT_FILE"] = files.Copy(source, relative);
                    }
                }
                Text(Path.GetFileName(cgmk), fallback.ToJsonString(Compact));
            }
            var node = (JsonObject)config.Root.DeepClone();
            if (node["ECG_WINDOW_MOVEMENT_FILE"] is JsonValue link)
            {
                if (node[WindowMotionConfig.EventsKey] is JsonArray)
                {
                    // 原始 CGMK 自带事件时，FILE 一直被忽略，不能把未合并的旁边源文件删掉。
                    if (config.Path != null && ObjectFile(config.Path, 32)[WindowMotionConfig.EventsKey] == null)
                        mergedWindowSource = Path.GetFullPath(link.ToString(), Path.GetDirectoryName(config.Path)!);
                    node.Remove("ECG_WINDOW_MOVEMENT_FILE");
                }
                else
                {
                    string path = Path.GetFullPath(link.ToString(), Path.GetDirectoryName(config.Path!)!);
                    node["ECG_WINDOW_MOVEMENT_FILE"] = files.Copy(path, NameFor(path));
                }
            }
            Text(name, node.ToJsonString(Compact));
            p.WindowMotion = "song/" + name;
        }
        if (songRoot != null && SongFiles.Existing(songRoot, "window_movement.json") is { } side &&
            !config.Standalone && Path.GetFullPath(side) != mergedWindowSource)
            files.Copy(side, "window_movement.json");

        p.TextFiles = new(StringComparer.Ordinal);
        foreach (var pair in texts)
        {
            string name = Subtitle(stem, pair.Key);
            Text(name, pair.Value);
            p.TextFiles.Add(pair.Key, "song/" + name);
        }
        // 引擎的轨数/文本大小预算可能使合法 V1 显式字幕未进入编辑视图。保留这类源文件及其关联。
        if (project.TextFiles != null)
            foreach (var pair in project.TextFiles.Where(pair => !texts.ContainsKey(pair.Key)))
            {
                string name = Subtitle(stem, pair.Key);
                p.TextFiles.Add(pair.Key, "song/" + files.Copy(pair.Value, name));
            }
        var manifest = (JsonObject)AppJson.Node(p, Compact)!;
        manifest.Remove(nameof(p.AudioDelayMs));
        manifest.Remove(nameof(p.VisualDelayMs));
        File.WriteAllText(Path.Combine(directory, ManifestName), manifest.ToJsonString(Compact));
        return ReadManifest(directory, lightPackagePath);
    }

    static bool IsCover(string path) => Path.GetExtension(path).ToLowerInvariant() is ".png" or ".gif" or ".jpg" or ".jpeg";

    static string Subtitle(string stem, string id) => stem + "_text" + (id.Length == 0 ? "" : "_" + Component(id)) + ".txt";

    static string Component(string value) => ProjectSnapshotFiles.Name(value).Contains('/')
        ? throw new InvalidDataException("Expected one project filename component: " + value) : value;

    static IEnumerable<(JsonObject Node, string Key)> MetaReferences(JsonObject info)
    {
        foreach (var node in new[] { info, info["enc_data"] as JsonObject })
            if (node != null)
                foreach (string key in new[] { "audio_id", "jacket", "preview_id" })
                    if (node[key] is JsonValue value && value.TryGetValue<string>(out var token) && token.Length > 0)
                        yield return (node, key);
    }

    static string RewriteStories(string source, Func<string,string> map) =>
        Regex.Replace(source, @"(?<![^\r\n])([^\S\r\n]*![^\S\r\n]*story[^\S\r\n]*:[^\S\r\n]*)([^\r\n]*)", match =>
        {
            string tail = match.Groups[2].Value;
            int comment = tail.IndexOf("//", StringComparison.Ordinal);
            string field = comment >= 0 ? tail[..comment] : tail;
            string token = field.Trim();
            return token.Length == 0 ? match.Value : match.Groups[1].Value +
                field.Replace(token, map(token), StringComparison.Ordinal) + (comment >= 0 ? tail[comment..] : "");
        });
}
