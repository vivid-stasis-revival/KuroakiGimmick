// 查看器与编辑器共用的 SGV 保存、进度显示与取消操作。

using KuroakiGimmick.Core;
using KuroakiGimmick.Core.Editing;
using KuroakiGimmick.Graphics;
using KuroakiGimmick.Native;

namespace KuroakiGimmick.UI;

public sealed partial class Viewer
{
    Task<Session>? packageSave;
    EditorDocument? packageOwner, packageWriter;
    string? packageSettingsAtStart;
    CancellationTokenSource? packageCancellation;
    bool exportingPackage;
    Action? packageSaved;
    Action? packageRetry;
    readonly object packageProgressLock = new();
    int packagePercent;
    Rect cancelPackageButton;

    /// <summary>只把已提交的 V2 容器作为可直接覆盖的工程。</summary>
    static bool IsPackage(string? path) => path?.EndsWith(".sgv", StringComparison.OrdinalIgnoreCase) == true;

    static string SaveName(string path, bool legacy)
    {
        if (path.EndsWith(".sgv.json", StringComparison.OrdinalIgnoreCase)) path = path[..^5];
        else if (legacy && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) path = path[..^5];
        if (!IsPackage(path)) path += ".sgv";
        return legacy ? path + ".json" : path;
    }

    // chart_id 是文件名建议，不是路径。非法 ID 仍使用原来的谱面名。
    static string ProjectFileName(string? chartId, string fallback)
    {
        string id = chartId?.Trim() ?? "";
        if (id.Length > 0 && !id.StartsWith('.') && !id.EndsWith('.') &&
            id.IndexOfAny(['/', '\\']) < 0 && System.Text.Encoding.UTF8.GetByteCount(id) <= 200)
        {
            try { return ChartExport.Portable(id + ".sgv"); }
            catch (IOException) { } // 保留设备名或其它不可移植的文件名。
        }
        return fallback + ".sgv";
    }

    /// <summary>从任意工作区保存；保留隐藏编辑器中的修改。</summary>
    void SaveProject(bool saveAs = false) => SaveEditor(saveAs);

    /// <summary>首次保存与 V1 迁移均选取新包的位置。</summary>
    void SaveEditor(bool saveAs = false, Action? after = null)
    {
        if (packageSave != null || Busy || Current.IsEmpty || ImageGestureActive) return;
        string? currentPath = editor?.SavedProjectPath ?? Current.ProjectPath;
        bool legacy = preferences.UseLegacyProject;
        if (!saveAs && currentPath != null && (legacy ? currentPath.EndsWith(".sgv.json", StringComparison.OrdinalIgnoreCase) : IsPackage(currentPath)))
        {
            SaveEditorAt(currentPath!, after);
            return;
        }
        string suggestion;
        if (IsPackage(currentPath)) suggestion = currentPath!;
        else if (currentPath?.EndsWith(".sgv.json", StringComparison.OrdinalIgnoreCase) == true)
            suggestion = currentPath[..^5];
        else
        {
            string? source = Current.Project.Chart ?? Current.Project.Gimmick ?? Current.Project.Images;
            string name = ProjectFileName(Current.Song.ChartId, Path.GetFileNameWithoutExtension(source) ?? "project");
            // 恢复草稿的歌曲文件在私有目录内，建议位置应位于用户输出目录。
            string directory = Current.Project.PackageDirectory == null ? Path.GetDirectoryName(source) ?? Paths.Output : Paths.Output;
            suggestion = Path.Combine(directory, name);
        }
        Dialog(true, SaveName(suggestion, legacy), paths => SaveEditorAt(paths[0], after), projectFiles: true);
    }

    /// <summary>冻结当前文档并在工作线程收集、压缩和验证，窗口线程继续绘制取消按钮。</summary>
    void SaveEditorAt(string path, Action? after = null, bool resolveImageNameConflicts = false, bool exportPack = false)
    {
        if (packageSave != null || Busy || Current.IsEmpty) return;
        if (drawingWorkspaceFrame)
        {
            // 即时模式的当前帧仍在枚举编辑数据。下一次 Update 再交给工作线程。
            var owner = editor;
            var source = Current;
            actions.Enqueue(() =>
            {
                if (ReferenceEquals(editor, owner) && ReferenceEquals(Current, source))
                    SaveEditorAt(path, after, resolveImageNameConflicts, exportPack);
            });
            return;
        }
        bool legacy = !exportPack && preferences.UseLegacyProject;
        path = Path.GetFullPath(SaveName(path, legacy));
        if (exportPack && (string.Equals(path, editor?.SavedProjectPath, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(path, Current.ProjectPath, StringComparison.OrdinalIgnoreCase)))
        {
            message = L.Get("Choose an export path different from the open project.");
            return;
        }
        bool overwriteExport = preferences.OverwriteExports;
        var session = Current;
        EditorDocument document;
        var settings = Current.Project.Copy();
        settings.Notes = notes;
        settings.PostProcessing = effects;
        bool extreme = preferences.ExtremeProjectCompression;
        EditorDocument writer;
        try
        {
            document = editor ??= new EditorDocument(session, enableCrashRecovery: true);
            writer = document.ForkForSave(freezeMpf: !legacy);
        }
        catch (Exception ex) { message = L.Get("Save failed: ") + ex.Message; return; }
        exportingPackage = exportPack;
        packageOwner = document;
        packageWriter = writer;
        packageSettingsAtStart = AppJson.Serialize(Current.Project, ViewerProject.Json);
        packageCancellation = legacy ? null : new();
        var token = packageCancellation?.Token ?? default;
        packageSaved = after;
        packageRetry = resolveImageNameConflicts ? null : () => SaveEditorAt(path, after, true, exportPack);
        cancelPackageButton = default;
        ReportPackageProgress("Collect", 0);
        packageSave = Task.Run(() =>
        {
            try
            {
                if (legacy) return Session.Load(writer.SaveLegacyCopy(path, resolveImageNameConflicts, settings));
                if (exportPack) writer.PreparePackExportDestination(path, overwriteExport, token);
                var packed = writer.SavePackage(path, extreme, ReportPackageProgress, token, resolveImageNameConflicts, settings,
                    lightweight: !exportPack && writer.Project.SaveLightweight);
                if (exportPack) ProjectWorkspace.RemoveUnopened(Path.GetDirectoryName(packed.Project.PackageDirectory!)!);
                return packed;
            }
            finally { writer.ReleaseSaveFiles(); }
        });
    }

    /// <summary>每帧只读取最新进度，避免为每个压缩缓冲区向 SDL 队列投递消息。</summary>
    void ReportPackageProgress(string stage, double fraction)
    {
        // Collect and archive have separate budgets; do not show completion before commit.
        fraction = Math.Clamp(fraction, 0, 1);
        int percent = stage switch
        {
            "Collect" => (int)(10 * fraction),
            "Compress" or "Verify" => 10 + (int)(89 * fraction),
            "Commit" => 99,
            _ => 0
        };
        lock (packageProgressLock) packagePercent = percent;
    }

    /// <summary>安全提交后才重绑播放会话并更新最近工程。编辑器继续持有自己的撤销历史。</summary>
    void UpdatePackageSave()
    {
        if (packageSave is not { IsCompleted: true } task) return;
        bool exportPack = exportingPackage;
        exportingPackage = false;
        var after = packageSaved;
        var retry = packageRetry;
        var owner = packageOwner!;
        var writer = packageWriter!;
        packageOwner = packageWriter = null;
        packageSave = null;
        packageSaved = packageRetry = null;
        packageCancellation?.Dispose();
        packageCancellation = null;
        try
        {
            var saved = task.GetAwaiter().GetResult();
            if (exportPack)
            {
                message = L.Get("Export complete: ") + saved.ProjectPath;
                return; // A distribution copy is not the active document or its clean baseline.
            }
            RememberRecentSource(saved.ProjectPath);
            if (!ReferenceEquals(editor, owner)) return;
            bool sameSettings = packageSettingsAtStart == AppJson.Serialize(Current.Project, ViewerProject.Json);
            bool rebound = owner.AcceptBackgroundSave(writer, sameSettings && !ImageGestureActive &&
                editDrag == null && workflow != "source" && !InlineActive);
            if (rebound)
            {
                if (editorBuild != null) retiredImageReaders.Add(editorBuild);
                editorBuild = null;
                compilingDocument = null;
                // Do not reload the transport, pause playback, reset selection, or move the playhead.
                Current = saved;
                renderedRevision = owner.Revision;
                renderedResourceRevision = editorResourceRevision;
                layoutRevision = -1;
                windowTimelineConfig = null;
            }
            else Current.BindPublishedPath(saved.ProjectPath!);
            // 对象名可通过本机共享目录解析到用户覆盖的定义；在保存反馈中标出这项安装依赖。
            message = saved.NativeGimmick.DefinitionSource == "shared"
                ? L.Get("Playback uses the installed object definition and its resources: ") + saved.NativeGimmick.Manifest
                : L.Get(saved.Project.Lightweight ? "Lightweight SGV saved: " : "Project saved: ") + saved.ProjectPath;
            if (rebound && !owner.Dirty) after?.Invoke();
        }
        catch (OperationCanceledException)
        {
            message = L.Get("Project save cancelled.");
        }
        catch (ImageSaveConflictException ex) when (retry != null && ReferenceEquals(owner, editor))
        {
            imageSaveConflict = (ex.FileName, retry);
            workflowError = "";
            workflow = displayedWorkflow = "save-image-conflict";
            motion.Snap("workflow", 0);
        }
        catch (Exception ex)
        {
            message = L.Get("Save failed: ") + ex.Message;
            Console.Error.WriteLine(message);
            // 状态栏可能截断外部依赖清单；交互会话用原生提示显示完整原因。
            if (persistRecentProjects && settingsPath == null)
                Sdl.SDL_ShowSimpleMessageBox(0x10, L.Get("Project save failed"), ex.Message, host.Window);
        }
    }

    // Only the small cancel control consumes pointer input; normal keyboard shortcuts,
    // including Escape in a source draft or an active drag, still belong to the editor.
    bool HandlePackageSaveInput(Sdl.Event e)
    {
        if (packageCancellation == null || UiBlockingOverlayVisible) return false;
        if (e.Type == Sdl.FingerDown && (e.FingerWindowID == 0 || e.FingerWindowID == ActiveUiWindowId))
        {
            var touch = ReadTouchContact(e).Ui;
            if (!cancelPackageButton.Contains(touch.X, touch.Y)) return false;
        }
        else if (e.Type == 0x401 && e.Button == 1 && (e.WindowID == 0 || e.WindowID == ActiveUiWindowId))
        {
            var point = LogicalInput(e);
            if (!cancelPackageButton.Contains(point.X, point.Y)) return false;
        }
        else return false;
        packageCancellation.Cancel();
        return true;
    }

    void DrawPackageSaveStatus(float x, float y, float width)
    {
        bool cancelling = packageCancellation?.IsCancellationRequested == true;
        int percent;
        lock (packageProgressLock) percent = packagePercent;
        string label = packageCancellation == null ? L.Get("Saving legacy project") :
            $"{L.Get(cancelling ? "Cancelling..." : exportingPackage ? "Exporting SGV Pack" : "Saving SGV project")} {percent}%";
        float labelWidth = fonts.Measure(label, 11);
        Text(label, x, y, 11, soft, max: width);
        cancelPackageButton = default;
        if (packageCancellation != null && !cancelling && labelWidth + 30 <= width)
        {
            cancelPackageButton = new(x + labelWidth + 4, y - 7, 26, 26);
            Text("×", cancelPackageButton.X + 7, y - 1, 13, muted);
        }
    }

    /// <summary>退出应用前等待工作线程退出，避免关闭时回收它仍需读取的导入资源。</summary>
    void StopPackageSave()
    {
        if (packageSave == null) return;
        packageCancellation?.Cancel();
        try { packageSave.GetAwaiter().GetResult(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Console.Error.WriteLine(ex); }
        catch (OperationCanceledException) { }
        packageCancellation?.Dispose();
        packageCancellation = null;
        packageSave = null;
    }
}
