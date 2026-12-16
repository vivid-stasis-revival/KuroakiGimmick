using System.Text;
using System.Text.Json.Nodes;
using KuroakiGimmick.Core.Editing;
using KuroakiGimmick.Graphics;
using StbImageWriteSharp;

namespace KuroakiGimmick.Core;

/// <summary>用磁盘歌曲和真实编辑器装载路径验证 SGV 收集范围、难度回退及包内资源边界。</summary>
internal static class ProjectCollectionChecks
{
    // --sgv-test 也在不带游戏素材的发布包中执行，所有图像均由测试生成。
    internal static void WritePng(string path, int width)
    {
        using var stream = File.Create(path);
        new ImageWriter().WritePng(Enumerable.Repeat((byte)255, width * 4).ToArray(), width, 1,
            ColorComponents.RedGreenBlueAlpha, stream);
    }

    static void CheckDifficultyBadge()
    {
        Check(GameUiRenderer.DifficultyNumberFrame("17+") == 27 && GameUiRenderer.DifficultyNumberFrame("18") == 18
            && GameUiRenderer.DifficultyNumberFrame("19") == -1, "Original level sprite boundaries");
        Check(GameUiRenderer.ComposedLevelWidth("18+") == 14 && GameUiRenderer.ComposedLevelWidth("25+") == 15
            && GameUiRenderer.ComposedLevelWidth("42") == 11 && GameUiRenderer.ComposedLevelWidth("0+") == 9
            && GameUiRenderer.ComposedLevelWidth("3.98 Star") == 0, "Extended level glyph widths");
        var frames = Enumerable.Range(0, 120).Select(i => GameUiRenderer.AnimatedDifficultyFrame(i / 60d)).ToArray();
        Check(frames.All(f => f is >= 0 and <= 25) && frames.Distinct().Count() > 1
            && frames[60] == GameUiRenderer.AnimatedDifficultyFrame(1), "17+++ range and seek");

        var folder = Directory.CreateTempSubdirectory("kg-badge-");
        try
        {
            string root = folder.FullName, side = Path.Combine(root, SongInfo.ShatterFile);
            File.WriteAllText(Path.Combine(root, "info.json"), """{"name":"test","difficulty_display_3":"17+"}""");
            File.WriteAllText(Path.Combine(root, "FINALE.vsc"), "0,0,0\n");
            File.WriteAllText(Path.Combine(root, "LEGACY.vsc"), "0,0,0\n");
            File.WriteAllText(side, """{"difficulty_name":"LEGACY","difficulty_number":"25+"}""");
            var p = SongFiles.Open(side);
            Check(Path.GetFileName(p.Chart) == "LEGACY.vsc" && SongMetadata.Load(p, new Chart()).Level == "25+",
                "Open custom sidecar instead of default chart");
            Check(SongFiles.Difficulties(root, SongInfo.Read(root)) is
                [{ Name: "FINALE", Level: "17+" }, { Name: "LEGACY", Level: "25+", Chart: not null }],
                "No duplicate SHATTER placeholder");
            p.RoomPreset = "none";
            p.Profile = "core";
            var saved = ProjectSnapshot.Capture(new EditorDocument(new Session(p))).Write(Path.Combine(root, "snapshot"));
            Check(SongMetadata.Load(saved, new Chart()).Level == "25+", "Preserve alias sidecar in snapshot");
            p.SongLevel = "42";
            Check(SongMetadata.Load(p, new Chart()).Level == "42", "Explicit song level override");
        }
        finally { folder.Delete(true); }
        Console.WriteLine("PASS custom difficulty metadata, snapshot and HUD levels");
    }

    internal static void Run()
    {
        CheckDifficultyBadge();
        string root = Directory.CreateTempSubdirectory("kg-sgv-collection-").FullName;
        try
        {
            // 通过与裸谱面入口相同的歌曲和 Session 解析器装载；合成夹具不需要共享房间/对象素材。
            Session Open(string path)
            {
                var project = SongFiles.Open(path);
                project.RoomPreset = "none";
                project.Profile = "core";
                return new Session(project);
            }
            string original = Directory.CreateDirectory(Path.Combine(root, "original")).FullName;
            string FileIn(string path) => Path.Combine(original, path);
            void Put(string name, string value) => File.WriteAllText(FileIn(name), value);
            void Png(string name, int width) => WritePng(FileIn(name), width);
            Put("ENCORE.vsc", "0,3,0,b:120\n1200,0,2\n");
            Put("SHATTER.vsc", "0,3,0,b:150\n1750,0,1\n");
            Put("ENCORE.vsm", "!obj:obj_custom_gimmick\r!story:../outside.json\r");
            File.WriteAllText(Path.Combine(root, "outside.json"), """{"disabled":true}""");
            Put("info.json", """{"name":"main","audio_id":"main.wav","jacket":"main.png","enc_data":{"name":"B","audio_id":"enc.wav","preview_id":"preview.wav","jacket":"enc.png","jacket_animated":true}}""");
            Put("shatterinfo.json", """{"name":"S","difficulty_name":"SPECIAL","audio_id":"shatter.wav","jacket":"shatter.png"}""");
            foreach (string name in new[] { "main", "enc", "preview", "shatter" })
                NativeSequenceAudio.WriteFloatWave(FileIn(name + ".wav"), new AudioData(new float[480], 48000, 1));
            Png("main.png", 1);
            Png("enc.png", 2);
            Png("shatter.png", 1);
            Png("unused.png", 1);
            File.Copy(FileIn("unused.png"), FileIn("identical.png"));
            Png("jacket[3].png", 1);
            Directory.CreateDirectory(FileIn("Jackets"));
            Png("Jackets/song_transparent.png", 1);
            Put("ENCORE.vsp", "#Layer\na,3\n#Image\na:\nstatic,unused,unused.png,0\nstatic,alias,identical.png,1\n");
            Put("ENCORE.vsv", "inert warp data");
            Put("GLOBAL.vsv", "global warp");
            Put("ENCORE_text.txt", "0,legacy\n");
            Put("ENCORE_text_hidden.txt", "1,dormant\n");
            Put("cgmk_config.json", """{"ENABLE_TEXT":false,"JACKET_MANAGE_MODE":"normal","ECG_WINDOW_MOVEMENT_EVENTS":[],"enabled_later":{"option":3}}""");
            Put("window_movement.json", """{"format":"ExtCustomGimmick.WindowMovement","events":[]}""");
            Directory.CreateDirectory(FileIn("cmpf"));
            Put("cmpf/ENCORE.x.vsmpf", "# current");
            Put("cmpf/GLOBAL.x.vsmpf", "# shadowed");
            Put("cmpf/GLOBAL.y.vsmpf", "# fallback");
            Put("cmpf/SHATTER.x.vsmpf", "# unrelated");
            string first = Path.Combine(root, "encore");
            var snapshot = ProjectSnapshot.Capture(new EditorDocument(Open(FileIn("ENCORE.vsc"))));
            var p = snapshot.Write(first);
            var session = new Session(p);
            string song = SongFiles.Root(p)!;
            bool Has(string name) => File.Exists(Path.Combine(song, name));
            Check(p.JacketAnimated && session.Jackets.AnimatedFrames == 2 && session.Song.DifficultyFrame == 5 &&
                SongInfo.Read(song)?.Effective("ENCORE").DisplayDifficulty == "BACKSTAGE" &&
                Path.GetFileName(p.Jacket) == "enc.png" && Path.GetFileName(p.Audio) == "enc.wav" &&
                Has("preview.wav") && !Has("main.png") && !Has("main.wav"), "BACKSTAGE overrides and animation");
            Check(Has("jacket[3].png") && Has("Jackets/song_transparent.png"), "implicit alternate jackets");
            Check(Has("ENCORE_text.txt") && Has("ENCORE_text_hidden.txt") && session.Texts.Tracks.Count == 0 &&
                Has("GLOBAL.vsv") && Has("ENCORE.vsv") && Has("window_movement.json"), "disabled editable sources");
            Check(Has("cmpf/ENCORE.x.vsmpf") && Has("cmpf/GLOBAL.x.vsmpf") && Has("cmpf/GLOBAL.y.vsmpf") &&
                !Has("cmpf/SHATTER.x.vsmpf") && !Has("SHATTER.vsc") && !Has("shatterinfo.json"), "MPF fallback and scope");
            Check(Has("unused.png") && !Has("identical.png") &&
                File.ReadAllText(p.Images!).Contains("static,alias,unused.png,1"), "explicit image aliases");
            Check(Has("assets/outside.json") && File.ReadAllText(p.Gimmick!).Contains("!story:assets/outside.json\r"),
                "external story with CR line endings");

            var shatter = ProjectSnapshot.Capture(new EditorDocument(Open(FileIn("SHATTER.vsc"))))
                .Write(Path.Combine(root, "shatter"));
            var item = SongInfo.Read(SongFiles.Root(shatter)!)!.Effective("SHATTER");
            Check(item.DisplayDifficulty == "SPECIAL" && Path.GetFileName(shatter.Audio) == "shatter.wav" &&
                Path.GetFileName(shatter.Jacket) == "shatter.png" && !File.Exists(Path.Combine(SongFiles.Root(shatter)!, "ENCORE.vsc")),
                "SHATTER metadata");
            // 保留一个完整的最小 VSB 流；V2 不应把其音符或内嵌 mod 转写为 VSC。
            byte[] vsb = Convert.FromHexString("5653430100C0A0A200A300A400007A44A1C1FF");
            File.WriteAllBytes(FileIn("FINALE.vsb"), vsb);
            var binary = ProjectSnapshot.Capture(new EditorDocument(Open(FileIn("FINALE.vsb")))).Write(Path.Combine(root, "binary"));
            Check(Path.GetExtension(binary.Chart) == ".vsb" && File.ReadAllBytes(binary.Chart!).SequenceEqual(vsb), "unchanged VSB bytes");

            string standalone = Directory.CreateDirectory(Path.Combine(root, "standalone")).FullName;
            string standaloneVsm = Path.Combine(standalone, "solo.vsm");
            File.WriteAllText(standaloneVsm, "!obj:obj_base_gimmick\r\n// test\n", new UnicodeEncoding(false, true));
            var solo = ProjectSnapshot.Capture(new EditorDocument(Open(standaloneVsm))).Write(Path.Combine(root, "solo"));
            Check(solo.Chart == null && solo.Audio == null && File.ReadAllBytes(solo.Gimmick!).SequenceEqual(File.ReadAllBytes(standaloneVsm)),
                "standalone VSM encoding and mixed endings");
            void Reject(string file, string bad)
            {
                string good = File.ReadAllText(file);
                File.WriteAllText(file, bad);
                bool rejected = false;
                try { ProjectSnapshot.ReadManifest(first); }
                catch (IOException) { rejected = true; }
                catch (InvalidDataException) { rejected = true; }
                finally { File.WriteAllText(file, good); }
                Check(rejected, "unsafe reference accepted in " + Path.GetFileName(file));
            }
            Reject(p.Images!, "#Layer\na,0\n#Image\na:\nstatic,x,../../secret.png,0\n");
            Reject(p.Gimmick!, "!obj:obj_custom_gimmick\r\u2003!story:../../outside.json");
            Reject(p.WindowMotion!, """{"ECG_WINDOW_MOVEMENT_FILE":"../../outside.json"}""");
            string manifest = Path.Combine(first, ProjectSnapshot.ManifestName);
            var altered = JsonNode.Parse(File.ReadAllText(manifest))!.AsObject();
            altered["Chart"] = "C:/x.vsc";
            Reject(manifest, altered.ToJsonString());
            altered = JsonNode.Parse(File.ReadAllText(manifest))!.AsObject();
            altered["Images"] = "song/ENCORE_text.txt";
            Reject(manifest, altered.ToJsonString());
            var font = new EditorDocument(Open(FileIn("ENCORE.vsc")));
            font.Project.GameUiFont = "fnt_authored";
            bool fontWarning = false;
            try { ProjectSnapshot.Capture(font).Write(Path.Combine(root, "font")); }
            catch (InvalidDataException ex) { fontWarning = ex.Message.Contains("fnt_authored"); }
            Check(fontWarning, "custom HUD font dependency");
            Put("game-ui.gameui.json", "{}");
            bool warned = false;
            try { snapshot.Write(Path.Combine(root, "custom")); }
            catch (InvalidDataException ex) { warned = ex.Message.Contains("game-ui.gameui.json"); }
            Check(warned, "custom dependency warning");
            Console.WriteLine("PASS SGV collection: BACKSTAGE, SHATTER, standalone, inactive sources, jacket sets, deduplication, unsafe references");
        }
        finally { Directory.Delete(root, true); }
    }

    static void Check(bool condition, string subject)
    {
        if (!condition) throw new InvalidDataException("SGV dependency regression: " + subject);
    }
}
