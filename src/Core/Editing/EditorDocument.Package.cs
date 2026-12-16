namespace KuroakiGimmick.Core.Editing;

public sealed partial class EditorDocument
{
    internal string? OriginalSongRoot { get; private set; }
    bool packageResourceChanged, privateMpf;
    internal void MarkPackageResourceChanged()
    {
        packageResourceRevision++;
        packageResourceChanged = true;
        QueueRecovery();
    }

    /// <summary>首次编辑旧工程或歌曲脚本前复制当前难度和 GLOBAL 两套源。之后预览、编辑和保存共享相同的解析根。</summary>
    internal void EnsureEditableMpfSources()
    {
        string? root = HostAssets.MpfRoot(Project);
        if (root == null || privateMpf) return;
        if (Project.PackageDirectory is { } owned && Path.GetFullPath(root) == Path.Combine(owned, "song")) return;
        string difficulty = HostAssets.MpfDifficulty(Project);
        string folder = ProjectWorkspace.Create();
        string target = Directory.CreateDirectory(Path.Combine(folder, "cmpf")).FullName;
        foreach (string source in MpfSourceCatalog.FindProjectFiles(root, difficulty))
            File.Copy(source, Path.Combine(target, Path.GetFileName(source)));
        Project.MpfSourceRoot = folder;
        Project.MpfSourceDifficulty = difficulty;
        privateMpf = true;
    }

    /// <summary>在调用方的保存工作线程冻结工程，验证独立副本后原子发布。仅成功提交才切换文档的工作目录和干净基线。</summary>
    public Session SavePackage(string path, bool extreme = false, Action<string, double>? progress = null,
        CancellationToken token = default, bool resolveImageNameConflicts = false, ViewerProject? settings = null,
        bool lightweight = false)
    {
        path = Path.GetFullPath(path);
        if (!path.EndsWith(".sgv", StringComparison.OrdinalIgnoreCase)) path += ".sgv";
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string history = ProjectBackups.StorageRoot(path);
        Directory.CreateDirectory(history);
        // 同名并发保存直接报错；锁文件仅用于互斥，进程终止时操作系统释放句柄。
        using var guard = new FileStream(Path.Combine(history, "save.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        savedHashes.TryGetValue(path, out string? expected);
        void CheckDestination()
        {
            bool exists = File.Exists(path);
            if (exists != (expected != null) || exists && Hash(path, token) != expected)
                throw new IOException("Project destination exists or changed outside the editor. Use Save As: " + path);
        }
        CheckDestination();
        progress?.Invoke("Collect", 0);
        var snapshot = ProjectSnapshot.Capture(this, settings, resolveImageNameConflicts);
        string workRoot = ProjectWorkspace.Create();
        string work = Path.Combine(workRoot, "project");
        bool published = false;
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            var p = snapshot.Write(work, token, lightweight ? path : null);
            progress?.Invoke("Collect", 1);

            p.PackageDirectory = work;
            // 包中不含设备校准，当前会话仍沿用打开前的本机或命令行覆盖值。
            p.AudioDelayMs = (settings ?? Project).AudioDelayMs;
            p.VisualDelayMs = (settings ?? Project).VisualDelayMs;
            // 提交前确保真实加载器及图像编辑器也能从工作副本解析工程。
            var session = new Session(p, path);
            var images = VspDocument.FromSession(session);
            var remap = RemapPackageHistory(snapshot, images, Path.Combine(workRoot, "undo-assets"), token);
            var savedVsm = p.Gimmick == null ? null : VsmDocument.Load(p.Gimmick);
            var vsmAfterCommit = Vsm;
            if (savedVsm != null && savedVsm.Text != Vsm.Text)
            {
                // 保留未重定位源行的编辑标识，保证保存后选中项及撤销历史一致。
                var lines = savedVsm.Lines.Select((line, i) => i < Vsm.Lines.Count &&
                    line.Text == Vsm.Lines[i].Text && line.Ending == Vsm.Lines[i].Ending ? Vsm.Lines[i] : line).ToArray();
                savedVsm.Restore(lines);
                vsmAfterCommit = savedVsm;
            }
            // 序列化、解码及大数组分配均在提交前完成。内存不足不能导致磁盘已经覆盖但工作区仍指向旧包。
            var committedProject = p.Copy();
            var committedPaths = new[] { p.Chart, p.Gimmick, p.WindowMotion, p.Images, p.Audio, p.Jacket, path }.OfType<string>().ToArray();
            var committedWindows = session.WindowMotion.Copy();
            var nextLines = vsmAfterCommit.Lines.ToArray();
            var nextMarkers = markers.ToArray();
            var nextOrder = p.EditorTrackOrder.ToArray();
            string nextWindows = committedWindows.Serialize(), nextTexts = TextSnapshot();
            ProjectPackageArchive.Write(work, temporary, extreme, progress, token, lightweight);
            string digest = Hash(temporary, token);
            CheckDestination();
            progress?.Invoke("Commit", 0);
            ProjectBackups.CreatePackage(path, expected, token);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, expected != null);
            published = true;
            p.PackageHash = committedProject.PackageHash = digest;
            Project = committedProject;
            savedHashes.Clear();
            savedHashes[path] = digest;
            SavedProjectPath = path;
            OriginalSongRoot = SongFiles.Root(p);
            privateMpf = false;
            ImportedPaths = committedPaths;
            Vsm = vsmAfterCommit;
            Images = images;
            Windows = committedWindows;
            undo.Clear();
            undo.AddRange(remap.Undo);
            redo.Clear();
            redo.AddRange(remap.Redo);
            cleanVsmLines = nextLines;
            cleanWindows = nextWindows;
            cleanImages = Images.Text;
            cleanMarkers = nextMarkers;
            cleanTexts = nextTexts;
            cleanTrackOrder = nextOrder;
            dirtyRevision = Revision;
            cachedDirty = packageResourceChanged = false;
            FinishRecovery();
            try { ProjectBackups.Prune(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { Console.Error.WriteLine("[backup] " + ex.Message); }
            return session;
        }
        finally
        {
            File.Delete(temporary);
            if (!published) ProjectWorkspace.RemoveUnopened(workRoot);
        }
    }

    /// <summary>把内存撤销栈的 VSP 路径转到新副本。只在撤销栈引用的图片使用单独的本地目录，绝不进入 TAR。</summary>
    (Snapshot[] Undo, Snapshot[] Redo) RemapPackageHistory(ProjectSnapshot projectSnapshot, VspDocument images, string localHistory, CancellationToken token)
    {
        if (undo.Count + redo.Count == 0) return ([], []);
        var saved = new Dictionary<string, string>(StringComparer.Ordinal);
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        string Full(string value) => Path.GetFullPath(value.Replace('\\', Path.DirectorySeparatorChar), Images.ResourceRoot);
        VspDocument.Rewrite(images.Text, (id, value) => saved[id] = value);
        VspDocument.Rewrite(Images.Text, (id, value) =>
        {
            if (saved.TryGetValue(id, out string? relative)) paths[Full(value)] = relative;
            return value;
        });
        string Map(string value)
        {
            token.ThrowIfCancellationRequested();
            string original = Full(value);
            if (paths.TryGetValue(original, out var relative)) return relative;
            // 本次保存期间旧目录可能仍服务其他预览；撤销专用的图片按需复制到新的私有目录。
            if (!File.Exists(original)) return original;
            string target = Path.Combine(localHistory, Guid.NewGuid().ToString("N"), Path.GetFileName(original));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(original, target);
            return paths[original] = target;
        }
        Snapshot ConvertSnapshot(Snapshot state) => state with
        {
            ImageText = VspDocument.Rewrite(state.ImageText, Map),
            Lines = !projectSnapshot.RewritesStories ? state.Lines : state.Lines.Select(line =>
            {
                string mapped = projectSnapshot.RemapStoryLine(line.Text);
                return mapped == line.Text ? line : line with { Text = mapped };
            }).ToArray()
        };
        return (undo.Select(ConvertSnapshot).ToArray(), redo.Select(ConvertSnapshot).ToArray());
    }
}
