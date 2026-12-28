using KuroakiGimmick.Core;

namespace KuroakiGimmick.UI;

public sealed partial class Viewer
{
    void SmokeLaneBeams()
    {
        var temp = Directory.CreateTempSubdirectory("kg-beams-");
        try
        {
            string file = Path.Combine(temp.FullName, "FINALE.vsc");
            File.WriteAllText(file, "0,3,0,b:120\n500,0,0\n500,0,3\n");
            byte[] Frame(int width, double opacity, double background = 1, bool showNotes = true, bool green = false, bool enhanceAuto = false)
            {
                string mods = "!obj:obj_base_gimmick\n0,0,linear,0,0,particle_alpha,-1\n" +
                    $"0,0,linear,0,{background},bgalph,-1\n" + (green ? "0,0,linear,1,1,chorus_greenleft_overlay,-1\n" : "");
                var session = new Session(new ViewerProject { Chart = file, RoomPreset = "none", Profile = "core",
                    GameUiEnabled = false, RenderWidth = width, LaneBeamOpacity = opacity, EnhanceAuto = enhanceAuto }, editedVsm: mods);
                return ReadUnfilteredSource(session, .5625, showNotes);
            }
            foreach (int w in new[] { 320, 640 })
            {
                var off = Frame(w, 0);
                if (!Frame(w, 0, enhanceAuto: true).SequenceEqual(off) || Frame(w, 1, enhanceAuto: true).SequenceEqual(off))
                    throw new Exception("EnhanceAuto must respect beam opacity without adding a key overlay.");
                var full = Frame(w, 1);
                var half = Frame(w, .5);
                var green = Frame(w, 1, green: true);
                int Index(int x, int y) => 4 * (w / 320) * (y * w + x);
                int left = Index(126, 88), right = Index(195, 88), middle = Index(149, 88);
                if (full[left + 2] <= half[left + 2] || half[left + 2] <= off[left + 2] ||
                    full[right] <= off[right] || green[left + 1] <= full[left + 1] ||
                    full[middle + 2] != off[middle + 2] ||
                    !Frame(w, 0, 0).SequenceEqual(Frame(w, 1, 0)) ||
                    !Frame(w, 0, showNotes: false).SequenceEqual(Frame(w, 1, showNotes: false)))
                    throw new Exception("Lane beam colour, opacity or visibility mismatch at " + w);
            }
            Console.WriteLine("PASS GPU lane beams: 320/640, opacity, greenleft, side colours, bgalph and NOTES gate");
            // 第一列尚在常规预取范围外时，负长条的另一端已经进入画面。
            string empty = Path.Combine(temp.FullName, "empty.vsc");
            File.WriteAllText(empty, "0,3,0,b:120\n");
            File.WriteAllText(file, "0,3,0,b:120\n2000,2,0,500\n");
            Session Load(string path) => new(new ViewerProject { Chart = path, RoomPreset = "none", Profile = "core",
                GameUiEnabled = false, RenderWidth = 320, ScrollSpeed = 3 }, editedVsm: "!obj:obj_base_gimmick\n0,0,linear,0,0,particle_alpha,-1\n");
            var reverse = Load(file);
            var blank = Load(empty);
            byte[] Read(Session session, double time) => ReadUnfilteredSource(session, time);
            foreach (bool enhanced in new[] { false, true })
            {
                reverse.Project.EnhanceAuto = enhanced;
                foreach (double time in new[] { .45, .9, 1.95, 2.7 })
                {
                    var frame = Read(reverse, time);
                    var background = Read(blank, time);
                    if (frame.SequenceEqual(background) != (time > 2))
                        throw new Exception($"Reverse hold visibility at {time}s (EnhanceAuto={enhanced}).");
                }
            }
            Console.WriteLine("PASS GPU reverse hold: enters from the early end, stays until the head, both preview modes");
            File.WriteAllText(file, "0,3,0,b:120\n500,2,0,3000\n1000,6,0\n");
            var interrupted = Load(file);
            interrupted.Project.EnhanceAuto = true;
            var intact = Load(file);
            // 在条身上取样，避开雷、尾帽和判定粒子。回拖过断按点时也要恢复原亮度。
            foreach (double at in new[] { .99, 1.12, .82, 1.12 })
            {
                const int blue = (320 * 75 + 126) * 4 + 2;
                int background = Read(blank, at)[blue];
                int full = Read(intact, at)[blue] - background;
                int actual = Read(interrupted, at)[blue] - background;
                double expected = at < .965 ? full : full * .5;
                if (full < 50 || Math.Abs(actual - expected) > 3)
                    throw new Exception($"Released hold at {at}s: expected {expected}, got {actual}, full {full}");
            }
            Console.WriteLine("PASS GPU held, released and re-grabbed Hold alpha with reverse seek");
            // A chip one pixel below a dim tail must stay bright. A VSP layer between
            // obj_pressed_holds and obj_note_rendering covers only the tail and body.
            File.WriteAllText(file, "0,3,0,b:120\n500,2,0,2000\n1000,6,0\n1976.667,0,0\n");
            byte[] TailProbe(int priority)
            {
                var probe = new Session(new ViewerProject { Chart = file, RoomPreset = "none", Profile = "core",
                    GameUiEnabled = false, RenderWidth = 320, ScrollSpeed = 3, EnhanceAuto = true },
                    editedVsm: "!obj:obj_custom_gimmick\n0,0,linear,0,0,particle_alpha,-1\n" +
                        "0,0,linear,0,1,imgalp_probe,-1\n0,0,linear,0,160,imgx_probe,-1\n0,0,linear,0,60,imgy_probe,-1\n",
                    editedVsp: $"#Layer\nprobe,{priority}\n#Image\nprobe:\nstatic,probe,sp_holdnote_overlay.png,0,320,180\n",
                    imageResourceRoot: Path.Combine(Paths.Assets, "GameCommon"));
                return Read(probe, 1.893333);
            }
            var behind = TailProbe(-175);
            var between = TailProbe(-125);
            int Blue(byte[] frame, int row) => frame[(320 * row + 116) * 4 + 2];
            if (Blue(behind, 118) < 120 || Blue(between, 118) > 60 || Blue(between, 119) < 245 ||
                Blue(behind, 130) < 120 || Blue(between, 130) > 60)
                throw new Exception($"Hold / Chip layer order: {Blue(behind, 118)}, {Blue(between, 118)}, {Blue(between, 119)}, {Blue(behind, 130)}, {Blue(between, 130)}");
            Console.WriteLine("PASS GPU pressed Hold cap and body behind images and incoming chips");
        }
        finally { temp.Delete(true); }
    }

    void SmokeNoteSettings()
    {
        var old = (preferences.HitSoundFile, preferences.HitSoundVolume, preferences.HitSoundHoldTicks, preferences.LaneBeamOpacity);
        double prior = Current.Project.LaneBeamOpacity;
        var oldMode = (preferences.EnhanceAuto, Current.Project.EnhanceAuto);
        var oldProxy = (preferences.Draw74Proxy, Current.Project.Draw74Proxy);
        void Click(float x, float y)
        {
            Handle(new() { Type = 0x401, Button = 1, X = x, Y = y });
            Draw(1440, 940);
            Handle(new() { Type = 0x402, Button = 1, X = x, Y = y });
            Draw(1440, 940);
        }
        try
        {
            OpenSettings();
            Draw(1440, 940);
            Click(150, 210);
            if (settingsSection != "audio") throw new Exception("Audio settings not selected");
            preferences.HitSoundVolume = 1;
            Click(680, 382);
            if (preferences.HitSoundVolume is <= 0 or >= 1)
                throw new Exception("Hit volume bar did not respond to a pointer.");
            if (hitFiles.Contains("Note 1.ogg"))
            {
                hitFiles = ["Note 1.ogg"];
                Click(600, 413);
                if (pendingHitSound == null || !pendingHitSound.Wait(TimeSpan.FromSeconds(5)))
                    throw new Exception("Hit sound selection did not load the Ogg example.");
                UpdateNoteFeedback();
                if (hitSound == null || preferences.HitSoundFile != "Note 1.ogg")
                    throw new Exception("Decoded hit sound not selected.");
                Click(1180, 350);
                if (hitSound != null) throw new Exception("Hit sound OFF did not silence playback.");
            }
            Click(150, 370);
            preferences.LaneBeamOpacity = 0;
            Click(900, 345);
            if (settingsSection != "vsui" || preferences.LaneBeamOpacity is <= .4 or >= .8)
                throw new Exception("Lane beam bar did not respond to a pointer.");
            preferences.EnhanceAuto = false;
            Click(1090, 382);
            if (!Current.Project.EnhanceAuto)
                throw new Exception("Full-width EnhanceAuto control did not update the current preview.");
            if (!new ViewerProject().Draw74Proxy || !new ViewerSettings().Draw74Proxy ||
                !AppJson.Deserialize<ViewerSettings>("{}", ViewerProject.Json)!.Draw74Proxy ||
                AppJson.Deserialize<ViewerSettings>("""{"Draw74Proxy":false}""", ViewerProject.Json)!.Draw74Proxy)
                throw new Exception("Draw_74 default or saved independent setting was lost.");
            Click(150, 585);
            Click(520, 202);
            if (settingsSection != "compatibility" || !preferences.Draw74Proxy || !Current.Project.Draw74Proxy ||
                !Current.CaptureRenderFactory()().Project.Draw74Proxy)
                throw new Exception("Draw_74 setting did not reach preview and export.");
            Click(1080, 202);
            if (preferences.Draw74Proxy || Current.Project.Draw74Proxy)
                throw new Exception("Independent compositor could not be restored.");
            Console.WriteLine("PASS compatibility settings: Draw_74 and independent compositor");
            Console.WriteLine("PASS note feedback settings: hit volume, lane opacity and EnhanceAuto");
        }
        finally
        {
            settings = false;
            settingsSection = "general";
            (preferences.HitSoundFile, preferences.HitSoundVolume, preferences.HitSoundHoldTicks, preferences.LaneBeamOpacity) = old;
            Current.Project.LaneBeamOpacity = prior;
            (preferences.EnhanceAuto, Current.Project.EnhanceAuto) = oldMode;
            (preferences.Draw74Proxy, Current.Project.Draw74Proxy) = oldProxy;
            Draw(1440, 940); // finish the close transition before forwarding editor shortcuts
        }
    }
}
