// 通过 GPU 像素检查 fish 变形在不同呈现分辨率下的边缘。

using KuroakiGimmick.Core;

namespace KuroakiGimmick.UI;

public sealed partial class Viewer
{
    // 以玩法源像素为索引的测试必须显式请求同尺寸目标，不能沿用上次窗口的像素宽度。
    byte[] ReadUnfilteredSource(Session session, double time, bool notes = true)
    {
        int previous = Renderer.PresentationWidth;
        try
        {
            Renderer.PresentationWidth = session.Project.RenderWidth;
            Renderer.Render(session, time, notes, effects: false);
            if (Renderer.Final.Texture.Width != session.Project.RenderWidth)
                throw new InvalidOperationException("Unexpected source pixel grid.");
            return Canvas.Read(Renderer.Final);
        }
        finally { Renderer.PresentationWidth = previous; }
    }

    // 关闭 FX 不会关闭 Draw GUI。检查源像素是否原样最近邻放大，而不是要求最终画布缩小。
    void CheckUnfilteredPresentation(Session session, int sourceWidth, int width)
    {
        Renderer.Render(session, 1, notes: false, effects: false);
        if (Renderer.Final.Texture.Width != width || width % sourceWidth != 0)
            throw new InvalidOperationException("Unexpected unfiltered presentation grid.");
        var pixels = Canvas.Read(Renderer.Final);
        var source = ReadUnfilteredSource(session, 1, notes: false);
        int scale = width / sourceWidth;
        for (int y = 0; y < width * 9 / 16; y++)
            for (int x = 0; x < width; x++)
            {
                int from = (y / scale * sourceWidth + x / scale) * 4;
                if (!pixels.AsSpan((y * width + x) * 4, 4).SequenceEqual(source.AsSpan(from, 4)))
                    throw new InvalidOperationException($"Unfiltered pixel changed: {sourceWidth} → {width}, ({x}, {y}).");
            }
    }

    void SmokeFish()
    {
        int previousWidth = Renderer.PresentationWidth;
        try
        {
            foreach (bool proxy in new[] { false, true })
                foreach (int sourceWidth in new[] { 320, 640 })
                {
                    string vsm = "!obj:obj_custom_gimmick\n!proxies:1\n"
                        + "0,0,linear,1,1,fish,-1\n"
                        + (proxy ? "0,0,linear,1,1,pra,0\n" : "");
                    var session = new Session(new ViewerProject
                    {
                        RoomPreset = "none",
                        Profile = "core",
                        GameUiEnabled = false,
                        RenderWidth = sourceWidth
                    }, editedVsm: vsm);
                    foreach (int width in new[] { 1280, 1920 })
                    {
                        Renderer.PresentationWidth = width;
                        Renderer.Render(session, 1, notes: false);
                        if (Renderer.Final.Texture.Width != width || session.Project.RenderWidth != sourceWidth)
                            throw new InvalidOperationException("Fish must use presentation resolution without changing source resolution.");
                        byte[] pixels = Canvas.Read(Renderer.Final);
                        int scale = width / sourceWidth, height = width * 9 / 16, differences = 0;
                        // 低分辨率变形后放大会让每块源像素区域内部完全相同；平滑变形的轨道边缘应按输出像素精度跨过这些区域。
                        for (int y = height / 8; y < height * 7 / 8; y++)
                            for (int x = width / 4; x < width * 3 / 4; x++)
                            {
                                int i = (y * width + x) * 4;
                                int origin = ((y / scale * scale) * width + x / scale * scale) * 4;
                                if (Math.Abs(pixels[i] - pixels[origin]) > 20) differences++;
                            }
                        if (differences < 100)
                            throw new InvalidOperationException($"Fish is still pixelated: source={sourceWidth}, output={width}, proxy={proxy}.");
                        CheckUnfilteredPresentation(session, sourceWidth, width);
                    }
                }
        }
        finally
        {
            Renderer.PresentationWidth = previousWidth;
        }
        Console.WriteLine("PASS #50 GPU fish: 320/640 sources, 1280/1920 output, subpixel curved edges, proxy/no proxy, effects on/off");
    }

    void SmokeHDistort()
    {
        int previousWidth = Renderer.PresentationWidth;
        try
        {
            foreach (int sourceWidth in new[] { 320, 640 })
            {
                const string vsm = "!obj:obj_custom_gimmick\n"
                    + "0,0,linear,0.15,0.15,hdistort,-1\n";
                var session = new Session(new ViewerProject
                {
                    RoomPreset = "none", Profile = "core", GameUiEnabled = false,
                    RenderWidth = sourceWidth
                }, editedVsm: vsm);
                foreach (int width in new[] { 1280, 1920 })
                {
                    Renderer.PresentationWidth = width;
                    byte[]? previousPixels = null;
                    foreach (double seconds in new[] { 1.0, 1.125 })
                    {
                        Renderer.Render(session, seconds, notes: false);
                        if (Renderer.Final.Texture.Width != width || session.Project.RenderWidth != sourceWidth)
                            throw new InvalidOperationException("hdistort must rasterize at presentation resolution without resizing its source.");
                        byte[] pixels = Canvas.Read(Renderer.Final);
                        if (previousPixels != null && pixels.AsSpan().SequenceEqual(previousPixels))
                            throw new InvalidOperationException("The hdistort frame did not change at the second song time.");
                        previousPixels = pixels;
                    }
                    CheckUnfilteredPresentation(session, sourceWidth, width);
                }
            }
        }
        finally
        {
            Renderer.PresentationWidth = previousWidth;
        }
        Console.WriteLine("PASS GPU hdistort destination: 320/640 sources, 1280/1920 output, two song times");
    }

    void SmokeUhnoise()
    {
        int previousWidth = Renderer.PresentationWidth;
        try
        {
            const string vsmNoise = "!obj:obj_custom_gimmick\n"
                + "0,10,linear,0.25,0.25,uhnoise,-1\n";
            const string vsmCombined = "!obj:obj_custom_gimmick\n"
                + "0,10,linear,0.25,0.25,uhnoise,-1\n"
                + "0,10,linear,0.2,0.2,abx,-1\n";
            var noiseSession = new Session(new ViewerProject
            {
                RoomPreset = "none", Profile = "core", GameUiEnabled = false,
                RenderWidth = 320
            }, editedVsm: vsmNoise);
            var combinedSession = new Session(new ViewerProject
            {
                RoomPreset = "none", Profile = "core", GameUiEnabled = false,
                RenderWidth = 320
            }, editedVsm: vsmCombined);
            Renderer.PresentationWidth = 320;
            Renderer.Render(noiseSession, 1.25, notes: false, effects: false);
            byte[] baseline = Canvas.Read(Renderer.Final);
            Renderer.Render(noiseSession, 1.25, notes: false, effects: true);
            byte[] t1 = Canvas.Read(Renderer.Final);
            Renderer.Render(noiseSession, 2.50, notes: false, effects: true);
            byte[] t2 = Canvas.Read(Renderer.Final);
            if (t1.AsSpan().SequenceEqual(baseline))
                throw new InvalidOperationException("uhnoise did not modify the rendered frame.");
            if (t1.AsSpan().SequenceEqual(t2))
                throw new InvalidOperationException("uhnoise frame did not change across song times.");
            int rowJumps = 0;
            const int width = 320, height = 180;
            for (int y = 1; y < height; y++)
            {
                int diff = 0;
                for (int x = 0; x < width; x++)
                {
                    int cur = (y * width + x) * 4;
                    int prev = ((y - 1) * width + x) * 4;
                    diff += Math.Abs(t1[cur] - t1[prev]) + Math.Abs(t1[cur + 1] - t1[prev + 1]) + Math.Abs(t1[cur + 2] - t1[prev + 2]);
                }
                if (diff > width * 20) rowJumps++;
            }
            if (rowJumps < 2)
                throw new InvalidOperationException($"uhnoise produced smooth waves instead of discrete horizontal glitch bands (rowJumps={rowJumps}).");
            Renderer.Render(combinedSession, 1.25, notes: false, effects: true);
            byte[] combined = Canvas.Read(Renderer.Final);
            int redEdges = 0;
            for (int i = 0; i < combined.Length; i += 4)
                if (combined[i] > 60 && combined[i + 1] < 20 && combined[i + 2] < 20) redEdges++;
            if (redEdges < 20)
                throw new InvalidOperationException($"uhnoise + abx did not produce red chromatic edges (redEdges={redEdges}).");
        }
        finally
        {
            Renderer.PresentationWidth = previousWidth;
        }
        Console.WriteLine("PASS GPU uhnoise: discrete horizontal glitch bands, time animation, effects toggle and abx red edges");

        SmokeAngelstarBarrelAndAstellionOverlay();
    }

    void SmokeAngelstarBarrelAndAstellionOverlay()
    {
        int previousWidth = Renderer.PresentationWidth;
        try
        {
            Renderer.PresentationWidth = 1280;
            const string angelstarVsm = "!obj:obj_angelstar_gimmick\n"
                + "0,10,linear,1,1,uialpha,-1\n"
                + "0,10,linear,0,0,fx_edge,-1\n"
                + "0,10,linear,0,0,fx_underwater,-1\n"
                + "0,10,linear,0.4,0.4,barrel,-1\n"
                + "0,10,linear,0.2,0.2,abx,-1\n";
            var angelstar = new Session(new ViewerProject
            {
                RoomPreset = "none", Profile = "core", GameUiEnabled = false,
                RenderWidth = 320
            }, editedVsm: angelstarVsm);
            Renderer.Render(angelstar, 1.0, notes: false, effects: true);
            if (Renderer.Final.Texture.Width != 1280)
                throw new InvalidOperationException($"Angelstar barrel/abx must render at presentation resolution (got {Renderer.Final.Texture.Width}).");

            const string astellionVsm = "!obj:obj_astellion_gimmick\n"
                + "0,20,linear,1,1,bgalph,-1\n"
                + "0,20,linear,1,1,uialpha,-1\n";
            var astellion = new Session(new ViewerProject
            {
                RoomPreset = "none", Profile = "core", GameUiEnabled = false,
                RenderWidth = 320
            }, editedVsm: astellionVsm);
            Renderer.PresentationWidth = 320;
            Renderer.Render(astellion, 0.5, notes: true, effects: false);
            byte[] f0 = Canvas.Read(Renderer.Final);
            foreach (double t in new[] { 1.5, 2.5, 3.5, 4.5 })
            {
                Renderer.Render(astellion, t, notes: true, effects: false);
                byte[] ft = Canvas.Read(Renderer.Final);
                if (!ft.AsSpan().SequenceEqual(f0))
                    throw new InvalidOperationException($"Astellion holdoverlay flashed/changed frame at t={t}s.");
            }
        }
        finally
        {
            Renderer.PresentationWidth = previousWidth;
        }
        Console.WriteLine("PASS GPU Angelstar presentation resolution & Astellion holdoverlay stability");

        SmokeFxRedCurcolor();
    }

    void SmokeFxRedCurcolor()
    {
        int previousWidth = Renderer.PresentationWidth;
        try
        {
            Renderer.PresentationWidth = 320;
            // 原版 GameMaker 对 FX_red 传入 0..255 范围的 color_get_red/green/blue，使纯白音符也会随 curcolor 染色。
            const string blueVsm = "!obj:obj_custom_gimmick\n"
                + "0,10,linear,1,1,fx_red,-1\n"
                + "0,10,linear,170,170,curcolor,-1\n";
            var blueSession = new Session(new ViewerProject
            {
                RoomPreset = "none", Profile = "core", GameUiEnabled = false,
                RenderWidth = 320
            }, editedVsm: blueVsm);
            Renderer.Render(blueSession, 1.0, notes: true, effects: true);
            byte[] bluePixels = Canvas.Read(Renderer.Final);
            int blueNotePixels = 0, whitePixels = 0;
            for (int y = 138; y <= 148; y++)
                for (int x = 115; x <= 205; x++)
                {
                    int i = (y * 320 + x) * 4;
                    byte r = bluePixels[i], g = bluePixels[i + 1], b = bluePixels[i + 2];
                    if (b > 200 && r < 40 && g < 40) blueNotePixels++;
                    if (r > 220 && g > 220 && b > 220) whitePixels++;
                }
            if (blueNotePixels < 10 || whitePixels > 0)
                throw new InvalidOperationException($"fx_red (blue) did not tint white judgment/note elements (blue={blueNotePixels}, white={whitePixels}).");
        }
        finally
        {
            Renderer.PresentationWidth = previousWidth;
        }
        Console.WriteLine("PASS GPU fx_red curcolor: 0..255 tint tints white note/rail elements");
    }
}
