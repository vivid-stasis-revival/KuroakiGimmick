// 验证 CGMK 1.14.2 编辑入口、撤销及字幕 RGB 渲染。

using KuroakiGimmick.Core;
using KuroakiGimmick.Core.Editing;
using KuroakiGimmick.Core.Windows;
using KuroakiGimmick.Graphics;

namespace KuroakiGimmick.UI;

public sealed partial class Viewer
{
    void SmokeCgmk1142()
    {
        var oldSession = Current;
        var oldEditor = editor;
        string root = Path.Combine(Path.GetTempPath(), "kg-cgmk-ui-" + Guid.NewGuid().ToString("N"));
        void Check(bool value, string label)
        {
            if (!value) throw new InvalidOperationException("CGMK UI: " + label);
        }
        void Sync()
        {
            Current = new Session(editor!.Project.Copy(), editedVsm: editor.Vsm.Text, editedWindows: editor.CompiledWindows());
            renderedRevision = editor.Revision;
            layoutRevision = -1;
            Draw(1440, 940);
        }
        try
        {
            Directory.CreateDirectory(root);
            string vsm = Path.Combine(root, "ENCORE.vsm");
            File.WriteAllText(vsm, "!obj:obj_custom_gimmick\n!proxies:2\n0,0,linear,0,0,cover1,-1\n");
            File.WriteAllText(Path.Combine(root, "cgmk_config.json"), "{\"JACKET_MANAGE_MODE\":\"normal\"}");
            Current = new(new ViewerProject { Gimmick = vsm, Profile = "core", RoomPreset = "none", GameUiEnabled = false });
            editor = new(Current);
            SetClipSelection(null);
            selectedTextId = selectedImageId = null;
            textInspector = imageInspector = false;
            workflow = "";
            void ClickAdd(float x, float y)
            {
                Handle(new() { Type = 0x401, Button = 1, X = x, Y = y });
                Draw(1440, 940);
                Handle(new() { Type = 0x402, Button = 1, X = x, Y = y });
                Sync();
            }

            string beforeStars = editor.Vsm.Text;
            OpenAddGimmick(at: 2);
            SetAddQuery("active_startrans");
            Sync();
            ClickAdd(addListRect.X + 40, addListRect.Y + 14);
            Check(addName == "active_startrans" && addDuration == 0 && addFrom == "0" && addTo == "1" && addProxy == -1,
                "first masked star entry defaults");
            ClickAdd(700, 780);
            var stars = editor.Vsm.Clips.Where(c => GimmickAuthoring.MaskDefault(c.Name) != null).ToArray();
            Check(workflow == "" && stars.Select(c => c.Name).SequenceEqual(new[] {
                "starspawner_timer", "starspd_low", "starspd_high", "active_startrans" }) &&
                stars.All(c => c.Beat == 2 && c.Proxy == -1 && c.Duration == 0 && c.Ease == "linear" &&
                    c.From == "0" && c.To == GimmickAuthoring.MaskDefault(c.Name)) &&
                selectedClip == stars[^1].Id, "star preset / selected event: " + workflowError);
            Check(Current.Stars.Enabled && Current.Stars.Stars.Any(star => star.Mask) &&
                WindowMotionConfig.Flag(editor.Windows.Root, "ENABLE_STARPARTICLE"), "unsaved preset spawns masked stars");
            AddMod(4, "starspd_low", -1);
            Check(editor.Vsm.Clips.Count(c => c.Name == "starspawner_timer") == 1, "later star edits must not reseed");
            editor.Undo();
            editor.Undo();
            Sync();
            Check(editor.Vsm.Text == beforeStars && !Current.Stars.Enabled, "undo preset and config together");
            AddMod(0, "starspd_high", -1);
            Sync();
            Check(Current.Stars.Enabled && editor.Vsm.Clips.Single(c => c.Name == "starspd_high").To == "1.6",
                "quick add initializes masked stars");
            editor.Undo();
            Sync();

            OpenAddGimmick(at: 3);
            SetAddQuery("test_unknown_mod");
            Sync();
            ClickAdd(addSearchRect.X + 45, addSearchRect.Y + 58);
            Check(addName == "test_unknown_mod" && addTemplate == null && addProxy == -1, "use custom identifier from search");
            ClickAdd(850, 510);
            Check(pickingAddObject && addObjects.Contains("obj_times_gimmick"), "OBJ picker exposes the native catalog");
            SetAddQuery("obj_times_gimmick");
            Sync();
            ClickAdd(addListRect.X + 40, addListRect.Y + 14);
            Check(!pickingAddObject && addObject == "obj_times_gimmick" && addQuery == "test_unknown_mod" &&
                ObjectMod("tspl") != null && editor.Vsm.Text == beforeStars, "OBJ selection is staged and loads extra mods");
            ClickAdd(700, 780);
            Check(Current.Chart.ObjectName == "obj_times_gimmick" && editor.Vsm.Clips.Any(c => c.Name == "test_unknown_mod"),
                "commit OBJ and custom event: " + workflowError);
            editor.Undo();
            Sync();
            Check(editor.Vsm.Text == beforeStars, "undo OBJ and event together");
            Console.WriteLine("PASS masked stars, OBJ selection and custom name from search");

            AddMod(0, "changeskin", -1);
            Sync();
            Check(Current.SkinChangeEnabled && Current.Timeline.Get("changeskin", .5) == 1,
                "quick add must enable and preview skin change");
            Check(selectedClip.HasValue, "quick add selects the skin event");
            editor.Undo();
            Sync();
            Check(!Current.SkinChangeEnabled && !editor.Vsm.Clips.Any(c => c.Name == "changeskin"), "quick-add undo restores config and event");
            OpenAddGimmick(GimmickAuthoring.Entry("changeskin"), 0);
            Draw(1440, 940);
            Check(addListMax > 0, "long add list exposes a scrollbar");
            Handle(new() { Type = 0x401, Button = 1, X = addThumb.X + 3, Y = addThumb.Y + 2 });
            Handle(new() { Type = 0x400, X = addRail.X, Y = addRail.Y + addRail.H });
            Handle(new() { Type = 0x402, Button = 1, X = addRail.X, Y = addRail.Y + addRail.H });
            Check(addListScroll == addListMax && addGrab == null && addName == "changeskin", "scrollbar reaches last row without selecting it");
            addTo = "3";
            CommitGimmick();
            Sync();
            Check(workflow == "" && Current.SkinChangeEnabled && Current.Timeline.Get("changeskin", .5) == 3,
                "add dialog enables skin change");
            SetClipSelection(editor.Vsm.Clips.Single(c => c.Name == "changeskin").Id);
            // 用真实 SDL 鼠标输入操作检视器。CGMK 开关前有七个可编辑字段，先将开关滚入视图。
            inspectorScroll = 7;
            motion.Snap("inspector-scroll", inspectorScroll);
            Draw(1440, 940);
            motion.Snap("inspector-scroll", inspectorScroll);
            Draw(1440, 940);
            float x = editorInspectorRect.X + editorInspectorRect.W / 2,
                y = editorInspectorRect.Y + 70 + (7 - inspectorScroll) * 31;
            Handle(new() { Type = 0x401, Button = 1, X = x, Y = y });
            Draw(1440, 940);
            Handle(new() { Type = 0x402, Button = 1, X = x, Y = y });
            Sync();
            Check(!WindowMotionConfig.Flag(editor.Windows.Root, "ENABLE_SKIN_CHANGE") && !Current.SkinChangeEnabled,
                "inspector click disables skin change");
            editor.Undo();
            Sync();
            Check(Current.SkinChangeEnabled, "inspector toggle can be undone");

            foreach (string name in new[] { "prtrX", "prtrY", "prtrD", "prsy" })
            {
                newProxy = -1;
                OpenAddGimmick();
                PickGimmick(GimmickAuthoring.Search("prt").Single(e => e.Name == name));
                Check(addProxy == 0, name + " suggests the first proxy, not GLOBAL");
                addProxy = -1;
                CommitGimmick();
                Check(workflow == "add" && workflowError.Length > 0, name + " rejects GLOBAL");
                addProxy = name == "prtrX" ? 0 : 1;
                CommitGimmick();
                Check(workflow == "" && editor.Vsm.Clips.Any(c => c.Name == name && c.Proxy == addProxy),
                    name + " was not added to the chosen proxy: " + workflowError);
            }

            using var font = new SceneFont(Canvas.Gpu);
            using var target = new Target(Canvas.Gpu, 320, 180);
            foreach (bool legacy in new[] { true, false })
                foreach (uint rgb in new uint[] { 0xff0000, 0x0000ff })
                {
                    Current.Texts.Tracks.Clear();
                    Current.Texts.Tracks.Add(new(legacy ? "" : "label", "synthetic", [new(0, "RGB")]));
                    double Value(string name) => name is "textX_labelb" or "textY_labelb" ? 0 : name.Split('_')[0] switch
                    {
                        "textX" => 160,
                        "textY" => 90,
                        "textcolhex" or "textcolrgb" => rgb,
                        var kind => CustomText.Default(kind, legacy)
                    };
                    Canvas.Begin(target, 320, 180, 320, 180, Color.Hex(0));
                    font.Draw(Canvas, Current, .5, values: Value);
                    byte[] pixels = Canvas.Read(target);
                    int lit = 0, channel = rgb == 0xff0000 ? 0 : 2, other = 2 - channel;
                    for (int i = 0; i < pixels.Length; i += 4)
                    {
                        if (pixels[i + channel] > 32) lit++;
                        Check(pixels[i + other] <= 2 && pixels[i + 1] <= 2, "subtitle RGB channels must not be swapped");
                    }
                    Check(lit > 10, "subtitle fixture rendered visible glyphs (legacy=" + legacy + ", RGB=" + rgb.ToString("X6") + ")");
                }
            Console.WriteLine("PASS CGMK 1.14.2 UI/GPU: quick add, add dialog, inspector toggle/undo and legacy/extended RGB subtitle pixels");
        }
        finally
        {
            Current = oldSession;
            editor = oldEditor;
            workflow = "";
            SetClipSelection(null);
            inspectorScroll = 0;
            layoutRevision = -1;
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
