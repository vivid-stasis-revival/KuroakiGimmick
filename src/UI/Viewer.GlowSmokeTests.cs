using FramePipeline=KenomaGMK.Graphics.Scene.RenderPipeline;
// 通过 GPU 像素检查辉光累积、强度和迭代次数。

using KuroakiGimmick.Core;
using KuroakiGimmick.Graphics;

namespace KuroakiGimmick.UI;

public sealed partial class Viewer
{
    void DrawRoomProbe(CustomEffects fx,Target output,Texture source,Session session,Action<Target,Texture>? draw)
    {
        var plan=fx.PlanRoom(session,0);
        Span<FramePipeline.FrameStep> storage=stackalloc FramePipeline.FrameStep[FramePipeline.MaxFrameSteps];
        var frame=new FramePipeline.FrameComposition{RoomFilters=true,ObjectShader=true,Quantize=plan.Terminal};
        foreach(var step in FramePipeline.CompileFrame(frame,storage))
            switch(step.Pass)
            {
                case FramePipeline.FramePass.RoomFilters: source=fx.RenderRoom(source,session,0,plan);break;
                case FramePipeline.FramePass.ObjectShader:
                    var target=step.Grid==FramePipeline.WriteGrid.OutputScratch?fx.Intermediate(output.Texture):output;
                    if(draw==null)fx.RunMain(target,source,session,0);else draw(target,source);
                    source=target.Texture;break;
                case FramePipeline.FramePass.Quantize:fx.Quantize(output,source,session,0,plan);break;
            }
    }

    void SmokeGlow()
    {
        using var fx = new CustomEffects(Canvas);
        using var source = new Target(Canvas.Gpu, 320, 180);
        using var output = new Target(Canvas.Gpu, 320, 180);
        var layer = new GameFxProfile.Layer();
        void Parameter(string name, double value) => layer.Parameters[name] = AppJson.SerializeToElement(value);
        Parameter("g_GlowRadius", 141);
        Parameter("g_GlowGamma", 0);
        // 常量图像经过圆盘卷积核保持不变，从而隔离原版 bm_max 混合；五次低强度 pass 应累积而非只取最大值。
        foreach (int width in new[] { 320, 640 })
        {
            int height = width * 9 / 16;
            fx.Resize(width, height);
            source.Resize(width, height);
            output.Resize(width, height);
            foreach (int quality in new[] { 1, 5 })
                foreach (double intensity in new[] { 0, .5, 1 })
                {
                    Parameter("g_GlowQuality", quality);
                    Canvas.Begin(source, width, height, width, height, Color.Hex(0x204080));
                    fx.RunGlow(output, source.Texture, layer, intensity);
                    byte[] actual = Canvas.Read(output);
                    int[] channels = [32, 64, 128];
                    for (int c = 0; c < 3; c++)
                    {
                        double expected = channels[c] / 255.0;
                        double src = expected * Math.Floor(intensity * 255) / 255;
                        for (int pass = 0; pass < quality; pass++)
                            expected = Math.Round((src + expected * (1 - src)) * 255) / 255;
                        for (int i = c; i < actual.Length; i += 4)
                            if (Math.Abs(actual[i] - expected * 255) > 2)
                                throw new InvalidOperationException($"Glow bm_max mismatch: width={width}, quality={quality}, intensity={intensity}, channel={c}, expected={expected * 255}, actual={actual[i]}");
                    }
                }
        }
        // 原版半径以 surface 像素计。亮块的物理尺寸相同时，两种分辨率下的局部光晕应相同。
        Parameter("g_GlowQuality", 1);
        Parameter("g_GlowRadius", 12);
        byte[]? reference = null;
        foreach (int width in new[] { 320, 640 })
        {
            int height = width * 9 / 16;
            fx.Resize(width, height);
            source.Resize(width, height);
            output.Resize(width, height);
            Canvas.Begin(source, width, height, width, height, Color.Hex(0));
            Canvas.Fill(new(width / 2 - 4, height / 2 - 4, 8, 8), Color.White);
            fx.RunGlow(output, source.Texture, layer, 1);
            byte[] pixels = Canvas.Read(output);
            var patch = new byte[48 * 48];
            for (int y = 0; y < 48; y++)
                for (int x = 0; x < 48; x++)
                    patch[y * 48 + x] = pixels[((height / 2 - 24 + y) * width + width / 2 - 24 + x) * 4];

            if (patch[24 * 48 + 29] == 0 || patch[24 * 48 + 47] != 0)
                throw new InvalidOperationException("Glow must reach the neighboring background and leave distant black pixels black.");
            if (reference != null && !patch.SequenceEqual(reference))
                throw new InvalidOperationException("Glow radius changed in surface pixels when the render width doubled.");
            reference = patch;
        }
        SmokePosterizeOrder(fx, source, output, layer);
        Console.WriteLine("PASS #49 GPU glow: bm_max accumulation, intensity, local halo and surface-pixel radius at 320/640 widths");
    }

    // Compare the terminal pixels with an independently quantized readback of the
    // same frame without posterize. A soft halo (outside the bright rectangle)
    // distinguishes Glow -> Posterize from Posterize -> Glow.
    void SmokePosterizeOrder(CustomEffects fx, Target source, Target output, GameFxProfile.Layer glowLayer)
    {
        glowLayer.Name = "FX_glow";
        glowLayer.Filter = "_effect_glow";
        glowLayer.Depth = -1700;
        GameFxProfile.Layer poster = new() { Name = "FX_posterize", Filter = "_filter_posterise", Depth = -2100 };
        foreach (int width in new[] { 320, 640 })
        {
            int height = width * 9 / 16;
            fx.Resize(width, height);
            source.Resize(width, height);
            output.Resize(width, height);
            Canvas.Begin(source, width, height, width, height, Color.Hex(0x112237));
            Canvas.Fill(new(width / 2 - 8, height / 2 - 8, 16, 16), Color.Hex(0xffe080));
            Canvas.Flush();
            foreach (bool profile in new[] { true, false })
            foreach (bool callback in new[] { false, true })
            {
                byte[] Frame(bool glowOn, bool posterOn, bool disabledLayer = false)
                {
                    var project = new ViewerProject { Profile = "core", RoomPreset = "none", GameUiEnabled = false };
                    var session = new Session(project, editedVsm: "!obj:obj_custom_gimmick\n" +
                        $"0,0,linear,0,{(glowOn ? 1 : 0)},fx_glow,-1\n0,0,linear,0,{(posterOn ? 1 : 0)},fx_posterize_vis,-1\n" +
                        "0,0,linear,5,5,fx_posterize,-1\n0,0,linear,0.4,0.4,gray,-1\n");
                    session.Fx.Layers.Clear();
                    session.Fx.Layers.Add(glowLayer);
                    if (profile)
                    {
                        poster.Enabled = !disabledLayer;
                        session.Fx.Layers.Add(poster);
                    }
                    void Final(Target target, Texture input)
                    {
                        Canvas.Pass(target, input, Canvas.Basic);
                        Canvas.Begin(target, width, height, width, height);
                        Canvas.Fill(new(0, 0, 8, 8), Color.Hex(0x345678));
                        Canvas.Flush();
                    }
                    DrawRoomProbe(fx, output, source.Texture, session, callback ? Final : null);
                    return Canvas.Read(output);
                }
                var off = Frame(false, false);
                var glow = Frame(true, false);
                var only = Frame(false, true);
                var both = Frame(true, true);
                if (profile && !Frame(true, true, disabledLayer: true).SequenceEqual(glow))
                    throw new InvalidOperationException("Disabled profile posterize incorrectly activated fallback.");
                if (profile)
                {
                    // A Draw_74 overlay must not be quantized by a room layer.
                    if (callback && both[0] != 0x34 || only.SequenceEqual(off) || both.SequenceEqual(glow))
                        throw new InvalidOperationException("CGMK room posterize was skipped or ran after Draw_74.");
                    continue;
                }
                int haloSteps = 0;
                for (int i = 0; i < off.Length; i++)
                {
                    if (i % 4 == 3) continue;
                    // Five equally spaced levels (plus white): one step is exactly 51 bytes.
                    int Q(int c) => 51 * ((c + (profile ? 25 : 0)) / 51);
                    if (only[i] != Q(off[i]) || both[i] != Q(glow[i]))
                        throw new InvalidOperationException($"Posterize mismatch: width={width} profile={profile} callback={callback} byte={i}: {only[i]}/{Q(off[i])}, {both[i]}/{Q(glow[i])}");
                    int x = i / 4 % width, y = i / 4 / width;
                    if ((x < width / 2 - 8 || x >= width / 2 + 8 || y < height / 2 - 8 || y >= height / 2 + 8)
                        && both[i] != only[i]) haloSteps++;
                }
                if (haloSteps == 0) throw new InvalidOperationException("Fixture produced no visible quantized halo outside the emitter.");
            }
        }
        // Both CGMK 1.15 and shipped objects sample an already
        // posterised application_surface in Draw_74. Use the real room profile
        // (including ExtendNova's en_* bindings), isolating its two layers.
        foreach (string room in new[] { "angelstar", "scarletdeath", "extendnova" })
        {
            string mod = room == "extendnova" ? "en_posterize" : "fx_posterize";
            var session = new Session(new ViewerProject { Profile = "core", RoomPreset = room, GameUiEnabled = false,
                Gimmick = Path.Combine(Paths.Assets, "RoomFX", "probe.vsm") },
                editedVsm: $"!obj:obj_{room}_gimmick\n0,0,linear,1,1,fx_glow,-1\n0,0,linear,1,1,{mod}_vis,-1\n0,0,linear,5,5,{mod},-1\n");
            session.Fx.Layers.RemoveAll(l => l.Name is not ("FX_glow" or "FX_posterize"));
            if (!session.Fx.Layers.Select(l => l.Name).SequenceEqual(new[] { "FX_glow", "FX_posterize" }))
                throw new InvalidOperationException(room + ": unexpected room depth order");
            DrawRoomProbe(fx, output, source.Texture, session, (dest, image) =>
            {
                Canvas.Pass(dest, image, Canvas.Basic);
                var pixels = Canvas.Read(dest);
                for (int i = 0; i < pixels.Length; i++)
                    if (i % 4 != 3 && pixels[i] % 51 != 0)
                        throw new InvalidOperationException(room + ": Draw_74 received an unquantized application surface");
                Canvas.Begin(dest, 640, 360, 640, 360);
                Canvas.Fill(new(0, 0, 8, 8), Color.Hex(0x345678));
                Canvas.Flush();
            });
            if (Canvas.Read(output)[0] != 0x34)
                throw new InvalidOperationException(room + ": object post colour was incorrectly quantized again");
        }
        Console.WriteLine("PASS 6222 GPU room order: Glow -> room Posterize -> object post, three native profiles");
        Console.WriteLine("PASS GPU posterize: room before Draw_74, terminal fallback, main/callback and disabled layer at 320/640");
    }
}
