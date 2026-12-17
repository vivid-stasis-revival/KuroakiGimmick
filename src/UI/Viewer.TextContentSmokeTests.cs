// 验证字幕编辑中的换行、空白、空提示和撤销重做。

using System.Numerics;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.UI;

public sealed partial class Viewer
{
    void SmokeTextContentIssues(string id)
    {
        if (editor == null) throw new InvalidOperationException("Text content checks need an editor.");
        void Check(bool condition, string why)
        {
            if (!condition) throw new InvalidOperationException(why);
        }
        void Frame()
        {
            renderedRevision = editor.Revision;
            Draw(1440, 940);
        }
        void Click(Vector2 at)
        {
            Handle(new() { Type = 0x401, Button = 1, X = at.X, Y = at.Y });
            Frame();
            Handle(new() { Type = 0x402, Button = 1, X = at.X, Y = at.Y });
            Frame();
        }
        string Content() => editor.EditableTexts().Tracks.Single(t => t.Id == id).At(0);
        preferences.ModalValueEditor = false;
        editor.SetTextCue(id, 0, "  first\nsecond  ");
        SelectText(id);
        inspectorScroll = 0;
        Frame();
        Click(new(editorInspectorRect.X + editorInspectorRect.W * .7f, editorInspectorRect.Y + 140));
        Check(InlineActive && !modalActive && inlineValue == "  first{n}second  ", "Multiline content did not open inline in source notation.");
        Handle(new() { Type = 0x300, Scan = 40 });
        Check(Content() == "  first\nsecond  ", "Unchanged inline content lost whitespace or line breaks.");
        Frame();
        Click(new(editorInspectorRect.X + editorInspectorRect.W * .7f, editorInspectorRect.Y + 140));
        InlineInsert("  pasted\r\nline{n}three  ");
        Handle(new() { Type = 0x300, Scan = 40 });
        Check(Content() == "  pasted\nline\nthree  ", "Inline content lost pasted or escaped newlines.");
        editor.Undo();
        Check(Content() == "  first\nsecond  ", "Inline content edit failed to undo.");
        editor.Redo();
        Check(Content() == "  pasted\nline\nthree  ", "Inline content edit failed to redo.");
        editor.SetTextCue(id, 4, "next");
        editor.SetTextCue(id, 8, "");
        beatStart = 0;
        pixelsPerBeat = 30;
        Frame();
        int row = editTracks.FindIndex(t => t.TextId == id);
        trackScroll = row;
        motion.Snap("timeline-track-scroll", row);
        Frame();
        float CueY() => editorTracksRect.Y + (editTracks.FindIndex(t => t.TextId == id) - trackShownScroll) * 35 + 10;
        Click(new(BeatX(5), CueY()));
        Check(selectedTextId == id && textAnimation == null && textAt == 4, "Content interval did not select its starting cue.");
        Check(Math.Abs(transport.Position - Current.Timeline.Bpm.Time(4)) < 1e-6, "Content cue click did not seek.");
        Click(new(BeatX(9), CueY()));
        Check(textAt == 8, "Empty content interval was not selectable.");
        // 滚过字幕切换点后，仍须显示在视口左侧开始且当前生效的提示。
        beatStart = 5;
        Frame();
        Click(new(BeatX(6), CueY()));
        Check(textAt == 4, "Timeline lost the active content interval when its start was offscreen.");
        Console.WriteLine("PASS #48 UI: inline newlines, pasted content, whitespace, undo/redo, content switches, empty cues and clipped intervals");

        // 已经分离的工程：从一条无主属性的右键菜单修复整组，不能只移动时间轴行。
        editor.Change("Orphan caption fixture", () =>
        {
            editor.Vsm.Add(new(Guid.NewGuid(), 2, 2, "linear", "90", "110", "textY_old_id", -1));
            editor.Vsm.Add(new(Guid.NewGuid(), 4, 2, "linear", "1", "2", "textscale_old_id", -1));
            editor.Vsm.Add(new(Guid.NewGuid(), 6, 2, "linear", "1", "0", "textalp_old_id", -1));
        });
        string before = editor.Vsm.Text;
        Frame();
        menuTrack = editTracks.Single(t => t.Property == "textY_old_id");
        var bind = BuildClipMenu().Single(item => item.Label == L.Get("BIND TEXT ANIMATIONS…"));
        CloseClipMenu();
        bind.Run();
        Check(modalActive && modalValue == id, "Missing text binding confirmation");
        AcceptValue();
        Frame();
        Check(!modalActive && !editor.Vsm.Text.Contains("_old_id") &&
            new[] { "textY", "textscale", "textalp" }.All(kind => editTracks.Any(t =>
                t.Property == kind + "_" + id && TrackRoot(t) == "T:" + id)), "Text animations did not join the target group");
        Check(textSampler!.Get("textY", id, 3) == 100 && textSampler.Get("textscale", id, 5) == 1.5 &&
            textSampler.Get("textalp", id, 7) == .5, "Bound animations did not affect the caption");
        editor.Undo();
        Check(editor.Vsm.Text == before, "Rebinding was not one undo");
        editor.Undo();
        expandedTextTracks.Remove(id);
        layoutRevision = -1;
        Frame();
        Console.WriteLine("PASS text UI: bind orphan animations, grouped tracks, sampling and undo");
    }
}
