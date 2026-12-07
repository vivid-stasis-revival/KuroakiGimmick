// Background package writers own a detached working document. Only the UI thread
// accepts a published save and decides whether its relocated sources are still current.
namespace KuroakiGimmick.Core.Editing;

public sealed partial class EditorDocument
{
    long packageResourceRevision;
    Snapshot? saveOrigin;
    internal Dictionary<string, FileStream>? FrozenMpf { get; private set; }

    internal EditorDocument ForkForSave(bool freezeMpf) => new(this, freezeMpf);

    EditorDocument(EditorDocument live, bool freezeMpf)
    {
        Project = live.Project.Copy();
        OriginalSongRoot = live.OriginalSongRoot;
        CustomResourcePack = live.CustomResourcePack;
        SongPerformanceAudio = live.SongPerformanceAudio;
        SongJacketNames = live.SongJacketNames;
        SavedProjectPath = live.SavedProjectPath;
        ImportedPaths = live.ImportedPaths;
        foreach (var pair in live.savedHashes) savedHashes.Add(pair.Key, pair.Value);
        privateMpf = live.privateMpf;
        Vsm = live.Vsm.ForkForSave();
        Images = live.Images.ForkForSave();
        Windows = live.Windows.Copy();
        markers.AddRange(live.markers);
        foreach (var pair in live.texts) texts.Add(pair.Key, pair.Value);
        undo.AddRange(live.undo);
        redo.AddRange(live.redo);
        Revision = live.Revision;
        packageResourceRevision = live.packageResourceRevision;
        saveOrigin = Capture("Background save");
        cleanWindows = saveOrigin.Windows;
        cleanImages = saveOrigin.ImageText;
        cleanTexts = saveOrigin.TextSources;
        cleanMarkers = saveOrigin.Markers;
        cleanTrackOrder = saveOrigin.TrackOrder;
        if (freezeMpf && MpfScriptSources.Root(Project) is { } root)
        {
            // MPF saves atomically replace the file. Pin its old handle, not its path;
            // reading the script bytes remains background work, including on Windows.
            FrozenMpf = new(StringComparer.Ordinal);
            try
            {
                foreach (string file in MpfScriptSources.ProjectFiles(root, MpfScriptSources.Difficulty(Project)))
                    FrozenMpf.Add(Path.GetFileName(file), File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete));
            }
            catch { ReleaseSaveFiles(); throw; }
        }
    }

    internal void PreparePackExportDestination(string path, bool overwrite, CancellationToken token)
    {
        // Only the detached writer may authorize overwriting an export. SavePackage checks
        // the same hash again immediately before publishing and keeps the former package backup.
        savedHashes.Clear();
        if (!File.Exists(path)) return;
        if (!overwrite) throw new IOException("Export destination already exists: " + path);
        savedHashes[path] = Hash(path, token);
    }

    internal void ReleaseSaveFiles()
    {
        if (FrozenMpf == null) return;
        foreach (var file in FrozenMpf.Values) file.Dispose();
        FrozenMpf = null;
    }

    internal bool AcceptBackgroundSave(EditorDocument written, bool canRebind)
    {
        var origin = written.saveOrigin!;
        SavedProjectPath = written.SavedProjectPath;
        foreach (var pair in written.savedHashes) savedHashes[pair.Key] = pair.Value;
        bool rebind = canRebind && Revision == written.Revision && packageResourceRevision == written.packageResourceRevision;
        if (rebind)
        {
            Project = written.Project;
            Vsm = written.Vsm;
            Images = written.Images;
            Windows = written.Windows;
            OriginalSongRoot = written.OriginalSongRoot;
            ImportedPaths = written.ImportedPaths;
            privateMpf = written.privateMpf;
            undo.Clear(); undo.AddRange(written.undo);
            redo.Clear(); redo.AddRange(written.redo);
        }
        // If later edits exist, their relative references and undo history still
        // belong to the live workspace. Compare against the pre-relocation snapshot.
        cleanVsmLines = rebind ? written.cleanVsmLines : origin.Lines;
        cleanWindows = rebind ? written.cleanWindows : origin.Windows;
        cleanImages = rebind ? written.cleanImages : origin.ImageText;
        cleanTexts = rebind ? written.cleanTexts : origin.TextSources;
        cleanMarkers = origin.Markers;
        cleanTrackOrder = origin.TrackOrder;
        packageResourceChanged = packageResourceRevision != written.packageResourceRevision;
        dirtyRevision = -1;
        if (Dirty) QueueRecovery(); else FinishRecovery();
        return rebind;
    }
}
