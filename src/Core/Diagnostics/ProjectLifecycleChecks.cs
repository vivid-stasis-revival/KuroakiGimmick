using KuroakiGimmick.Core.Editing;
using System.Security.Cryptography;
using System.Diagnostics;

namespace KuroakiGimmick.Core;

/// <summary>通过应用正常入口验证脱离歌曲目录、迁移、工程隔离、恢复、备份及游戏导出。</summary>
internal static class ProjectLifecycleChecks
{
    internal static int Run()
    {
        string root = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "kg-sgv-" + Guid.NewGuid().ToString("N"));
        ProjectBackups.TestStorage.Value = Path.Combine(root, "user");
        try
        {
            CheckTextTracks(root);
            CheckLightweight(root);
            string song = Directory.CreateDirectory(Path.Combine(root, "song")).FullName;
            string chart = Path.Combine(song, "FINALE.vsc"), vsm = Path.Combine(song, "FINALE.vsm");
            const string chartText = "0,3,0,b:120\r\n0,0,0\r\n500,0,1\r\n";
            const string script = "::Main::\nset_mod_val(\"cover1\",0.2);\n";
            File.WriteAllText(chart, chartText);
            File.WriteAllText(vsm, "!obj:obj_custom_gimmick\nmpf\n0,4,wave\n");
            string scripts = Directory.CreateDirectory(Path.Combine(song, "cmpf")).FullName;
            File.WriteAllText(Path.Combine(scripts, "GLOBAL.wave.vsmpf"), script);
            File.WriteAllText(Path.Combine(song, "FINALE_cgmk_config.json"), """{"ENABLE_TEXT":false,"JACKET_MANAGE_MODE":"normal","future_extension":17}""");
            File.WriteAllText(Path.Combine(song, "FINALE_text_title.txt"), "1,original\n");
            File.WriteAllText(Path.Combine(song, "FINALE_story.json"), """{"steps":[]}""");
            string package = Path.Combine(root, "portable.sgv"), copy = Path.Combine(root, "copy.sgv");
            var doc = new EditorDocument(Session.Load(song), enableCrashRecovery: true);
            Guid mark = doc.Mark(1.25);
            doc.SetTextCue("title", 1, "edited");
            doc.EnsureEditableMpfSources();
            string editedMpf = HostAssets.ResolveMpfSources(doc.Project).Files["wave"];
            File.WriteAllText(editedMpf, script.Replace("0.2", "0.7"));
            doc.MarkPackageResourceChanged();
            Check(File.ReadAllText(Path.Combine(scripts, "GLOBAL.wave.vsmpf")) == script, "MPF edits escaped the workspace");
            doc.RecoveryWritten.GetAwaiter().GetResult();
            var recovered = Session.Load(doc.RecoveryPath!);
            Check(recovered.Project.EditorMarkers.Single().Id == mark &&
                File.ReadAllText(recovered.Project.TextFiles!["title"]).Contains("edited") &&
                File.ReadAllText(HostAssets.ResolveMpfSources(recovered.Project).Files["wave"]).Contains("0.7"), "recover edited sources");
            doc.SavePackage(package);
            Check(!doc.Dirty && doc.CanUndo && doc.SavedProjectPath == package, "committed dirty/undo state");
            Check(doc.Project.CreatedWith == Paths.Version, "creation version");
            string originalWorkingCopy = doc.Project.PackageDirectory!;
            Directory.Delete(song, true);
            Directory.Delete(originalWorkingCopy, true);
#if !KG_MOBILE && !KG_SWITCH
            CheckCrashRecovery(root);
#endif
            var opened = Session.Load(package);
            doc = new EditorDocument(opened);
            string packageHash = Hash(package);
            Check(File.ReadAllText(doc.Project.Chart!) == chartText && doc.Markers.Single().Id == mark, "independent reopen");
            Check(doc.TextSources["title"].Contains("edited") && doc.Windows.Root["future_extension"]!.GetValue<int>() == 17, "subtitles and CGMK round trip");
            string oldMpf = HostAssets.ResolveMpfSources(doc.Project).Files["wave"];
            doc.Project.CreatedWith = "prior-build";
            doc.SavePackage(copy);
            Check(Session.Load(copy).Project.CreatedWith == "prior-build", "save as overwrote creation version");
            string newMpf = HostAssets.ResolveMpfSources(doc.Project).Files["wave"];
            File.WriteAllText(newMpf, script);
            doc.MarkPackageResourceChanged();
            Check(oldMpf != newMpf && File.ReadAllText(oldMpf).Contains("0.7") && Hash(package) == packageHash, "Save As shared mutable files");
            string before = Hash(copy);
            using var cancel = new CancellationTokenSource();
            try
            {
                doc.SavePackage(copy, progress: (phase, _) => { if (phase == "Compress") cancel.Cancel(); }, token: cancel.Token);
                throw new InvalidOperationException("Cancellation ignored");
            }
            catch (OperationCanceledException) { }
            Check(doc.Dirty && Hash(copy) == before, "cancel changed committed project");
            var committed = doc.SavePackage(copy);
            Check(!doc.Dirty && Directory.EnumerateFiles(ProjectBackups.Folder(copy), "*.sgv", SearchOption.AllDirectories).Single() is { } backup &&
                Hash(backup) == before, "backup did not preserve prior SGV");
            var export = ChartExport.Prepare(ChartExportInput.Capture(doc, committed), ChartExportKind.ChartFolder, Path.Combine(root, "export"));
            ChartExport.Write(export);
            Check(File.ReadAllText(Path.Combine(root, "export", "FINALE.vsc")) == chartText &&
                File.ReadAllText(Path.Combine(root, "export", "cmpf", "FINALE.wave.vsmpf")) == script, "game export");
            // 从 V1 的真实编辑伴生文件迁移，而非从最初未编辑的歌曲恢复。
            var legacy = new EditorDocument(Session.Load(Path.Combine(root, "export", "Kuroaki.sgv.json")));
            legacy.Mark(3);
            string v1 = legacy.SaveCopy(Path.Combine(root, "legacy.sgv.json"));
            string v1Hash = Hash(v1), oldSource = legacy.Project.Gimmick!, oldHash = Hash(oldSource);
            var migrated = new EditorDocument(Session.Load(v1));
            migrated.Mark(5);
            migrated.SavePackage(Path.Combine(root, "migrated.sgv"));
            Check(migrated.Markers.Count == 3 && Hash(v1) == v1Hash && Hash(oldSource) == oldHash, "legacy migration");
            // 从 SGV 改存引用式工程后，原解包缓存可以安全释放。
            var loose = new EditorDocument(Session.Load(package));
            string cache = loose.Project.PackageDirectory!;
            string json = loose.SaveCopy(Path.Combine(root, "unpacked.sgv.json"));
            Directory.Delete(cache, true);
            loose.Mark(11);
            loose.SaveCopy(json);
            var referenced = Session.Load(json);
            Check(referenced.Project.Version == 1 && File.ReadAllText(referenced.Project.Chart!) == chartText &&
                File.ReadAllText(HostAssets.ResolveMpfSources(referenced.Project).Files["wave"]).Contains("0.7") &&
                referenced.Project.EditorMarkers.Any(marker => marker.Beat == 11), "persistent legacy resources after cache removal");
            Check(!Directory.Exists(Path.Combine(root, ".kuroaki")) &&
                Path.GetDirectoryName(referenced.Project.Gimmick) == ProjectBackups.WorkingFolder(json), "local V1 work directory");
            CheckOldWorkingFiles(root);
            doc.Mark(8);
            File.AppendAllText(copy, "external change");
            try { doc.SavePackage(copy); throw new InvalidOperationException("conflicting save accepted"); }
            catch (IOException) { }
            using (var file = File.OpenRead(copy))
            {
                file.Seek(-1, SeekOrigin.End);
                Check(doc.Dirty && file.ReadByte() == 'e', "external edit overwritten");
            }
            doc.RecoveryWritten.GetAwaiter().GetResult();
            Console.WriteLine("PASS SGV lifecycle: isolated MPF, recovery, atomic save and cancellation, migration, independent reopen and Chart Folder export");
            return 0;
        }
        finally
        {
            ProjectBackups.TestStorage.Value = null;
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

#if !KG_MOBILE && !KG_SWITCH
    /// <summary>测试子进程在草稿刷盘后等待被终止，用以验证异常退出不会运行正常清理逻辑。</summary>
    internal static int RunCrashFixture(string root)
    {
        ProjectBackups.TestStorage.Value = Path.Combine(root, "user");
        var document = new EditorDocument(Session.Load(Path.Combine(root, "portable.sgv")), enableCrashRecovery: true);
        document.Mark(42);
        document.RecoveryWritten.GetAwaiter().GetResult();
        Console.WriteLine("RECOVERY_READY " + document.RecoveryPath);
        Console.Out.Flush();
        Thread.Sleep(TimeSpan.FromMinutes(1));
        return 1;
    }

    static void CheckCrashRecovery(string root)
    {
        string executable = Environment.ProcessPath ?? throw new IOException("Missing test executable.");
        var start = new ProcessStartInfo(executable) { RedirectStandardOutput = true, UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
        start.ArgumentList.Add("--sgv-crash-fixture");
        start.ArgumentList.Add(root);
        using var child = Process.Start(start) ?? throw new IOException("Could not start SGV recovery test.");
        string? ready;
        try
        {
            ready = child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(45)).GetAwaiter().GetResult();
        }
        finally
        {
            if (!child.HasExited) child.Kill();
            child.WaitForExit();
        }
        const string signal = "RECOVERY_READY ";
        Check(ready?.StartsWith(signal, StringComparison.Ordinal) == true, "crash fixture did not flush its journal");
        var restored = Session.Load(ready![signal.Length..]);
        Check(restored.Project.EditorMarkers.Any(marker => marker.Beat == 42), "could not restore killed editor");
    }
#endif

    static void CheckLightweight(string root)
    {
        string tree = Path.Combine(root, "linked");
        string song = Directory.CreateDirectory(Path.Combine(tree, "music")).FullName;
        string save = Path.Combine(tree, "projects", "edit.sgv");
        string InSong(string name) => Path.Combine(song, name);
        void Put(string name, string text) => File.WriteAllText(InSong(name), text);
        Put("ENCORE.vsc", "0,3,0,b:120\n500,0,2\n");
        Put("ENCORE.vsm", "!obj:obj_custom_gimmick\n!story:story.json\nmpf\n0,4,wave\n");
        Put("story.json", """{"steps":[]}""");
        Put("ENCORE.vsp", "#Layer\nL,0\n#Image\nL:\nstatic,icon,icon.png,0\n");
        Put("ENCORE_text.txt", "0,hello\n");
        Put("info.json", """{"name":"Linked","audio_id":"music.wav","jacket":"jacket.png","difficulty_display_4":"18"}""");
        Put("cgmk_config.json", """{"JACKET_MANAGE_MODE":"normal","future_option":42}""");
        Directory.CreateDirectory(InSong("cmpf"));
        Put("cmpf/ENCORE.wave.vsmpf", "::Main::\n");
        Put("cmpf/GLOBAL.wave.vsmpf", "// fallback\n");
        Put("cmpf/ENCORE.unused.vsmpf", "// retained\n");
        Put("cmpf/FINALE.wave.vsmpf", "// unrelated\n");
        ProjectCollectionChecks.WritePng(InSong("icon.png"), 1);
        ProjectCollectionChecks.WritePng(InSong("jacket.png"), 2);
        NativeSequenceAudio.WriteFloatWave(InSong("music.wav"), new AudioData(new float[48000], 48000, 1));
        var doc = new EditorDocument(Session.Load(InSong("ENCORE.vsc")));
        doc.Mark(4);
        doc.SaveCopy(save);
        string work = doc.Project.PackageDirectory!;
        bool Has(string name) => File.Exists(Path.Combine(work, "song", name));
        Check(doc.Project.Lightweight && new FileInfo(save).Length < new FileInfo(InSong("music.wav")).Length &&
            !Has("ENCORE.vsc") && !Has("music.wav") && !Has("jacket.png") &&
            Has("ENCORE.vsm") && Has("ENCORE.vsp") && Has("icon.png") && Has("ENCORE_text.txt") &&
            Has("cmpf/ENCORE.wave.vsmpf") && Has("cmpf/GLOBAL.wave.vsmpf") && Has("cmpf/ENCORE.unused.vsmpf") &&
            !Has("cmpf/FINALE.wave.vsmpf"), "lightweight package layout");
        string body = File.ReadAllText(Path.Combine(work, ProjectSnapshot.ManifestName));
        Check(body.Contains("../music/ENCORE.vsc") && !body.Contains(root), "lightweight manifest paths");
        Check(ChartExport.Prepare(ChartExportInput.Capture(doc, Session.Load(save)), ChartExportKind.Vsm,
            InSong("ENCORE.vsm"), overwrite: true).SourceVsm != null, "original VSM protection lost after lightweight save");
        Directory.Delete(work, true);
        Directory.Delete(InSong("cmpf"), true);
        foreach (string name in new[] { "ENCORE.vsm", "ENCORE.vsp", "icon.png", "ENCORE_text.txt", "cgmk_config.json", "story.json" })
            File.Delete(InSong(name));
        string moved = Path.Combine(root, "moved");
        Directory.Move(tree, moved);
        string path = Path.Combine(moved, "projects", "edit.sgv");
        var session = Session.Load(path);
        doc = new EditorDocument(session);
        Check(doc.Project.Lightweight && session.Images.Items.Single().Id == "icon" && session.Chart.Notes.Count > 0 &&
            doc.Windows.Root["future_option"]!.GetValue<int>() == 42 && doc.TextSources.Values.Any(t => t.Contains("hello")) &&
            File.Exists(EpisodeScript.Find(doc.Project, session.Chart)) &&
            HostAssets.ResolveMpfSources(doc.Project).Files.ContainsKey("unused") && RecentSource.Title(path).Contains("Linked"),
            "linked project moved, script, VSP, captions, configuration and recent title");
        doc.Mark(9);
        doc.SaveCopy(path);
        var chartExport = ChartExport.Prepare(ChartExportInput.Capture(doc, Session.Load(path)),
            ChartExportKind.ChartFolder, Path.Combine(root, "linked-export"));
        ChartExport.Write(chartExport);
        Check(File.Exists(Path.Combine(chartExport.Destination, "cmpf", "ENCORE.wave.vsmpf")) &&
            File.Exists(Path.Combine(chartExport.Destination, "ENCORE.vsp")), "chart folder from linked package");
        string full = Path.Combine(root, "share.sgv");
        doc.SavePackage(full);
        Directory.Delete(Path.Combine(moved, "music"), true);
        try { Session.Load(path); throw new Exception("Missing linked files were silently accepted."); }
        catch (FileNotFoundException) { }
        var standalone = Session.Load(full);
        Check(!standalone.Project.Lightweight && standalone.Project.EditorMarkers.Count == 2 &&
            File.Exists(standalone.Project.Audio) && File.Exists(standalone.Project.Jacket) &&
            standalone.Images.Items.Single().Id == "icon" && File.Exists(EpisodeScript.Find(standalone.Project, standalone.Chart)),
            "portable export from lightweight project");
        new EditorDocument(standalone).SaveCopy(full);
        Check(!Session.Load(full).Project.Lightweight, "saving an existing full pack must keep it portable");
        Console.WriteLine("PASS lightweight SGV: raw TAR, relative media links, embedded authoring, move, resave, missing files and full export");
    }

    static void CheckOldWorkingFiles(string root)
    {
        string dir = Directory.CreateDirectory(Path.Combine(root, "old")).FullName;
        string path = Path.Combine(dir, "edit.sgv.json");
        string old = ProjectBackups.OldWorkingFolder(path);
        string assets = Directory.CreateDirectory(Path.Combine(old, "edit.editor-assets")).FullName;
        string song = Directory.CreateDirectory(Path.Combine(old, "sources-original", "song")).FullName;
        File.WriteAllText(Path.Combine(song, "ENCORE.vsc"), "0,3,0,b:120\n1000,0,0\n");
        File.WriteAllText(Path.Combine(song, "cgmk_config.json"), """{"JACKET_MANAGE_MODE":"normal"}""");
        ProjectCollectionChecks.WritePng(Path.Combine(assets, "icon.png"), 1);
        File.WriteAllText(Path.Combine(old, "edit.editor.vsm"), "!obj:obj_custom_gimmick\n0,0,linear,0,1,imgalp_icon,-1\n");
        File.WriteAllText(Path.Combine(old, "edit.editor.vsp"), "#Layer\nL,0\n#Image\nL:\nstatic,icon,edit.editor-assets/icon.png,0\n");
        const string prefix = ".kuroaki/projects/edit.sgv.json/";
        File.WriteAllText(path, AppJson.Serialize(new ViewerProject
        {
            Chart = prefix + "sources-original/song/ENCORE.vsc", Gimmick = prefix + "edit.editor.vsm",
            Images = prefix + "edit.editor.vsp", ImagePathsRelativeToVsp = true, Profile = "core", RoomPreset = "none"
        }, ViewerProject.Json));
        var editor = new EditorDocument(Session.Load(path));
        editor.Mark(3);
        editor.SaveCopy(path);
        Check(File.Exists(Path.Combine(assets, "icon.png")) && !File.ReadAllText(path).Contains(".kuroaki"),
            "legacy source preserved and manifest rebound");
        Directory.Move(Path.Combine(dir, ".kuroaki"), Path.Combine(root, "offline"));
        var opened = Session.Load(path);
        Check(opened.Images.Items.Single().Id == "icon" && opened.Chart.Notes.Count > 0 &&
            opened.Project.EditorMarkers.Single().Beat == 3, "V1 still depends on old working files");
        var next = new EditorDocument(opened);
        next.Mark(5);
        next.SaveCopy(path);
        Check(!Directory.Exists(Path.Combine(dir, ".kuroaki")) && Session.Load(path).Project.EditorMarkers.Count == 2,
            "V1 recreated hidden folder");
        Check(Directory.EnumerateFiles(ProjectBackups.Folder(path), "edit.editor.vsm", SearchOption.AllDirectories).Any(),
            "V1 companion backup missing");
        Console.WriteLine("PASS relocated V1: old VSM/VSP, image and extracted chart survive offline .kuroaki and resave");
    }

    static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    static void CheckTextTracks(string temp)
    {
        string song = Directory.CreateDirectory(Path.Combine(temp, "text")).FullName;
        string file = Path.Combine(song, "FINALE.vsm");
        // Custom 默认使用 Plaudite 曲绘，纯字幕测试不能依赖本机的 Assets/Catalog。
        File.WriteAllText(Path.Combine(song, "FINALE_cgmk_config.json"), """{"JACKET_MANAGE_MODE":"normal"}""");
        File.WriteAllText(file, """
            !obj:obj_custom_gimmick
            0,4,linear,90,130,textY_text1,-1
            4,2,linear,1,2,textscale_text1,-1
            6,2,linear,1,0,textalp_text1,-1
            """);
        var project = new ViewerProject { Gimmick = file, Bpm = 60, RoomPreset = "none", GameUiEnabled = false, Profile = "core" };
        var doc = new EditorDocument(new Session(project));
        string original = doc.Vsm.Text;
        string id = doc.AddText("Caption", 0, true);
        Check(id == "text1", $"Existing text1 channels were left unbound: created {id}");
        Check(doc.Vsm.Clips.Count(c => c.Name == "textY_text1") == 1, "Initial pose masked an existing animation");
        doc.Undo();
        Check(doc.Vsm.Text == original && doc.TextSources.Count == 0, "Caption creation did not undo atomically");
        doc.Redo();
        Check(doc.AddText("Another", 0, true) == "text2", "An existing caption was reused");
        string package = Path.Combine(temp, "captions.sgv");
        doc.SavePackage(package);
        Verify(Session.Load(package), id);

        // 旧工程里只有 text2 的字幕文件，但动画仍引用 text1。绑定必须改写 VSM，而非仅移动 UI 行。
        File.WriteAllText(Path.Combine(song, "FINALE_text_text2.txt"), "0,Caption\n");
        var old = new EditorDocument(new Session(project.Copy()));
        var clips = old.Vsm.Clips.ToArray();
        old.BindTextMotion("text1", "text2");
        Check(old.Vsm.Clips.SequenceEqual(clips.Select(c => c with { Name = c.Name.Replace("_text1", "_text2") })),
            "Rebinding changed clip identity, order or animation values");
        old.Undo();
        Check(old.Vsm.Text == original, "Rebinding did not undo all properties at once");
        old.Redo();
        string repaired = Path.Combine(temp, "repaired.sgv");
        old.SavePackage(repaired);
        Verify(Session.Load(repaired), "text2");
        Console.WriteLine("PASS caption binding: existing Y/scale/opacity, repair, undo/redo and save/reopen");

        static void Verify(Session session, string id)
        {
            var track = session.Texts.Tracks.Single(t => t.Id == id);
            KenomaGMK.Runtime.Timeline.CustomGimmickEmitter.TextBlock? At(double beat) =>
                KenomaGMK.Runtime.Timeline.CustomGimmickEmitter.EvaluateText(track.Id, track.At(beat),
                    name => session.Timeline.Get(name, session.Timeline.Bpm.Time(beat)), 10, null);
            Check(track.At(2) == "Caption" && At(2)?.Layout.Matrix.M32 == 110 && At(5)?.Layout.Matrix.M11 == 1.5f &&
                At(7)?.Alpha == .5f && At(8) == null, "Caption transform or visibility lost after save/reopen");
        }
    }

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException("SGV lifecycle: " + message);
    }
}
