// 将导出快照转换为具体文件计划，再按计划写入演出文件及其依赖。

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using KuroakiGimmick.Core.Editing;
using KuroakiGimmick.Core.Windows;

namespace KuroakiGimmick.Core;

/// <summary>
/// 谱面导出：写出 VSM、VSM + cgmk 配置，或当前谱面与其资源。先 Prepare 出完整计划（含哈希）再 Write，
/// 源 VSM 仅在开启覆盖并再次确认后可替换；同名图片按内容复用或改名。
/// </summary>
public static class ChartExport
{
    static readonly StringComparison PathComparison = StringComparison.OrdinalIgnoreCase;
    static readonly HashSet<string> ToolDirectories = new(StringComparer.OrdinalIgnoreCase)
    { ".kuroaki", ".git", ".svn", "__MACOSX", "node_modules", "bin", "obj", "dist", ".vs", ".idea" };

    // iOS Documents 可能以 /var 开头，而文件选择器和工作目录可能返回 /private/var。
    // 只展开 Apple 系统根目录的这一条固定映射，不能用 realpath 跟随用户目录中的链接。
    static readonly bool AppleVarAlias = (OperatingSystem.IsIOS() || OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
        && new DirectoryInfo("/var").LinkTarget is "private/var" or "/private/var";

    static string ExportPath(string path)
    {
        string full = Path.GetFullPath(path);
        return AppleVarAlias && (full == "/var" || full.StartsWith("/var/", StringComparison.Ordinal))
            ? "/private" + full : full;
    }

    /// <summary>判断 <paramref name="path"/> 是否等于 <paramref name="directory"/> 或位于其内部；用于阻止导出目标与源目录相互嵌套。</summary>
    /// <param name="path">候选路径。</param>
    /// <param name="directory">参照目录。</param>
    /// <returns>路径等于该目录或位于其下时为 true。</returns>
    public static bool Inside(string path, string directory)
    {
        string full = ExportPath(path).TrimEnd(Path.DirectorySeparatorChar);
        string root = ExportPath(directory).TrimEnd(Path.DirectorySeparatorChar);
        return full.Equals(root, PathComparison) || full.StartsWith(root + Path.DirectorySeparatorChar, PathComparison);
    }
    static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    static string HashFile(string path, CancellationToken cancellation = default)
    {
        using var stream = File.OpenRead(path);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[128 * 1024];
        int read;
        while ((read = stream.Read(buffer)) > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, read);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
    static void NoLinks(string path)
    {
        // 连父目录一起检查：链接目录下的普通子项同样会把写入引到预定导出根之外。
        path = ExportPath(path);
        FileSystemInfo? item = File.Exists(path) ? new FileInfo(path) : new DirectoryInfo(path);
        for (; item != null; item = item is FileInfo file ? file.Directory : ((DirectoryInfo)item).Parent)
            if (ExportFiles.IsLinked(item))
                throw new IOException("Linked paths are not exported: " + item.FullName);
    }
    /// <summary>
    /// 校验并归一化输出内相对路径：拒绝绝对路径、. 与 ..、控制字符、Windows 非法字符、结尾空格或点，以及 CON/PRN/LPT1 等保留名。
    /// 目的是让同一份导出结果在 Windows/macOS/Linux 上都能原样解包。
    /// </summary>
    internal static string Portable(string name)
    {
        name = name.Replace('\\', '/');
        if (string.IsNullOrWhiteSpace(name) || name.StartsWith('/') || name.Split('/').Any(p =>
            p is "" or "." or ".." || p.EndsWith(' ') || p.EndsWith('.') || p.Any(c => c < 32 || "<>:\"|?*".Contains(c))))
            throw new IOException("Non-portable export path: " + name);
        foreach (string part in name.Split('/'))
            if (Regex.IsMatch(part.Split('.')[0], @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                throw new IOException("Reserved portable filename: " + part);
        return name;
    }
    /// <summary>排除系统垃圾文件与编辑器自身产物（.sgv.json、.editor.*、备份、暂存），避免把工作副本混进导出的谱面文件夹。</summary>
    static bool IgnoreFile(string path)
    {
        string name = Path.GetFileName(path);
        return name is ".DS_Store" or "Thumbs.db" || name.StartsWith("._", StringComparison.Ordinal) ||
            name.EndsWith(".sgv.json", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".editor.vsm", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".editor.vsp", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".editor_cgmk_config.json", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) ||
            name.Contains(".save-journal.", StringComparison.Ordinal) || name.Contains(".tmp-", StringComparison.Ordinal) || name.StartsWith(".kuroaki-", StringComparison.Ordinal);
    }

    /// <summary>
    /// 只做规划：确定每个输出项的字节来源、长度和 SHA-256，并收集需要呈现给用户的警告，不写任何文件。
    /// 任何冲突（同名映射、未允许覆盖的目标、要覆盖源文件、路径不可移植、含符号链接）都在这里抛出，让 Write 阶段没有意外。
    /// </summary>
    /// <param name="input">已捕获的导出输入。</param>
    /// <param name="kind">导出形态。</param>
    /// <param name="destination">导出目标路径。</param>
    /// <param name="cancellation">用于请求取消本次操作的令牌。</param>
    /// <param name="overwrite">是否允许替换已有输出文件。</param>
    /// <param name="putImageGimmickIntoAssetsFolder">是否将图片汇集到 Assets 子目录。</param>
    /// <returns>包含输出清单及诊断的导出计划。</returns>
    /// <exception cref="FileNotFoundException">导出所需的资源或声明文件缺失。</exception>
    /// <exception cref="IOException">导出名称冲突、目标不安全或整包大小超限。</exception>
    public static ChartExportPlan Prepare(ChartExportInput input, ChartExportKind kind, string destination,
        CancellationToken cancellation = default, bool overwrite = false, bool putImageGimmickIntoAssetsFolder = false)
    {
        destination = ExportPath(destination);
        string baseDir = kind == ChartExportKind.ChartFolder ? destination : Path.GetDirectoryName(destination)!;
        var warnings = new List<string>();
        var files = new Dictionary<string, ChartExportPlan.Item>(StringComparer.OrdinalIgnoreCase);
        void Bytes(string name, byte[] data)
        {
            name = Portable(name);
            files[name] = new(name, null, data.ToArray(), data.LongLength, Hash(data));
        }
        void Copy(string name, string path, bool replace = false)
        {
            cancellation.ThrowIfCancellationRequested();
            name = Portable(name);
            path = ExportPath(path);
            if (!File.Exists(path)) throw new FileNotFoundException("Export dependency missing.", path);
            NoLinks(path);
            if (files.TryGetValue(name, out var prior))
            {
                // 同一源文件重复登记是幂等的；不同源落到同一输出名必须报错，否则会静默丢掉一份资源。
                if (prior.Source == path) return;
                if (!replace) throw new IOException("Two resources map to the same output name: " + name);
            }
            var info = new FileInfo(path);
            Register(new(name, path, null, info.Length, HashFile(path, cancellation)));
        }
        void Register(ChartExportPlan.Item item)
        {
            files[item.Name] = item;
            // 20000 个文件 / 20 GiB 的硬上限：防止误选家目录之类的根目录被整个复制。
            if (ChartLoadLimits.Exceeds(files.Count, 20000) || ChartLoadLimits.Exceeds(files.Values.Sum(f => f.Length), 20L * 1024 * 1024 * 1024))
                throw new IOException("Chart Folder exceeds 20000 files or 20 GiB. Use a dedicated song folder.");
        }
        string stem = ChartExportInput.Stem(input.Project);
        byte[] configBytes = Encoding.UTF8.GetBytes(input.ConfigText);
        bool legacyImageNameFallback = false;
        static bool EditorAssetPath(string path) => path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => part.EndsWith(".editor-assets", StringComparison.OrdinalIgnoreCase));
        var imagesByPath = new Dictionary<string, string>(StringComparer.Ordinal);
        var imagesByContent = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int renamed = 0;
        bool mergeImageFolder = false;
        string ImageResource(string id, string path)
        {
            cancellation.ThrowIfCancellationRequested();
            path = ExportPath(path);
            if (imagesByPath.TryGetValue(path, out string? resolved)) return resolved;
            NoLinks(path);
            string fileName;
            if (input.ImageOriginalNames != null && input.ImageOriginalNames.TryGetValue(path, out string? original) && !string.IsNullOrWhiteSpace(original))
                fileName = Path.GetFileName(original);
            else
            {
                fileName = Path.GetFileName(path);
                // 旧版工程可能只保留了以 SHA 命名的暂存文件，原始导入文件名已缺失。
                string basis = Path.GetFileNameWithoutExtension(fileName);
                if (EditorAssetPath(path) && basis.Length == 64 && basis.All(Uri.IsHexDigit))
                {
                    fileName = id + Path.GetExtension(fileName);
                    legacyImageNameFallback = true;
                }
            }
            fileName = Portable(fileName);
            if (fileName.Contains('/')) throw new IOException("Image gimmick filename must be a single file name: " + fileName);
            string prefix = putImageGimmickIntoAssetsFolder ? "Assets/" : "";
            string stem = Path.GetFileNameWithoutExtension(fileName), extension = Path.GetExtension(fileName);
            long length = new FileInfo(path).Length;
            string hash = HashFile(path, cancellation);
            string key = hash + ":" + fileName;
            if (imagesByContent.TryGetValue(key, out resolved)) return imagesByPath[path] = resolved;
            // 同时检查本批次和目标目录。不同内容绝不互相覆盖；已有的 _2、_3 也可复用。
            for (int suffix = 1; ; suffix++)
            {
                cancellation.ThrowIfCancellationRequested();
                string name = prefix + (suffix == 1 ? fileName : $"{stem}_{suffix}{extension}");
                if (files.TryGetValue(name, out var prior))
                {
                    if (prior.Length != length || prior.Sha256 != hash) continue;
                    name = prior.Name;
                }
                string output = Path.Combine(baseDir, name);
                NoLinks(output);
                if (Directory.Exists(output)) continue;
                bool reuse = File.Exists(output);
                if (reuse && kind == ChartExportKind.ChartFolder) mergeImageFolder = true;
                if (reuse && (new FileInfo(output).Length != length || HashFile(output, cancellation) != hash))
                    continue;
                if (suffix > 1) renamed++;
                Register(new(name, path, null, length, hash) { Image = true, Reuse = reuse });
                return imagesByPath[path] = imagesByContent[key] = name;
            }
        }
        string RewrittenVsp()
        {
            string body;
            if (input.ImageText != null) body = input.ImageText;
            else if (input.Images != null)
            {
                if (!File.Exists(input.Images)) throw new FileNotFoundException("VSP dependency missing.", input.Images);
                NoLinks(input.Images);
                body = File.ReadAllText(input.Images);
            }
            else throw new InvalidOperationException("VSP export requires an attached or authored VSP.");
            string? root = input.ImageRoot;
            root ??= input.Images == null ? SongFiles.Root(input.Project) : Path.GetDirectoryName(Path.GetFullPath(input.Images));
            root ??= SongFiles.Root(input.Project);
            if (root == null) throw new InvalidOperationException("Cannot resolve the VSP image resource root.");
            return VspDocument.Rewrite(body, (id, token) => ImageResource(id,
                Path.GetFullPath(token.Replace('\\', Path.DirectorySeparatorChar), root)));
        }
        if (kind == ChartExportKind.VspAndAssets)
        {
            if (!destination.EndsWith(".vsp", StringComparison.OrdinalIgnoreCase)) destination += ".vsp";
            string body = RewrittenVsp();
            Bytes(Path.GetFileName(destination), Encoding.UTF8.GetBytes(body));
            warnings.Add(putImageGimmickIntoAssetsFolder
                ? "Standalone VSP package: image resources are exported as Assets/<original filename>."
                : "Standalone VSP package: image resources are exported beside the VSP with their original filenames.");
            if (legacyImageNameFallback)
                warnings.Add("Legacy hashed editor image names were exported using their VSP image IDs because older projects did not preserve the original filenames.");
            warnings.Add("VSP + Assets does not include VSM, cgmk config, subtitles, audio or chart files.");
        }
        else if (kind != ChartExportKind.ChartFolder)
        {
            if (!destination.EndsWith(".vsm", StringComparison.OrdinalIgnoreCase)) destination += ".vsm";
            Bytes(Path.GetFileName(destination), input.VsmBytes);
            if (kind == ChartExportKind.VsmAndConfig)
                Bytes(Path.GetFileNameWithoutExtension(destination) + "_cgmk_config.json", configBytes);
            else warnings.Add("VSM only: window movement and cgmk settings are NOT included.");
            warnings.Add("Images, subtitles, VSV and audio stay external. Keep the original chart resources.");
            if (input.VsmText.Split('\n').Any(line => line.Trim() == "mpf"))
                warnings.Add("External cmpf/*.vsmpf scripts are NOT bundled in VSM-only exports. Use Chart Folder export to include referenced scripts.");
            if (input.ImageText != null) warnings.Add("Authored VSP and image files are NOT included. Use Chart Folder for imported images.");
            if (input.TextSources?.Count > 0) warnings.Add("Edited subtitle contents are NOT included. Use Chart Folder to include text files.");
        }
        else
        {
            string chart = input.Project.Chart ?? throw new InvalidOperationException("Chart Folder requires an attached VSC/VSB.");
            chart = ExportPath(chart);
            string root = Path.GetDirectoryName(chart)!;
            // 目标与源互不嵌套，避免污染源谱面目录。
            if (Inside(destination, root) || Inside(root, destination))
                throw new IOException("Choose a NEW folder outside the source chart folder and its parents.");
            if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Source chart folder missing: " + root);
            NoLinks(root);
            bool ToolPath(string path) => Path.GetRelativePath(root, path)
                .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part =>
                    ToolDirectories.Contains(part) || part.EndsWith(".editor-assets", StringComparison.OrdinalIgnoreCase) ||
                    part.EndsWith(".editor-texts", StringComparison.OrdinalIgnoreCase) || part.StartsWith(".kuroaki-", StringComparison.OrdinalIgnoreCase));
            void Dependency(string path)
            {
                path = ExportPath(path);
                if (!Inside(path, root) || ToolPath(path) || IgnoreFile(path))
                    throw new IOException("Export dependency must be a song resource outside editor/cache folders: " + path);
                Copy(Path.GetRelativePath(root, path), path);
            }
            Dependency(chart);
            foreach (string path in input.Dependencies ?? []) Dependency(path);
            // 元数据及当前难度的音乐、封面、试听资源保留原相对路径。
            foreach (string name in new[] { "info.json", "song.json", SongInfo.ShatterFile })
                if (SongFiles.Existing(root, name) is { } path) Dependency(path);
            var song = SongInfo.Read(root)?.Effective(stem);
            foreach (string? name in new[] { song?.AudioId, song?.Jacket, song?.PreviewId })
                if (name != null) Dependency(Path.GetFullPath(name.Replace('\\', Path.DirectorySeparatorChar), root));
            foreach (string name in new[] { stem + ".vsv", "GLOBAL.vsv" })
                if (SongFiles.Existing(root, name) is { } path) Dependency(path);
            var sourceChart = new Chart();
            HostCharts.ReplaceModsText(sourceChart, input.VsmText, "export.vsm");
            // MPF 按难度保存在 VSM 之外，Chart Folder 导出须包括实际选中的难度脚本或 GLOBAL 回退文件。
            var mpfSources = HostAssets.ResolveMpfSources(input.Project);
            warnings.AddRange(mpfSources.Errors);
            int includedMpf = 0;
            foreach (string function in sourceChart.PerFrame.Select(f => f.Function).Distinct(StringComparer.Ordinal))
            {
                if (mpfSources.Files.TryGetValue(function, out string? sourceMpf))
                {
                    // 脚本可能与独立附加的 VSM 同目录。按目标难度导出，使重新打开时选中同一程序。
                    Copy("cmpf/" + stem + "." + function + ".vsmpf", sourceMpf);
                    includedMpf++;
                }
                else if (sourceChart.ObjectName == "obj_custom_gimmick")
                    warnings.Add("No external MPF script found for '" + function + "' (difficulty "
                        + mpfSources.Difficulty + "). If this is not an installed native function, playback requires its cmpf script.");
            }
            if (includedMpf > 0)
                warnings.Add("CGMK 1.14.2 MPF scripts are included under cmpf/. Install the matching Custom Gimmicks mod to run them in the game.");
            if (sourceChart.Mods.Any(e => e.Name == EpisodeScript.ModName) && EpisodeScript.Find(input.Project, sourceChart) is { } story)
            {
                if (input.Project.Lightweight && input.Project.PackageDirectory is { } package &&
                    Inside(story, Path.Combine(package, "song")))
                    Copy(Path.GetRelativePath(Path.Combine(package, "song"), story), story, replace: true);
                else Dependency(story);
            }
            var project = input.Project.Copy();
            // 游戏目录附带的 JSON 仍使用外部文件引用协议。
            project.Version = 1;
            project.CreatedWith = null;
            project.Chart = Path.GetRelativePath(root, chart).Replace('\\', '/');
            project.MpfSourceRoot = ".";
            project.MpfSourceDifficulty = stem;
            project.Gimmick = stem + ".vsm";
            project.WindowMotion = stem + "_cgmk_config.json";
            // 当前难度的编辑内容覆盖依赖同名项，其它难度不参与导出。
            Bytes(project.Gimmick, input.VsmBytes);
            Bytes(project.WindowMotion, configBytes);
            if (input.TextSources != null)
            {
                project.TextFiles = new(StringComparer.Ordinal);
                if (!input.TextSources.ContainsKey("")) files.Remove(stem + "_text.txt");
                foreach (var pair in input.TextSources)
                {
                    string name = Portable(stem + "_text" + (pair.Key.Length == 0 ? "" : "_" + pair.Key) + ".txt");
                    if (project.TextFiles.Values.Contains(name, StringComparer.OrdinalIgnoreCase)) throw new IOException("Text IDs collide on the target platform.");
                    Bytes(name, Encoding.UTF8.GetBytes(pair.Value));
                    project.TextFiles.Add(pair.Key, name);
                }
            }
            else
            {
                project.TextFiles = new(StringComparer.Ordinal);
                foreach (var track in CustomText.Load(input.Project, sourceChart, enabled: true).Tracks)
                {
                    string name = Portable(stem + "_text" + (track.Id.Length == 0 ? "" : "_" + track.Id) + ".txt");
                    Copy(name, track.Path);
                    project.TextFiles.Add(track.Id, name);
                }
            }
            // 非 VSP 资源保留原目录语义；VSP 图片单独走 ImageResource，绝不再把 .kuroaki、暂存目录或路径哈希泄漏到成品。
            string Resource(string path)
            {
                path = ExportPath(path);
                string name = Inside(path, root) && !ToolPath(path) && !IgnoreFile(path) ? Path.GetRelativePath(root, path).Replace('\\', '/') :
                    "resources/" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..12].ToLowerInvariant() + "_" + Path.GetFileName(path);
                Copy(name, path);
                return name;
            }
            string? OptionalResource(string? path) => path == null ? null : Resource(path);
            project.Audio = OptionalResource(project.Audio);
            project.Jacket = OptionalResource(project.Jacket);
            if (input.Project.Audio != null && !Inside(input.Project.Audio, root))
                warnings.Add("Attached external audio is included for Kuroaki; game song metadata is not rewritten.");
            // 这些 manifest 自身可能引用任意文件。对未知 schema 不能声称已经重定基准，因此要求它们本来就在歌曲目录内。
            string? InternalOnly(string? path)
            {
                if (path == null) return null;
                path = ExportPath(path);
                if (!Inside(path, root)) throw new IOException("Move explicitly attached preview manifests/assets into the song folder before Chart Folder export: " + path);
                if (ToolPath(path)) throw new IOException("Preview manifests/assets must be outside editor/cache folders: " + path);
                if (File.Exists(path)) Dependency(path);
                return Path.GetRelativePath(root, path).Replace('\\', '/');
            }
            project.FxProfile = InternalOnly(project.FxProfile);
            project.GameUi = InternalOnly(project.GameUi);
            project.GimmickAssets = InternalOnly(project.GimmickAssets);
            project.GimmickDefinition = InternalOnly(project.GimmickDefinition);
            if (input.ImageText != null || input.Images != null)
            {
                // 与独立 VSP 导出共用资源改写规则，产物使用可移植、可辨认的文件名。
                string body = RewrittenVsp();
                project.Images = stem + ".vsp";
                project.ImagePathsRelativeToVsp = false;
                Bytes(project.Images, Encoding.UTF8.GetBytes(body));
                warnings.Add(putImageGimmickIntoAssetsFolder
                    ? "Image gimmick resources are exported as Assets/<original filename>."
                    : "Image gimmick resources are exported at the chart root with their original filenames.");
                if (legacyImageNameFallback)
                    warnings.Add("Legacy hashed editor image names were exported using their VSP image IDs because older projects did not preserve the original filenames.");
            }
            else
            {
                project.Images = null;
                project.ImagePathsRelativeToVsp = false;
            }
            Bytes("Kuroaki.sgv.json", Encoding.UTF8.GetBytes(AppJson.Serialize(project, ViewerProject.Json)));
            warnings.Add("Includes the current chart and its referenced resources only. Other difficulties, unrelated files and editor backups are excluded.");
            warnings.Add("Kuroaki.sgv.json retains E markers. Game compatibility still depends on the target game and required mods.");
            if (chart.EndsWith(".vsc", StringComparison.OrdinalIgnoreCase))
            {
                // 音符只读，Chart Folder 按字节复制源 VSC。记录来源方言，可防止后续写出器因支持 CSM 3.4 第五列而意外升级 Legacy 文件。
                warnings.Add(input.VscDialect == VscDialect.Csm340
                    ? "CSM 3.4 VSC detected from the source fifth column; the source VSC is copied byte-for-byte and remains CSM 3.4 format."
                    : "Legacy VSC detected; the source VSC is copied byte-for-byte and no CSM 3.4 modExtra column is added.");
            }
            else if (chart.EndsWith(".vsb", StringComparison.OrdinalIgnoreCase))
                warnings.Add("VSB stays byte-for-byte unchanged; edited events are written to the external VSM companion.");
        }
        if (input.Notices.Length > 0) warnings.Add($"Current preview has {input.Notices.Length} diagnostic notice(s); export does not certify their game support.");
        if (JsonNode.Parse(input.ConfigText) is JsonObject config &&
            ((config[WindowMotionConfig.EventsKey] as JsonArray)?.Count > 0 || (config[WindowMotionConfig.BindingsKey] as JsonArray)?.Count > 0))
            warnings.Add("Window choreography requires the matching ExtCustomGimmick installation in the game.");
        NoLinks(destination);
        if (kind == ChartExportKind.ChartFolder && (File.Exists(destination) ||
            !overwrite && Directory.Exists(destination) && !mergeImageFolder))
            throw new IOException("Chart Folder destination already exists. Choose a new folder name.");
        var protectedPaths = input.ProtectedPaths.Select(ExportPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (input.Project.Gimmick != null) protectedPaths.Add(ExportPath(input.Project.Gimmick));
        ChartExportPlan.VsmReplacement? sourceVsm = null;
        foreach (var item in files.Values)
        {
            if (item.Reuse) continue;
            string output = Path.GetFullPath(item.Name, baseDir);
            NoLinks(output);
            if (protectedPaths.Contains(output))
            {
                // 另存工程后 Gimmick 指向 .editor.vsm，导入时的原始 VSM 仍在 ProtectedPaths 中。
                // 只有原始 VSM 可以进入二次确认，不开放编辑器工作副本、配置、谱面或 VSP。
                if (!overwrite || kind is not (ChartExportKind.Vsm or ChartExportKind.VsmAndConfig)
                    || output != destination || IgnoreFile(output) || !File.Exists(output)
                    || Inside(output, Path.Combine(ProjectBackups.UserDirectory, "ProjectWorkspaces")))
                    throw new IOException("Refusing to overwrite a source file: " + output);
                string backup = output + $".{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.bak";
                sourceVsm = new(output, HashFile(output, cancellation), backup);
            }
            ExportFiles.Validate(output, overwrite && !item.Image);
        }
        return new(kind, destination, files.Values.OrderBy(f => f.Name, StringComparer.Ordinal), warnings, overwrite)
        {
            SourceVsm = sourceVsm, RenamedImages = renamed, MergeImageFolder = mergeImageFolder
        };
    }

    /// <summary>先暂存并校验全部字节，再发布；覆盖时备份旧文件，失败则回滚。</summary>
    /// <param name="plan">要执行的导出计划。</param>
    /// <param name="cancellation">用于请求取消本次操作的令牌。</param>
    /// <param name="progress">发布文件时报告进度的回调。</param>
    /// <param name="confirmSourceVsm">用户已在预览后单独确认覆盖源 VSM，仅对本次写入有效。</param>
    /// <exception cref="OperationCanceledException">在暂存、校验或逐文件发布期间观察到取消请求。</exception>
    /// <exception cref="IOException">目标不允许写入、源数据与计划不符或文件无法发布。</exception>
    public static void Write(ChartExportPlan plan, CancellationToken cancellation = default, Action<string>? progress = null,
        bool confirmSourceVsm = false)
    {
        var source = plan.SourceVsm;
        if (source != null && (!plan.Overwrite || !confirmSourceVsm))
            throw new InvalidOperationException("Replacing the source VSM requires explicit confirmation.");
        bool folder = plan.Kind == ChartExportKind.ChartFolder;
        // 1. 在目标附近准备暂存目录，并记录需要在失败时恢复的文件。
        string parent = Path.GetDirectoryName(plan.Destination)!;
        string root = folder ? plan.Destination : parent;
        void Verify(string path, string hash)
        {
            NoLinks(path);
            if (!File.Exists(path) || HashFile(path, cancellation) != hash)
                throw new IOException("File changed since export review. Prepare the export again: " + path);
        }
        void VerifyReusedImages()
        {
            foreach (var image in plan.ReusedImages)
            {
                string output = Path.Combine(root, image.Name);
                Verify(output, image.Sha256);
                if (image.Source != output) Verify(image.Source!, image.Sha256);
            }
        }
        if (source != null)
        {
            Verify(source.Source, source.Sha256);
            ExportFiles.Validate(source.Backup, false);
        }
        NoLinks(parent);
        Directory.CreateDirectory(parent);
        NoLinks(parent);
        string stage = Path.Combine(parent, ".kuroaki-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        var committed = new List<(string Path, ChartExportPlan.Item Item)>();
        var backups = new Dictionary<string, string>();
        var createdDirectories = new List<string>();
        string backupRoot = Path.Combine(parent, ".kuroaki-export-backup-" + Guid.NewGuid().ToString("N"));
        bool succeeded = false;
        try
        {
            // 2. 在暂存区完成所有文件的写入，并逐项核对计划中的长度和 SHA-256。
            for (int i = 0; i < plan.Files.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                var item = plan.Files[i];
                progress?.Invoke($"Export {i + 1}/{plan.Files.Count}: {item.Name}");
                string target = Path.GetFullPath(Portable(item.Name), stage);
                // 即便 Portable 已校验过，落地前再确认一次没有逃出暂存目录。
                if (!Inside(target, stage)) throw new IOException("Export path escaped staging directory.");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    if (item.Data != null) output.Write(item.Data);
                    else
                    {
                        string inputPath = item.Source ?? throw new InvalidDataException("Missing export source.");
                        NoLinks(inputPath);
                        using var input = File.OpenRead(inputPath);
                        byte[] buffer = new byte[128 * 1024];
                        int read;
                        while ((read = input.Read(buffer)) > 0)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            output.Write(buffer, 0, read);
                        }
                    }
                    output.Flush(true);
                }
                // 与 Prepare 阶段记录的长度和哈希比对：源文件在导出途中被改动时整单作废，不提交任何输出。
                if (new FileInfo(target).Length != item.Length || HashFile(target, cancellation) != item.Sha256)
                    throw new IOException("Source changed while exporting; no output committed: " + item.Name);
            }
            cancellation.ThrowIfCancellationRequested();
            VerifyReusedImages();
            // 3. 新目录整体发布；已有目录先复查各目标，再逐个备份和发布。
            if (folder && !Directory.Exists(plan.Destination))
            {
                NoLinks(plan.Destination);
                Directory.Move(stage, plan.Destination);
            }
            else
            {
                if (folder && !plan.Overwrite && !plan.MergeImageFolder)
                    throw new IOException("Chart Folder destination already exists.");
                foreach (var item in plan.Files)
                {
                    string target = Path.Combine(root, item.Name);
                    NoLinks(target);
                    ExportFiles.Validate(target, plan.Overwrite && !item.Image);
                }
                // 已有目录按文件合并，不删除未包含在本次计划中的文件。
                foreach (var item in plan.Files)
                {
                    progress?.Invoke($"Publishing {committed.Count + 1}/{plan.Files.Count}: {item.Name}");
                    cancellation.ThrowIfCancellationRequested();
                    string target = Path.Combine(root, item.Name);
                    NoLinks(target);
                    bool replace = plan.Overwrite && !item.Image;
                    ExportFiles.Validate(target, replace);
                    var missing = new Stack<string>();
                    for (string? dir = Path.GetDirectoryName(target); dir != null && !Directory.Exists(dir); dir = Path.GetDirectoryName(dir))
                        missing.Push(dir);
                    while (missing.TryPop(out var dir))
                    {
                        Directory.CreateDirectory(dir);
                        createdDirectories.Add(dir);
                    }
                    if (source != null && target == source.Source)
                    {
                        // 原文件直接移到同目录的持久备份；若审阅后发生变化，回滚恢复最新字节。
                        File.Move(target, source.Backup, false);
                        backups.Add(target, source.Backup);
                        Verify(source.Backup, source.Sha256);
                    }
                    else if (replace && File.Exists(target))
                    {
                        Directory.CreateDirectory(backupRoot);
                        string backup = Path.Combine(backupRoot, backups.Count.ToString());
                        File.Move(target, backup, false);
                        backups.Add(target, backup);
                    }
                    // 移走旧文件后仍使用 no-overwrite，避免覆盖提交期间外部新建的文件。
                    File.Move(Path.Combine(stage, item.Name), target, false);
                    committed.Add((target, item));
                }
                VerifyReusedImages();
            }
            succeeded = true;
        }
        catch (Exception failure)
        {
            var rollbackErrors = new List<Exception>();
            // 按发布的逆序清理已提交条目，再恢复此前被替换的文件。
            foreach (var (path, item) in committed.AsEnumerable().Reverse())
            {
                try
                {
                    if (File.Exists(path) && HashFile(path) == item.Sha256) File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    rollbackErrors.Add(ex);
                }
            }
            foreach (var (target, backup) in backups)
            {
                try
                {
                    File.Move(backup, target, false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    rollbackErrors.Add(ex);
                }
            }
            foreach (string dir in createdDirectories.AsEnumerable().Reverse())
            {
                try
                {
                    if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    rollbackErrors.Add(ex);
                }
            }
            if (rollbackErrors.Count > 0)
                throw new AggregateException("Export failed; recovery files retained at " + backupRoot, new[] { failure }.Concat(rollbackErrors));
            throw;
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            if (Directory.Exists(backupRoot) && (succeeded || !Directory.EnumerateFileSystemEntries(backupRoot).Any()))
                Directory.Delete(backupRoot, true);
        }
    }
}
