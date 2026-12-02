// 查看器与编辑器共用的 SGV 保存、进度显示与取消操作。

using KuroakiGimmick.Core;
using KuroakiGimmick.Core.Editing;
using KuroakiGimmick.Graphics;
using KuroakiGimmick.Native;

namespace KuroakiGimmick.UI;

public sealed partial class Viewer
{
    Task<Session>? packageSave;
    CancellationTokenSource? packageCancellation;
    Action? packageSaved;
    Action? packageRetry;
    readonly object packageProgressLock = new();
    (string Stage, double Fraction) packageProgress;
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

    /// <summary>从任意工作区保存；保留隐藏编辑器中的修改。</summary>
    void SaveProject(bool saveAs = false) => SaveEditor(saveAs);

    /// <summary>首次保存与 V1 迁移均选取新包的位置。</summary>
    void SaveEditor(bool saveAs = false, Action? after = null)
    {
        if (Busy || Current.IsEmpty || ImageGestureActive) return;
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
            string name = source == null ? "project.sgv" : Path.GetFileNameWithoutExtension(source) + ".sgv";
            // 恢复草稿的歌曲文件在私有目录内，建议位置应位于用户输出目录。
            string directory = Current.Project.PackageDirectory == null ? Path.GetDirectoryName(source) ?? Paths.Output : Paths.Output;
            suggestion = Path.Combine(directory, name);
        }
        Dialog(true, SaveName(suggestion, legacy), paths => SaveEditorAt(paths[0], after), projectFiles: true);
    }

    /// <summary>冻结当前文档并在工作线程收集、压缩和验证，窗口线程继续绘制取消按钮。</summary>
    void SaveEditorAt(string path, Action? after = null, bool resolveImageNameConflicts = false)
    {
        if (Busy || Current.IsEmpty) return;
        if (drawingWorkspaceFrame)
        {
            // 即时模式的当前帧仍在枚举编辑数据。下一次 Update 再交给工作线程。
            var owner = editor;
            var source = Current;
            actions.Enqueue(() =>
            {
                if (ReferenceEquals(editor, owner) && ReferenceEquals(Current, source))
                    SaveEditorAt(path, after, resolveImageNameConflicts);
            });
            return;
        }
        bool legacy = preferences.UseLegacyProject;
        path = SaveName(path, legacy);
        var session = Current;
        var document = editor;
        var settings = Current.Project.Copy();
        settings.Notes = notes;
        settings.PostProcessing = effects;
        bool extreme = preferences.ExtremeProjectCompression;
        packageCancellation = legacy ? null : new();
        var token = packageCancellation?.Token ?? default;
        transport.SetPlaying(false);
        click = held = false;
        packageSaved = after;
        packageRetry = resolveImageNameConflicts ? null : () => SaveEditorAt(path, after, true);
        ReportPackageProgress("Collect", 0);
        packageSave = Task.Run(() =>
        {
            var source = document ?? new EditorDocument(session);
            if (legacy) return Session.Load(source.SaveLegacyCopy(path, resolveImageNameConflicts, settings));
            return source.SavePackage(path, extreme, ReportPackageProgress, token, resolveImageNameConflicts, settings);
        });
    }

    /// <summary>每帧只读取最新进度，避免为每个压缩缓冲区向 SDL 队列投递消息。</summary>
    void ReportPackageProgress(string stage, double fraction)
    {
        lock (packageProgressLock) packageProgress = (stage, Math.Clamp(fraction, 0, 1));
    }

    /// <summary>安全提交后才重绑播放会话并更新最近工程。编辑器继续持有自己的撤销历史。</summary>
    void UpdatePackageSave()
    {
        if (packageSave is not { IsCompleted: true } task) return;
        var after = packageSaved;
        var retry = packageRetry;
        packageSave = null;
        packageSaved = packageRetry = null;
        packageCancellation?.Dispose();
        packageCancellation = null;
        try
        {
            var saved = task.GetAwaiter().GetResult();
            double position = transport.Position;
            // 已在运行的预览构建仍持有老工作目录，完成后只能回收，不可覆盖新会话。
            if (editorBuild != null) retiredImageReaders.Add(editorBuild);
            editorBuild = null;
            compilingDocument = null;
            UseSession(saved);
            transport.Seek(position);
            renderedRevision = editor?.Revision ?? -1;
            renderedResourceRevision = editorResourceRevision;
            layoutRevision = -1;
            windowTimelineConfig = null;
            RememberRecentSource(saved.ProjectPath);
            // 对象名可通过本机共享目录解析到用户覆盖的定义；在保存反馈中标出这项安装依赖。
            message = saved.NativeGimmick.DefinitionSource == "shared"
                ? L.Get("Playback uses the installed object definition and its resources: ") + saved.NativeGimmick.Manifest
                : L.Get("Project saved: ") + saved.ProjectPath;
            after?.Invoke();
        }
        catch (OperationCanceledException)
        {
            message = L.Get("Project save cancelled.");
        }
        catch (ImageSaveConflictException ex) when (retry != null)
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

    /// <summary>保存期间只接受取消请求，阻止拖放、快捷键和独立停靠窗口改变正在收集的文档。</summary>
    void HandlePackageSaveInput(Sdl.Event e)
    {
        if (e.Type == 0x100 || (e.WindowID == ActiveUiWindowId && e.Type == Sdl.WindowCloseRequested) ||
            (e.Type == 0x300 && e.Scan == 41))
        {
            packageCancellation?.Cancel();
            return;
        }
        if (e.Type == Sdl.FingerDown && (e.FingerWindowID == 0 || e.FingerWindowID == ActiveUiWindowId))
        {
            var touch = ReadTouchContact(e).Ui;
            if (cancelPackageButton.Contains(touch.X, touch.Y)) packageCancellation?.Cancel();
        }
        if (e.Type == 0x401 && e.Button == 1 && (e.WindowID == 0 || e.WindowID == ActiveUiWindowId))
        {
            var point = LogicalInput(e);
            if (cancelPackageButton.Contains(point.X, point.Y)) packageCancellation?.Cancel();
        }
    }

    /// <summary>使用上一帧为背景，在活动任务返回之前不再读取编辑器的可变数据。</summary>
    void DrawPackageSave(int w, int h, int pw, int ph)
    {
        Canvas.Begin(null, pw, ph, w, h, bg);
        Canvas.Quad(UiTarget.Texture, new(0, 0, w, h), Color.White);
        Canvas.Fill(new(0, 0, w, h), Color.Hex(0, .82f));
        float width = Math.Min(490, w - 24);
        var card = new Rect((w - width) / 2, (h - 176) / 2, width, 176);
        Canvas.Fill(card, panel);
        Canvas.Border(card, soft);
        (string stage, double fraction) progress;
        lock (packageProgressLock) progress = packageProgress;
        Text(L.Get(packageCancellation == null ? "Saving legacy project" : "Saving SGV project"), card.X + 22, card.Y + 16, 17, white, bold: true);
        if (packageCancellation == null)
        {
            cancelPackageButton = default;
            Canvas.Flush();
            return;
        }
        bool cancelling = packageCancellation.IsCancellationRequested;
        Text(L.Get(cancelling ? "Cancelling..." : progress.stage), card.X + 22, card.Y + 56, 13, muted, max: width - 100);
        Text(progress.fraction.ToString("P0"), card.X + width - 68, card.Y + 56, 12, white, true);
        float bar = width - 44;
        Canvas.Fill(new(card.X + 22, card.Y + 85, bar, 4), line);
        Canvas.Fill(new(card.X + 22, card.Y + 85, (float)progress.fraction * bar, 4), soft);
        cancelPackageButton = new(card.X + 22, card.Y + 110, width - 44, 36);
        Button(L.Get("CANCEL"), cancelPackageButton, enabled: !cancelling);
        Canvas.Flush();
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
