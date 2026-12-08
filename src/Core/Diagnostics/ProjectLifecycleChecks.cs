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

    static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException("SGV lifecycle: " + message);
    }
}
