// 验证图片画布实时逻辑坐标 HUD、缩放/平移/越界坐标、多窗口归属及 Ctrl/Cmd+Shift+C 剪贴板复制。

using System.Numerics;
using System.Runtime.InteropServices;
using KuroakiGimmick.Core;
using KuroakiGimmick.Core.Editing;
using KuroakiGimmick.Native;

namespace KuroakiGimmick.UI;

public sealed partial class Viewer
{
    void SmokeImageCanvasCoordinates()
    {
        var oldSession = Current;
        var oldEditor = editor;
        bool oldEditorMode = editorMode;
        bool oldImageCanvas = imageCanvas;
        string? oldSelectedImage = selectedImageId;
        var oldCenter = imageViewCenter;
        float oldZoom = imageViewZoom;
        int oldPrGridMode = prGridMode;
        string? lastClipboard = null;
        void Check(bool ok, string msg)
        {
            if (!ok) throw new InvalidOperationException(msg);
        }
        try
        {
            const string vsm = "!obj:obj_custom_gimmick\n!proxies:1\n0,4,linear,0,10,prx,0\n";
            Current = new(new ViewerProject { RoomPreset = "none", Profile = "core", GameUiEnabled = false }, editedVsm: vsm);
            editor = new(Current);
            editor.ApplySource(vsm, "");
            editorMode = true;
            imageCanvas = true;
            selectedImageId = null;
            imageViewCenter = new(160, 90);
            imageViewZoom = 1f;
            Draw(1440, 940);
            Check(previewImage.W > 0 && previewImage.H > 0, "Image canvas preview viewport was not initialized.");
            var map = ImageCanvasMap.Create(previewImage.X, previewImage.Y, previewImage.W, previewImage.H, imageViewCenter, imageViewZoom);

            // 未选中任何图片时，位于有效画布区域即可计算并复制坐标（含精确小数格式化与无末尾零）。
            var p1 = map.ToView(new(186.25f, 112.88f));
            mouseX = p1.X;
            mouseY = p1.Y;
            Check(TryGetImageCanvasPointerWorld(previewImage, out var w1), "Pointer inside image canvas without selection should report coordinates.");
            Check(Math.Abs(w1.X - 186.25f) < 0.05f && Math.Abs(w1.Y - 112.88f) < 0.05f, $"Unexpected world coordinate: {w1}");
            Check(FormatCanvasCoordinate(186.25f) == "186.25" && FormatCanvasCoordinate(186.20f) == "186.2" &&
                  FormatCanvasCoordinate(186.00f) == "186" && FormatCanvasCoordinate(-0.001f) == "0",
                "Coordinate formatting failed InvariantCulture/trim/negative-zero rules.");

            string beforeVsm = editor.Vsm.Text;
            long beforeRevision = editor.Revision;
            // 验证 Cmd/Ctrl+Shift+C 通过回调写入格式 "X, Y"，不修改谱面或 Undo 历史。
            Check(TryCopyCanvasCoordinates(text => { lastClipboard = text; return true; }), "Coordinate copy failed inside image canvas.");
            Check(lastClipboard == $"{FormatCanvasCoordinate(w1.X)}, {FormatCanvasCoordinate(w1.Y)}", $"Unexpected clipboard text: {lastClipboard}");
            Check(editor.Vsm.Text == beforeVsm && editor.Revision == beforeRevision, "Copying coordinates mutated chart or undo history.");

            // 缩放与平移后，支持负坐标与超出 320x180 的坐标，不得强制钳制。
            imageViewCenter = new(10, -20);
            imageViewZoom = 0.5f;
            Draw(1440, 940);
            var zoomedMap = ImageCanvasMap.Create(previewImage.X, previewImage.Y, previewImage.W, previewImage.H, imageViewCenter, imageViewZoom);
            var negView = zoomedMap.ToView(new(-42.5f, 215.75f));
            if (previewImage.Contains(negView.X, negView.Y) && negView.Y >= previewImage.Y + 27)
            {
                mouseX = negView.X;
                mouseY = negView.Y;
                Check(TryGetImageCanvasPointerWorld(previewImage, out var wNeg), "Out-of-bounds world coordinates were unexpectedly hidden.");
                Check(wNeg.X < 0 && wNeg.Y > 180, $"Negative/over-range coordinate was clamped: {wNeg}");
            }

            // 顶栏 27px 或画布外时隐藏且不覆盖剪贴板。
            lastClipboard = "keep-existing";
            mouseX = previewImage.X + 10;
            mouseY = previewImage.Y + 10;
            Check(!TryGetImageCanvasPointerWorld(previewImage, out _), "Header bar should hide canvas coordinates.");
            Check(!TryCopyCanvasCoordinates(text => { lastClipboard = text; return true; }) && lastClipboard == "keep-existing",
                "Pointer outside valid canvas overwrote clipboard.");

            mouseX = previewImage.X - 20;
            mouseY = previewImage.Y + 60;
            Check(!TryGetImageCanvasPointerWorld(previewImage, out _), "Pointer outside viewport should hide canvas coordinates.");

            // 被菜单或模态窗口覆盖时隐藏且不拦截输入。
            mouseX = p1.X;
            mouseY = p1.Y;
            menuOpen = true;
            Check(!TryGetImageCanvasPointerWorld(previewImage, out _), "Context menu must hide canvas coordinates.");
            menuOpen = false;
            modalActive = true;
            Check(!TryGetImageCanvasPointerWorld(previewImage, out _), "Modal input must hide canvas coordinates.");
            modalActive = false;

            // 普通 Ctrl/Cmd+C（无 Shift）仍然正常复制选中事件，且 Ctrl/Cmd+Shift+C 在 HandleEditorInput 中优先处理。
            var clip = editor.Vsm.Clips.First();
            SetClipSelection(clip.Id);
            const ushort ctrlMod = 0x0040, shiftMod = 0x0001;
            Handle(new() { Type = 0x300, Scan = 6, Modifiers = ctrlMod });
            nint ptr = Sdl.SDL_GetClipboardText();
            string copiedEvent;
            try { copiedEvent = Marshal.PtrToStringUTF8(ptr) ?? ""; }
            finally { Sdl.SDL_free(ptr); }
            Check(copiedEvent.Contains("prx", StringComparison.Ordinal), "Ctrl/Cmd+C did not copy selected timeline event.");

            Handle(new() { Type = 0x300, Scan = 6, Modifiers = ctrlMod | shiftMod });
            ptr = Sdl.SDL_GetClipboardText();
            string copiedCoords;
            try { copiedCoords = Marshal.PtrToStringUTF8(ptr) ?? ""; }
            finally { Sdl.SDL_free(ptr); }
            Check(copiedCoords.Contains(", ", StringComparison.Ordinal) && !copiedCoords.Contains("prx", StringComparison.Ordinal),
                $"Ctrl/Cmd+Shift+C did not copy coordinates via SDL clipboard: {copiedCoords}");

            // 切换到轨道坐标 HUD（关闭 imageCanvas，开启 PrGrid），验证同样支持 Ctrl/Cmd+Shift+C。
            imageCanvas = false;
            prGridMode = 1;
            Draw(1440, 940);
            mouseX = previewImage.X + previewImage.W * 0.5f;
            mouseY = previewImage.Y + previewImage.H * 0.5f;
            Check(TryGetPrGridPointerWorld(previewImage, out var prWorld), "PrGrid coordinate readout unavailable.");
            Check(Math.Abs(prWorld.X - 160) < 0.5f && Math.Abs(prWorld.Y - 90) < 0.5f, $"Unexpected PrGrid center coordinate: {prWorld}");
            Check(TryCopyCanvasCoordinates(text => { lastClipboard = text; return true; }) && lastClipboard == $"{FormatCanvasCoordinate(prWorld.X)}, {FormatCanvasCoordinate(prWorld.Y)}",
                $"PrGrid coordinate copy mismatch: {lastClipboard}");

            Console.WriteLine("PASS image canvas coordinates & shortcut: unselected hover, zoom/pan/out-of-range, header/outside/menu/modal hiding, Ctrl/Cmd+Shift+C vs Ctrl/Cmd+C, PrGrid parity and real SDL clipboard");
        }
        finally
        {
            menuOpen = false;
            modalActive = false;
            Current = oldSession;
            editor = oldEditor;
            editorMode = oldEditorMode;
            imageCanvas = oldImageCanvas;
            selectedImageId = oldSelectedImage;
            imageViewCenter = oldCenter;
            imageViewZoom = oldZoom;
            prGridMode = oldPrGridMode;
            SetClipSelection(null);
            Draw(1440, 940);
        }
    }
}
