// 验证共享图片的保存、删除、冲突处理及工程重开。

using System.Text;
using KuroakiGimmick.Core;
using KuroakiGimmick.Core.Editing;

namespace KuroakiGimmick.UI;

public sealed partial class Viewer
{
    void SmokeSharedImageExport()
    {
        string root = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "kg-shared-image-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string? storage = ProjectBackups.TestStorage.Value;
        ProjectBackups.TestStorage.Value = Path.Combine(root, "user");
        try
        {
            string source = Path.Combine(root, "source");
            Directory.CreateDirectory(source);
            string original = Path.Combine(source, "num2.PNG");
            File.Copy(Path.Combine(Paths.Assets, "App", "Kuroaki.png"), original);
            using var batch = ImageImportBatch.Prepare([original, original]);
            if (batch.Images.Any(image => Path.GetFileName(image.StagedPath) != "num2.PNG")
                || batch.Images[0].StagedPath == batch.Images[1].StagedPath)
                throw new InvalidOperationException("Import changed the original image filename or overwrote a staged copy.");
            string chart = Path.Combine(source, "ENCORE.vsc");
            File.WriteAllText(chart, "0,0,0,0\n");
            var document = new VspDocument("", source, Path.Combine(source, "ENCORE.vsp"));
            document.Add("first", batch.Images[0]);
            document.Add("second", batch.Images[1]);
            var saved = new Dictionary<string, byte[]>();
            string savedText = document.PrepareSave(Path.Combine(root, "saved"), "ENCORE", saved);
            if (saved.Count != 1 || Path.GetFileName(saved.Single().Key) != "num2.PNG"
                || !savedText.Contains("num2.PNG"))
                throw new InvalidOperationException("Saving shared images changed filenames or duplicated content.");
            var input = new ChartExportInput(new ViewerProject { Chart = chart }, null, "", [], "{}", [], [],
                ImageText: document.Text, ImageRoot: source, ImageOriginalNames: document.OriginalResourceNames());
            foreach (var kind in new[] { ChartExportKind.VspAndAssets, ChartExportKind.ChartFolder })
                foreach (bool assets in new[] { false, true })
                {
                    string destination = Path.Combine(root, $"{kind}-{assets}", "ENCORE.vsp");
                    var plan = ChartExport.Prepare(input, kind, destination, putImageGimmickIntoAssetsFolder: assets);
                    string expected = assets ? "Assets/num2.PNG" : "num2.PNG";
                    if (plan.Files.Count(file => file.Name.EndsWith(".PNG")) != 1)
                        throw new InvalidOperationException("Shared image was exported more than once.");
                    string text = Encoding.UTF8.GetString(plan.Files.Single(file => file.Name.EndsWith(".vsp")).Data!);
                    int references = 0;
                    VspDocument.Rewrite(text, (_, token) =>
                    {
                        if (token != expected) throw new InvalidOperationException("Shared VSP reference was renamed.");
                        references++;
                        return token;
                    });
                    if (references != 2) throw new InvalidOperationException("An image gimmick was lost during export.");
                    ChartExport.Write(plan);
                    string output = Path.Combine(kind == ChartExportKind.ChartFolder ? destination : Path.GetDirectoryName(destination)!, expected);
                    if (!File.ReadAllBytes(output).AsSpan().SequenceEqual(File.ReadAllBytes(original)))
                        throw new InvalidOperationException("Export changed image content.");
                }
            SmokeImageSaveAndDelete(root, chart, original);
            SmokeImageReuseButtons(chart);
        }
        finally
        {
            ProjectBackups.TestStorage.Value = storage;
            Directory.Delete(root, true);
        }
        Console.WriteLine("PASS shared images: repeated import, original filename/case, save deduplication, VSP/Chart Folder exports, root/Assets references and bytes");
    }

    void SmokeImageReuseButtons(string chart)
    {
        var previous = Current;
        var oldEditor = editor;
        bool oldMode = editorMode;
        double position = transport.Position;
        string vsm = Path.ChangeExtension(chart, ".vsm");
        const string original = "!obj:obj_custom_gimmick\n";
        File.WriteAllText(vsm, original);
        string vsp = Path.ChangeExtension(chart, ".vsp");
        File.WriteAllText(vsp, "#Layer\nL,300\n#Image\nL:\nanimated,strip,num2.PNG,2,2,32,16,0\n");
        void Click(float x, float y)
        {
            mouseX = x;
            mouseY = y;
            click = true;
            Draw(1440, 940);
            click = false;
        }
        try
        {
            Current = new(new ViewerProject { Chart = chart, Gimmick = vsm, Images = vsp,
                Profile = "core", RoomPreset = "none", GameUiEnabled = false });
            editor = new(Current);
            OpenEditor();
            SelectImageObject("strip");
            Draw(1440, 940);
            Click(editorSourceRect.X + 50, editorSourceRect.Y + editorSourceRect.H - 57);
            if (selectedImageId != "strip_2" || !editor.Images.Text.Contains("animated,strip_2,num2.PNG,2,2,32,16,0"))
                throw new Exception("Reuse button failed to select a new animated strip with the same frames.");
            var input = ChartExportInput.Capture(editor, Current);
            OpenChartExport();
            chartExportPlan = ChartExport.Prepare(input, ChartExportKind.Vsm, vsm, overwrite: true);
            string backup = chartExportPlan.SourceVsm!.Backup;
            Draw(1440, 940);
            Click(500, 783);
            if (workflow != "confirm-vsm" || ChartExportBusy) throw new Exception("Missing VSM confirmation.");
            Click(500, 563);
            if (workflow != "export" || File.Exists(backup) || File.ReadAllText(vsm) != original)
                throw new Exception("Cancel changed the source VSM.");
            Click(500, 783);
            Click(915, 563);
            chartExportWrite?.GetAwaiter().GetResult();
            UpdateWorkflow();
            if (!File.Exists(backup) || File.ReadAllText(backup) != original || !File.ReadAllText(vsm).Contains("imgx_strip_2"))
                throw new Exception("Backup and replace button did not publish the reviewed VSM.");
            Console.WriteLine("PASS image reuse button, animated strip, cancel and confirm source VSM overwrite");

            Draw(1440, 940);
            void DeleteSelected() => Click(editorSourceRect.X + 50, editorSourceRect.Y + editorSourceRect.H - 21);
            void ToggleCanvas() => Click(previewFrame.X + previewFrame.W - 277, previewFrame.Y - 16);
            imageSolo = true;
            DeleteSelected();
            if (!imageCanvas || imageSolo || selectedImageId != null || !editor.Images.Ids().SetEquals(["strip"]))
                throw new Exception("Deleting a copy closed the canvas or left the remaining image hidden.");
            SelectImageObject("strip");
            DeleteSelected();
            if (imageCanvas || imageInspector || selectedImageId != null || editor.Images.Ids().Count != 0)
                throw new Exception("Deleting the last image did not return to scene preview.");
            ToggleCanvas();
            if (imageCanvas) throw new Exception("Stale preview reopened the empty canvas.");
            editor.Undo();
            Draw(1440, 940);
            ToggleCanvas();
            if (!imageCanvas) throw new Exception("Cannot reopen the canvas after undoing delete.");
            editor.Redo();
            Draw(1440, 940);
            if (imageCanvas) throw new Exception("Redo left an empty canvas open.");
            Current = new(editor.Project.Copy(), editedVsm: editor.Vsm.Text, editedVsp: editor.Images.Text);
            imageCanvas = true; // 模拟已卡在空画布的旧状态。
            Draw(1440, 940);
            ToggleCanvas();
            if (Current.Images.Items.Count != 0 || imageCanvas) throw new Exception("Empty canvas toggle cannot exit.");
            Console.WriteLine("PASS image canvas exit: non-last/last delete, undo/redo, stale preview and empty toggle");
        }
        finally
        {
            workflow = displayedWorkflow = "";
            chartExportPlan = null;
            click = false;
            Current = previous;
            editor = oldEditor;
            editorMode = oldMode;
            ResetImageObjects();
            transport.SetDuration(previous.Duration);
            transport.Seek(position);
            ResetDockWorkspaces();
            Draw(1440, 940);
        }
    }

    static void SmokeImageSaveAndDelete(string root, string chart, string original)
    {
        void Check(bool ok, string problem)
        {
            if (!ok) throw new InvalidOperationException(problem);
        }

        string second = Path.Combine(root, "other", Path.GetFileName(original));
        Directory.CreateDirectory(Path.GetDirectoryName(second)!);
        using (var stream = File.Create(second))
            new StbImageWriteSharp.ImageWriter().WritePng([255, 0, 0, 255], 1, 1, StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, stream);
        using var batch = ImageImportBatch.Prepare([original, second, second]);

        string vsm = Path.ChangeExtension(chart, ".vsm"), vsp = Path.ChangeExtension(chart, ".vsp");
        const string vsmText = "!obj:obj_custom_gimmick\n0,0,linear,0,1,imgalp_missing,-1\n0,0,linear,0,1,imgalp_shared,-1\n";
        const string vspText = "#Layer\nshared_layer,1000\n#Image\nshared_layer:\nstatic,missing,unavailable.png,0\nstatic,shared,num2.PNG,0\n";
        File.WriteAllText(vsm, vsmText);
        File.WriteAllText(vsp, vspText);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(chart)!, "cgmk_config.json"), "{\"JACKET_MANAGE_MODE\":\"normal\"}");
        var project = new ViewerProject { Chart = chart, Gimmick = vsm, Images = vsp, Profile = "core", RoomPreset = "none", GameUiEnabled = false };
        var session = new Session(project);
        var doc = new EditorDocument(session);
        Check(session.Images.Items.All(item => item.Id != "missing") && doc.Images.DeclaredIds().Contains("missing"), "Missing image declaration could not be selected.");
        doc.DeleteImage("missing");
        Check(!doc.Images.Ids().Contains("missing") && doc.Images.Ids().Contains("shared") && doc.Images.Text.Contains("shared_layer,1000")
            && !doc.Vsm.Text.Contains("imgalp_missing") && doc.Vsm.Text.Contains("imgalp_shared"), "Deleting a missing image changed another image or left its own events.");
        doc.Undo();
        Check(doc.Images.Text == vspText && doc.Vsm.Text == vsmText, "Undo did not restore both VSP and VSM.");
        doc.Redo();

        string beforeVsp = doc.Images.Text, beforeVsm = doc.Vsm.Text;
        var originalItem = session.Images.Items.Single(i => i.Id == "shared");
        string copyId = doc.ReuseImage(originalItem, 4, session.Timeline.Bpm);
        var loaded = CustomImages.Load(project, new Chart(), doc.Images.Text, doc.Images.ResourceRoot);
        var copy = loaded.Items.Single(i => i.Id == copyId);
        Check(copy.Id != originalItem.Id && copy.Layer != originalItem.Layer && copy.Asset.Path == originalItem.Asset.Path
            && loaded.Files.Count == 1 && ImageObjectModel.InitialBeat(doc.Vsm, copyId) == 4, "Reuse needs a separate layer but one texture.");
        doc.SetImageLayerPriority(copy, 42);
        doc.SetInitialImagePose(copyId, new(11, 22, 1, 1, 0, 1), ImageChannels.Position, session.Timeline.Bpm);
        var sampler = new ImageValueSampler(doc.Vsm, session.Timeline.Bpm);
        Check(sampler.Pose(copyId, 4).X == 11 && sampler.Pose("shared", 4).X != 11 &&
            doc.Images.Text.Contains("shared_layer,1000") && doc.Images.Text.Contains(copy.Layer + ",42"), "Reuse linked pose or depth edits.");
        doc.Undo();
        doc.Undo();
        doc.Undo();
        Check(doc.Images.Text == beforeVsp && doc.Vsm.Text == beforeVsm, "Undo reuse did not restore both sources.");
        doc.Redo();
        Check(doc.Images.Ids().Contains(copyId), "Redo reuse lost the shared image.");
        doc.Undo();

        string[] ids = doc.ImportImages(batch, 4, false).ToArray();
        var input = ChartExportInput.Capture(doc, session);
        foreach (var kind in new[] { ChartExportKind.ChartFolder, ChartExportKind.VspAndAssets })
        {
            string folder = Directory.CreateDirectory(Path.Combine(root, "reuse-" + kind)).FullName;
            string exportPath = kind == ChartExportKind.ChartFolder ? folder : Path.Combine(folder, "ENCORE.vsp");
            string existing = Path.Combine(folder, "num2.PNG"), reserved = Path.Combine(folder, "num2_2.PNG");
            File.Copy(original, existing);
            File.SetLastWriteTimeUtc(existing, new DateTime(2001, 1, 2, 3, 4, 5, DateTimeKind.Utc));
            var stamp = File.GetLastWriteTimeUtc(existing);
            File.WriteAllText(reserved, "reserved");
            var plan = ChartExport.Prepare(input, kind, exportPath);
            Check(plan.ReusedImages.Count == 1 && plan.RenamedImages == 1 &&
                plan.Files.Count(f => f.Name.EndsWith(".PNG")) == 1, "Expected one reuse and one new PNG.");
            ChartExport.Write(plan);
            var refs = new Dictionary<string, string>();
            VspDocument.Rewrite(File.ReadAllText(Path.Combine(folder, "ENCORE.vsp")), (id, token) => refs[id] = token);
            Check(refs["shared"] == "num2.PNG" && refs[ids[0]] == "num2.PNG" &&
                refs[ids[1]] == "num2_3.PNG" && refs[ids[2]] == "num2_3.PNG" &&
                File.ReadAllBytes(Path.Combine(folder, "num2_3.PNG")).SequenceEqual(File.ReadAllBytes(second)),
                "Collision renaming changed IDs, references or image bytes.");
            var again = ChartExport.Prepare(input, kind, exportPath, overwrite: true);
            Check(again.ReusedImages.Count == 2 && !again.Files.Any(f => f.Name.EndsWith(".PNG")), "Second export duplicated an image.");
            ChartExport.Write(again);
            Check(File.GetLastWriteTimeUtc(existing) == stamp && File.ReadAllText(reserved) == "reserved" &&
                doc.Images.Text == input.ImageText, "Export touched a shared image, collision or live VSP.");
            File.WriteAllText(existing, "externally changed");
            try { ChartExport.Write(again); throw new InvalidOperationException("Reused PNG changed after review."); }
            catch (IOException) { }
        }
        Console.WriteLine("PASS independent image reuse, undo/redo, export suffixes, shared PNGs and revalidation");
        string destination = Path.Combine(root, "duplicate.sgv.json");
        string occupied = Path.Combine(ProjectBackups.WorkingFolder(destination), "duplicate.editor-assets", "num2_2.PNG");
        Directory.CreateDirectory(Path.GetDirectoryName(occupied)!);
        File.WriteAllText(occupied, "unrelated existing file");
        try
        {
            doc.SaveCopy(destination);
            throw new InvalidOperationException("Saving a collision did not request confirmation.");
        }
        catch (ImageSaveConflictException ex)
        {
            Check(ex.FileName == "num2.PNG", "Wrong image conflict reported.");
        }
        Check(doc.Dirty && !File.Exists(destination), "Conflicting save wrote a project or lost the dirty state.");

        doc.SaveCopy(destination, resolveImageNameConflicts: true);
        doc.SaveCopy(destination);
        var reopened = new Session(Session.ReadProject(destination, out _), destination);
        var paths = ids.Select(id => reopened.Images.Items.Single(item => item.Id == id).Asset.Path).ToArray();
        Check(!doc.Dirty && paths[0] != paths[1] && paths[1] == paths[2] && Path.GetFileName(paths[1]) == "num2_3.PNG",
            "Force save did not persist distinct paths or deduplicate the shared image.");
        Check(File.ReadAllBytes(paths[0]).AsSpan().SequenceEqual(File.ReadAllBytes(original))
            && File.ReadAllBytes(paths[1]).AsSpan().SequenceEqual(File.ReadAllBytes(second))
            && File.ReadAllText(occupied) == "unrelated existing file", "Force save changed an image or overwrote an existing file.");

        doc.DeleteImage(ids[1]);
        Check(!doc.Images.Ids().Contains(ids[1]) && doc.Images.Ids().Contains(ids[2]) && File.Exists(paths[1]),
            "Deleting one image instance broke a shared image resource.");
        doc.Undo();
        doc.SaveCopy(destination);
        Check(File.ReadAllText(doc.Project.Images!).Contains("num2_3.PNG") && File.ReadAllText(vsp) == vspText && File.ReadAllText(vsm) == vsmText,
            "Undo after force save lost the renamed path or changed source files.");
        Console.WriteLine("PASS image deletion and force save: missing/shared images, undo/redo, filename conflict, retained bytes and project reopen");
        SmokeSourceVsmExport(input, vsm, vsp);
    }

    static void SmokeSourceVsmExport(ChartExportInput input, string vsm, string vsp)
    {
        byte[] original = File.ReadAllBytes(vsm);
        void Rejected(Action action)
        {
            try { action(); }
            catch (IOException) { return; }
            catch (InvalidOperationException) { return; }
            throw new Exception("Unsafe source export was accepted.");
        }
        Rejected(() => ChartExport.Prepare(input, ChartExportKind.Vsm, vsm));
        Rejected(() => ChartExport.Prepare(input, ChartExportKind.VspAndAssets, vsp, overwrite: true));
        var plan = ChartExport.Prepare(input, ChartExportKind.Vsm, vsm, overwrite: true);
        Rejected(() => ChartExport.Write(plan));
        if (plan.SourceVsm == null || File.Exists(plan.SourceVsm.Backup) || !File.ReadAllBytes(vsm).SequenceEqual(original))
            throw new Exception("Unconfirmed VSM export changed the source.");
        File.WriteAllText(vsm, "external");
        Rejected(() => ChartExport.Write(plan, confirmSourceVsm: true));
        if (File.ReadAllText(vsm) != "external") throw new Exception("VSM changed after review was overwritten.");
        File.WriteAllBytes(vsm, original);
        var interrupted = ChartExport.Prepare(input, ChartExportKind.VsmAndConfig, vsm, overwrite: true);
        Rejected(() => ChartExport.Write(interrupted, progress: _ =>
        {
            if (File.Exists(interrupted.SourceVsm!.Backup)) throw new IOException("Simulated config publish failure.");
        }, confirmSourceVsm: true));
        if (!File.ReadAllBytes(vsm).SequenceEqual(original) || File.Exists(interrupted.SourceVsm!.Backup))
            throw new Exception("VSM rollback failed after a companion file error.");
        ChartExport.Write(plan, confirmSourceVsm: true);
        if (!File.ReadAllBytes(plan.SourceVsm.Backup).SequenceEqual(original) || !File.ReadAllBytes(vsm).SequenceEqual(input.VsmBytes))
            throw new Exception("VSM backup or export differs from reviewed bytes.");
        var combo = ChartExport.Prepare(input, ChartExportKind.VsmAndConfig, vsm, overwrite: true);
        ChartExport.Write(combo, confirmSourceVsm: true);
        if (combo.SourceVsm?.Backup == plan.SourceVsm.Backup || !File.Exists(combo.SourceVsm?.Backup) ||
            !File.ReadAllBytes(plan.SourceVsm.Backup).SequenceEqual(original))
            throw new Exception("Repeated export lost a VSM backup.");
        Console.WriteLine("PASS source VSM guard, confirmation, stale plan, rollback and persistent backups");
    }
}
