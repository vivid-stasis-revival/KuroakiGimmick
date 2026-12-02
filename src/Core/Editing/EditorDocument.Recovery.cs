using System.Text.Json;

namespace KuroakiGimmick.Core.Editing;

/// <summary>本机崩溃恢复记录。保存编辑源及私有工作文件的位置，不进入可分发工程包。</summary>
internal sealed record EditorRecovery(ViewerProject Project, string? SongRoot, string Vsm, string Images,
    string ImageRoot, string Windows, Dictionary<string, string> Texts);

public sealed partial class EditorDocument
{
    readonly bool recoveryEnabled;
    readonly Guid recoveryOwner = Guid.NewGuid();
    readonly object recoveryLock = new();
    Func<EditorRecovery>? pendingRecovery;
    Task recoveryWriter = Task.CompletedTask;
    string? recoveryPath;
    internal string? RecoveryPath => recoveryPath;
    internal Task RecoveryWritten => recoveryWriter;

    /// <summary>一次编辑只冻结不可变源行及文本引用。后台合并连续修订，将最新完整草稿原子发布到用户数据目录。</summary>
    void QueueRecovery()
    {
        if (!recoveryEnabled) return;
        ProjectWorkspace.Protect(recoveryOwner, Project.PackageDirectory, OriginalSongRoot, Project.MpfSourceRoot,
            Images.ResourceRoot);
        var p = Project.Copy();
        p.EditorMarkers = markers.ToList();
        var lines = Vsm.Lines.ToArray();
        string imageText = Images.Text, imageRoot = Images.ResourceRoot, windows = Windows.Serialize();
        string? songRoot = OriginalSongRoot;
        var textSources = new Dictionary<string, string>(texts);
        lock (recoveryLock)
        {
            recoveryPath ??= Path.Combine(ProjectBackups.UserDirectory, "ProjectRecovery", Guid.NewGuid().ToString("N") + ".recovery.sgv.json");
            string path = recoveryPath;
            pendingRecovery = () => new(p, songRoot, string.Concat(lines.Select(line => line.Text + line.Ending)),
                imageText, imageRoot, windows, textSources);
            if (writingRecovery) return;
            writingRecovery = true;
            recoveryWriter = Task.Run(() => WriteRecoveryLoop(path));
        }
    }

    bool writingRecovery;
    void WriteRecoveryLoop(string path)
    {
        while (true)
        {
            Func<EditorRecovery> capture;
            lock (recoveryLock)
            {
                if (pendingRecovery == null)
                {
                    writingRecovery = false;
                    return;
                }
                capture = pendingRecovery;
                pendingRecovery = null;
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using (var file = File.Create(path + ".tmp"))
                {
                    JsonSerializer.Serialize(file, capture(), AppJsonContext.Default.EditorRecovery);
                    file.Flush(true);
                }
                File.Move(path + ".tmp", path, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { Console.Error.WriteLine("[recovery] " + ex.Message); }
        }
    }

    /// <summary>提交已经完成后才移除本次草稿。失败和取消保留最近一份可用记录。</summary>
    internal void FinishRecovery()
    {
        if (recoveryPath == null) return;
        try
        {
            recoveryWriter.GetAwaiter().GetResult();
            File.Delete(recoveryPath);
            recoveryPath = null;
            ProjectWorkspace.Release(recoveryOwner);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Console.Error.WriteLine("[recovery] " + ex.Message); }
    }

    /// <summary>显式打开本机恢复文件，重新收集独立工作副本；恢复不会改动原始工程包。</summary>
    internal static ViewerProject Recover(string path)
    {
        string directory = Path.Combine(ProjectBackups.UserDirectory, "ProjectRecovery");
        if (Path.GetDirectoryName(path) != directory)
            throw new InvalidDataException("Open the original recovery record in " + directory);
        using var file = File.OpenRead(path);
        var draft = AppJson.Deserialize<EditorRecovery>(file) ?? throw new InvalidDataException("Empty recovery record.");
        var editor = new EditorDocument(new Session(draft.Project)) { OriginalSongRoot = draft.SongRoot };
        editor.Vsm.Restore(VsmDocument.FromText(draft.Vsm).Lines.ToArray());
        editor.Images = new(draft.Images, draft.ImageRoot, editor.Images.SourcePath);
        editor.Windows = Core.Windows.WindowMotionConfig.Parse(draft.Windows, editor.Windows.Path);
        editor.texts.Clear();
        foreach (var item in draft.Texts) editor.texts.Add(item.Key, item.Value);
        string work = ProjectWorkspace.Create();
        var p = ProjectSnapshot.Capture(editor).Write(work);
        p.PackageDirectory = work;
        return p;
    }
}
