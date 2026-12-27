using KuroakiGimmick.Core;
using KuroakiGimmick.Graphics;

namespace KuroakiGimmick.UI;

public sealed partial class Viewer
{
    // Paired with ReVS --compare-render-fixture. Use only a synthetic session: no song assets
    // or user settings in the fixture. Every image is read through the production frame entry.
    internal void WriteRenderFixture(string directory)
    {
        directory=Path.GetFullPath(directory);
        if (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
            throw new IOException("Render fixture destination must be empty.");
        Directory.CreateDirectory(directory);
        int saved=Renderer.PresentationWidth;
        try
        {
            CheckCustomBackground();
            CheckCsmRoom(directory);
            foreach(var (id,seconds,amp,gray) in new[]{("neutral",1d,0d,0d),("distort",1d,.15,0d),("compound",1.125,.15,.6),("hires",1.125,.15,.6),("roomchain",1.125,.15,.6),("quantglow",1.125,.15,.6)})
            {
                string mods=FormattableString.Invariant($"!obj:obj_custom_gimmick\n0,0,linear,{amp},{amp},hdistort,-1\n0,0,linear,{gray},{gray},gray,-1\n");
                if(id is "roomchain" or "quantglow")mods+="0,0,linear,0.5,0.5,fx_glow,-1\n";
                if(id=="quantglow")mods+="0,0,linear,1,1,fx_posterize_vis,-1\n0,0,linear,5,5,fx_posterize,-1\n";
                var session=new Session(new ViewerProject{RenderWidth=id=="hires"?640:320,RoomPreset="none",Profile="core",GameUiEnabled=false},editedVsm:mods);
                if(id is "roomchain" or "quantglow")
                {
                    var layer=new GameFxProfile.Layer{Name="FX_glow",Filter="_effect_glow",Depth=-1700};
                    layer.Parameters["g_GlowRadius"]=AppJson.SerializeToElement(141d);
                    layer.Parameters["g_GlowQuality"]=AppJson.SerializeToElement(5);
                    layer.Parameters["g_GlowIntensity"]=AppJson.SerializeToElement(.5);
                    layer.Parameters["g_GlowGamma"]=AppJson.SerializeToElement(0);
                    session.Fx.Layers.Add(layer);
                }
                Renderer.Render(session,seconds,notes:false,effects:false);
                Canvas.SavePng(Renderer.Final,Path.Combine(directory,id+"-source.png"));
                var values=new MaterialUniforms();
                CustomMaterial.Evaluate(seconds,k=>session.Timeline.Get(k,seconds),values);
                File.WriteAllText(Path.Combine(directory,id+".json"),
                    System.Text.Json.JsonSerializer.Serialize((Dictionary<string,double[]>)values,FixtureJson.Default.DictionaryStringDoubleArray));
                foreach(int width in new[]{640,1280})
                {
                    Renderer.PresentationWidth=width;
                    Renderer.Render(session,seconds,notes:false);
                    Canvas.SavePng(Renderer.Final,Path.Combine(directory,$"{id}-{width}.png"));
                }
            }
            {
                string projMods="!obj:obj_custom_gimmick\n!proxies:1\n0,0,linear,1,1,pra,0\n0,0,linear,14,14,prx,0\n0,0,linear,-9,-9,pry,0\n0,0,linear,25,25,prrz,0\n0,0,linear,0.15,0.15,prsx,0\n0,0,linear,-0.12,-0.12,prsy,0\n0,0,linear,0.003,0.003,prtrX,0\n0,0,linear,0.004,0.004,prtrY,0\n0,0,linear,0.45,0.45,shcl,0\n0,0,linear,0.04,0.04,shfl,0\n";
                var projProject=new ViewerProject{RenderWidth=320,RoomPreset="none",Profile="core",GameUiEnabled=false};
                var projWorld=new Session(projProject,editedVsm:"!obj:obj_custom_gimmick\n");
                var projSession=new Session(projProject.Copy(),editedVsm:projMods);
                Renderer.Render(projWorld,1d,notes:false,effects:false);
                Canvas.SavePng(Renderer.Final,Path.Combine(directory,"proxyproj-source.png"));
                var projValues=new MaterialUniforms();
                CustomMaterial.Evaluate(1d,k=>projSession.Timeline.Get(k,1d),projValues);
                File.WriteAllText(Path.Combine(directory,"proxyproj.json"),
                    System.Text.Json.JsonSerializer.Serialize((Dictionary<string,double[]>)projValues,FixtureJson.Default.DictionaryStringDoubleArray));
                foreach(int width in new[]{640,1280})
                {
                    Renderer.PresentationWidth=width;
                    Renderer.Render(projSession,1d,notes:false);
                    Canvas.SavePng(Renderer.Final,Path.Combine(directory,$"proxyproj-{width}.png"));
                }
            }
            // Stage the unmodified world inputs first so sampling them does not interrupt
            // the subsequent contiguous proxy-history sequence on this renderer.
            var project=new ViewerProject{RenderWidth=320,RoomPreset="none",Profile="core",GameUiEnabled=false};
            var world=new Session(project,editedVsm:"!obj:obj_custom_gimmick\n");
            var trail=new Session(project.Copy(),editedVsm:"!obj:obj_custom_gimmick\n!proxies:1\n0,0,linear,1,1,pra,0\n0,0,linear,12,12,prx,0\n2.025,0,linear,0.5,0.5,hom,-1\n");
            for(int tick=0;tick<3;tick++)
            {
                Renderer.Render(world,1+tick/60.0,notes:false,effects:false);
                Canvas.SavePng(Renderer.Final,Path.Combine(directory,$"history{tick}-source.png"));
            }
            foreach(int width in new[]{640,1280})
            {
                Renderer.PresentationWidth=width;
                for(int tick=0;tick<3;tick++)
                {
                    double seconds=1+tick/60.0;
                    Renderer.Render(trail,seconds,notes:false);
                    var values=new MaterialUniforms();
                    CustomMaterial.Evaluate(seconds,k=>trail.Timeline.Get(k,seconds),values);
                    File.WriteAllText(Path.Combine(directory,$"history{tick}.json"),
                        System.Text.Json.JsonSerializer.Serialize((Dictionary<string,double[]>)values,FixtureJson.Default.DictionaryStringDoubleArray));
                    Canvas.SavePng(Renderer.Final,Path.Combine(directory,$"history{tick}-{width}.png"));
                }
            }
        }
        finally {Renderer.PresentationWidth=saved;}
    }

    // Probe actual KG surface composition, not just the parsed VSP metadata.
    void CheckCsmRoom(string directory)
    {
        // Same 320x180 pattern as the 6222 layer probes at -3750, -3850 and -3950.
        // Isolate the two layers without a jacket, HUD, or extra main-shader resample.
        using var fx = new CustomEffects(Canvas);
        using var source = new Target(Canvas.Gpu, 320, 180);
        fx.Resize(320, 180);
        Canvas.Begin(source,320,180,320,180,Color.Hex(0));
        for (int y=0; y<9; y++)
        for (int x=0; x<16; x++)
        {
            uint rgb = (uint)((x*17 << 16) | (y*31 << 8) | ((x+y)%2==0 ? 73 : 191));
            Canvas.Fill(new(x*20,y*20,20,20), Color.Hex(rgb));
        }
        Canvas.Flush();
        Canvas.SavePng(source,Path.Combine(directory,"kg_source.png"));
        var session = new Session(new ViewerProject { Gimmick = Path.Combine(directory,"ENCORE.vsm"),
            RoomPreset="gameplay",Profile="core",GameUiEnabled=false,RenderWidth=320 },
            editedVsm: "!obj:obj_custom_gimmick\n0,0,linear,120,120,fx_twirl,-1\n" +
                "0,0,linear,5,5,fx_posterize,-1\n0,0,linear,1,1,fx_posterize_vis,-1\n");
        session.Fx.Layers.RemoveAll(l => l.Name is not ("FX_twirl" or "FX_posterize"));
        var plan = fx.PlanRoom(session,1);
        if (plan.Terminal || plan.Passes.Length != 2 || plan.Passes[0].Uniforms["g_ColourLevels"][0]!=5 ||
            plan.Passes[1].Uniforms["g_DistortRadius"][0]!=1 || plan.Passes[1].Uniforms["g_DistortAngle"][0]!=120)
            throw new InvalidOperationException("CSM + CGMK room composition mismatch.");
        var poster = fx.RenderRoom(source.Texture,session,1,plan with { Passes = [plan.Passes[0]] });
        var mid = fx.RoomTarget(poster,source);
        Canvas.SavePng(mid,Path.Combine(directory,"kg_poster.png"));
        var pixels = Canvas.Read(mid);
        var both = fx.RoomTarget(fx.RenderRoom(source.Texture,session,1,plan),source);
        Canvas.SavePng(both,Path.Combine(directory,"kg_twirl.png"));
        if (pixels.SequenceEqual(Canvas.Read(source)) || pixels.SequenceEqual(Canvas.Read(both)))
            throw new InvalidOperationException("CSM room pass was neutral.");
        Console.WriteLine("PASS GPU CSM + CGMK: room posterize 5 -> twirl 120, radius 1");
    }

    void CheckCustomBackground()
    {
        var temp = Directory.CreateTempSubdirectory("kg-cgmk-");
        try
        {
            string chart = Path.Combine(temp.FullName, "ENCORE.vsc");
            File.WriteAllText(chart, "0,3,0,b:120\n500,0,0\n");
            void Pixel(string name, byte[] rgba)
            {
                using var file = File.Create(Path.Combine(temp.FullName, name));
                new StbImageWriteSharp.ImageWriter().WritePng(rgba, 1, 1, StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, file);
            }
            Pixel("jacket.png", [200, 100, 40, 128]);
            Pixel("mask.png", [40, 160, 80, 255]);
            void Probe(string stage, string blend, int r, int g, int b)
            {
                const string mods = "!obj:obj_custom_gimmick\n0,0,linear,0,0,particle_alpha,-1\n" +
                    "0,0,linear,0.5,0.5,ditortedBG_alp,-1\n0,0,linear,160,160,imgx_probe,-1\n" +
                    "0,0,linear,90,90,imgy_probe,-1\n0,0,linear,1,1,imgalp_probe,-1\n";
                string? vsp = stage == "-" ? null :
                    $"#Layer\nm,1,{stage},{blend}\n#Image\nm:\nstatic,probe,mask.png,0,320,180\n";
                var session = new Session(new ViewerProject { Chart = chart, RoomPreset = "none", Profile = "core",
                    GameUiEnabled = false, RenderWidth = 320 }, editedVsm: mods, editedVsp: vsp);
                var pixels = ReadUnfilteredSource(session, 1, false);
                int i = (90 * 320 + 60) * 4;
                if (Math.Abs(pixels[i]-r)>2 || Math.Abs(pixels[i+1]-g)>2 || Math.Abs(pixels[i+2]-b)>2)
                    throw new InvalidOperationException($"CGMK {stage}/{blend}: expected {r},{g},{b}, got {pixels[i]},{pixels[i+1]},{pixels[i+2]}");
            }
            Probe("-", "", 50, 25, 10);
            Probe("mask", "normal", 20, 80, 40);
            Probe("bg", "add", 70, 105, 50);
            Probe("mask", "custom,bm_dest_color,bm_zero", 8, 16, 3);
            Probe("mask", "custom,dest_alpha,zero", 5, 20, 10);
            Probe("mask", "multiply", 8, 16, 3);
            Probe("mask", "inv", 12, 64, 37);
            Probe("bg", "screen", 62, 89, 47);
            Probe("bg", "max", 62, 89, 47);
            Probe("bg", "min", 20, 25, 10);
            Probe("mask", "subtract", 30, 0, 0);
            Probe("", "normal", 40, 160, 80);
            Console.WriteLine("PASS CGMK jacket alpha, VSP mask/bg, layer blends and ordinary image");

            // A sharp vertical edge cannot be blurred by a pass that ran before the jacket.
            using (var file = File.Create(Path.Combine(temp.FullName, "edge.png")))
                new StbImageWriteSharp.ImageWriter().WritePng([0,0,0,255, 255,255,255,255], 2, 1,
                    StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, file);
            int previous = Renderer.PresentationWidth;
            try
            {
                Renderer.PresentationWidth = 320;
                Pixel("white.png", [255,255,255,255]);
                // Keep the image present in the VSP; only the room depth should hide it.
                foreach (var (priority, backing, expected) in new[] { (-2000,0,0), (-900,0,40), (-900,1,255), (-480,1,40) })
                {
                    var depthProbe = new Session(new ViewerProject { Chart=chart, Jacket=Path.Combine(temp.FullName,"white.png"),
                        Profile="core", RoomPreset="gameplay", GameUiEnabled=false, RenderWidth=320 },
                        editedVsm: "!obj:obj_custom_gimmick\n0,0,linear,0,0,particle_alpha,-1\n" +
                            $"0,0,linear,{backing},{backing},ditortedBG_alp,-1\n0,0,linear,1,1,imgalp_probe,-1\n",
                        editedVsp: $"#Layer\nm,{priority}\n#Image\nm:\nstatic,probe,mask.png,0,320,180\n");
                    int red = ReadUnfilteredSource(depthProbe, 1, false)[4*(90*320+60)];
                    if (red != expected)
                        throw new InvalidOperationException($"Background priority {priority}, backing {backing}: expected {expected}, got {red}");
                }
                Console.WriteLine("PASS 6222 opaque Background, VSP and white backing depth order");
                Pixel("alpha-edge.png", [255,255,255,128]);
                var proxyEdge = new Session(new ViewerProject { Chart=chart, Jacket=Path.Combine(temp.FullName,"white.png"), RoomPreset="none",
                    Profile="core", GameUiEnabled=false, RenderWidth=320, Bpm=120 },
                    editedVsm: "!obj:obj_custom_gimmick\n!proxies:1\n0,0,linear,1,1,pra,0\n" +
                        "0,0,linear,0,0,particle_alpha,-1\n0,0,linear,1,1,imgalp_probe,-1\n" +
                        "0,2,linear,60,260,imgx_probe,-1\n0,0,linear,90,90,imgy_probe,-1\n",
                    editedVsp: "#Layer\nfront,1000\n#Image\nfront:\nstatic,probe,alpha-edge.png,0,10,10\n");
                // Half white over black, then application -> aft -> proxy -> application.
                // Both times lie in tick 30; the right edge advances two pixels.
                var edgeA = ReadUnfilteredSource(proxyEdge, .50, false);
                var edgeB = ReadUnfilteredSource(proxyEdge, .51, false);
                int center = (90*320+160)*4;
                if (Math.Abs(edgeA[center]-65)>1 || edgeA[center+20]!=0 || edgeB[center+20]!=edgeA[center])
                    throw new InvalidOperationException($"Proxy alpha/subframe mismatch: {edgeA[center]}, {edgeA[center+20]}, {edgeB[center+20]}");
                Console.WriteLine("PASS 6222 proxy RGBA and same-tick subframe motion");
                foreach (var (alpha, intensity, expected) in new[] { (.5, .5, 176), (.5, 0, 127), (.75, .5, 208), (1d, .5, 255) })
                {
                    var probe = new Session(new ViewerProject { Chart = chart, Jacket = Path.Combine(temp.FullName, "white.png"),
                        Profile = "core", RoomPreset = "gameplay", GameUiEnabled = false, RenderWidth = 320 },
                        editedVsm: "!obj:obj_custom_gimmick\n0,0,linear,0,0,particle_alpha,-1\n" +
                            FormattableString.Invariant($"0,0,linear,{alpha},{alpha},ditortedBG_alp,-1\n0,0,linear,{intensity},{intensity},fx_particleglow,-1\n"));
                    Renderer.Render(probe, 1, notes:false);
                    var actual = Canvas.Read(Renderer.Final)[4 * (90 * 320 + 60)];
                    if (Math.Abs(actual - expected) > 2)
                        throw new InvalidOperationException($"6222 background alpha={alpha}, glow={intensity}: expected {expected}, got {actual}");
                }
                Console.WriteLine("PASS 6222 surface alpha and background glow readback");
                var sync = new Session(new ViewerProject {Chart=chart, Profile="core", RoomPreset="gameplay",
                    TimelineOffsetMs=250, RoomFxSamples=[new(0,.15), new(2,2.25)]},
                    editedVsm: "!obj:obj_custom_gimmick\n0,0,linear,0,0,particle_alpha,-1\n");
                if (Math.Abs(sync.RoomFxSeconds(.75)-1.2)>1e-8 ||
                    Math.Abs(sync.CaptureRenderFactory()().RoomFxSeconds(.75,2)-2.25)>1e-8)
                    throw new InvalidOperationException("Room clock must ignore chart delay and survive export snapshots.");
                // A white → half-alpha cut leaves decaying RGB in five separate buffers.
                // Re-rendering while paused must not advance that decay.
                var trail = new Session(new ViewerProject { Chart = chart, Jacket = Path.Combine(temp.FullName,"white.png"),
                    Profile="core",RoomPreset="gameplay",GameUiEnabled=false,RenderWidth=320,Bpm=120 },
                    editedVsm: "!obj:obj_custom_gimmick\n0,0,linear,0,0,particle_alpha,-1\n" +
                        "0,0,linear,1,1,ditortedBG_alp,-1\n2,0,linear,0.5,0.5,ditortedBG_alp,-1\n");
                int SampleGlow(int tick)
                {
                    Renderer.Render(trail,tick/60d,notes:false);
                    return Canvas.Read(Renderer.Final)[4*(90*320+60)];
                }
                int white = SampleGlow(59), first = SampleGlow(60), paused = SampleGlow(60), next = SampleGlow(61);
                int settled = SampleGlow(73), rewound = SampleGlow(60);
                if (white != 255 || first != paused || first <= next || next <= settled ||
                    Math.Abs(settled-176)>2 || Math.Abs(rewound-first)>1)
                    throw new InvalidOperationException($"Glow history: {white}, {first}, {paused}, {next}, {settled}, {rewound}");
                Console.WriteLine($"PASS five-level glow: white {white}, cut {first}, next {next}, settled {settled}, seek {rewound}");
                // A cold seek past the old twelve-frame cap must reproduce serial playback.
                var fade = new Session(new ViewerProject { Chart=chart, Jacket=Path.Combine(temp.FullName,"white.png"),
                    Profile="core",RoomPreset="gameplay",GameUiEnabled=false,RenderWidth=320,Bpm=60 },
                    editedVsm: "!obj:obj_custom_gimmick\n0,0,linear,0,0,particle_alpha,-1\n" +
                        "0,0,linear,1,1,ditortedBG_alp,-1\n0.5,1,linear,0.2,0.7,ditortedBG_alp,-1\n");
                for (int i=29;i<=70;i++) Renderer.Render(fade,i/60d,notes:false);
                var serial = Canvas.Read(Renderer.Final).ToArray();
                Renderer.Render(fade.CaptureRenderFactory()(),70/60d,notes:false);
                if (!serial.SequenceEqual(Canvas.Read(Renderer.Final)))
                    throw new InvalidOperationException("Cold glow seek diverged during a long fade.");
                Console.WriteLine("PASS room clock trace and exact long fade replay");
                byte[] Edge(bool early, int blur, int haze, int scale = 1)
                {
                    var project = new ViewerProject { Chart = chart, Jacket = Path.Combine(temp.FullName, "edge.png"),
                        Profile = "core", RoomPreset = "gameplay", GameUiEnabled = false, RenderWidth = 320 };
                    File.WriteAllText(Path.Combine(temp.FullName, "cgmk_config.json"),
                        early ? """{"JACKET_GLOW":true}""" : "{}");
                    var session = new Session(project, editedVsm: "!obj:obj_custom_gimmick\n0,0,linear,0,0,particle_alpha,-1\n" +
                        $"0,0,linear,1,1,ditortedBG_alp,-1\n0,0,linear,{scale},{scale},BG_ditortScale,-1\n" +
                        $"0,0,linear,{blur},{blur},BG_blurRadius,-1\n0,0,linear,{haze},{haze},BG_ditortAmount,-1\n");
                    session.Fx.Layers.RemoveAll(layer => layer.Name != "LBG");
                    if (session.Fx.Find("LBG")?.Depth != (early ? 700 : 490))
                        throw new InvalidOperationException("Missing or misplaced LBG.");
                    Renderer.Render(session, 1, notes:false);
                    return Canvas.Read(Renderer.Final);
                }
                var sharp = Edge(false, 0, 0);
                if (!sharp.SequenceEqual(Edge(false, 6, 0)) || sharp.SequenceEqual(Edge(true, 6, 0)) ||
                    sharp.SequenceEqual(Edge(false, 0, 10)))
                    throw new InvalidOperationException("Blur did not stay at 698 or HeatHaze did not follow the jacket.");
                if (!Edge(false,0,10,0).SequenceEqual(Edge(false,0,10,10)))
                    throw new InvalidOperationException("CGMK scalar heat scale unexpectedly changed the sampled UV.");
                Console.WriteLine("PASS CGMK GPU: blur 698 vs jacket 490/700 and LBG heat haze");

                Renderer.PresentationWidth = 640;
                byte[] Post(string settings, params (string Key, double Value)[] values)
                {
                    File.WriteAllText(Path.Combine(temp.FullName, "cgmk_config.json"), settings);
                    var project = new ViewerProject { Chart = chart, Jacket = Path.Combine(temp.FullName, "edge.png"),
                        Profile = "core", RoomPreset = "none", GameUiEnabled = false, RenderWidth = 320 };
                    var mods = "!obj:obj_custom_gimmick\n0,0,linear,0,0,particle_alpha,-1\n0,0,linear,1,1,ditortedBG_alp,-1\n";
                    foreach (var (key, value) in values)
                        mods += FormattableString.Invariant($"0,0,linear,{value},{value},{key},-1\n");
                    var session = new Session(project, editedVsm: mods);
                    Renderer.Render(session, 1, notes:false);
                    return Canvas.Read(Renderer.Final);
                }
                const string pixel = """{"PIXELIZED_CUSTOM_SHADER":true}""";
                var normal = Post("{}");
                var negative = Post("{}", ("fx_inv",1));
                int sample = (60 * 640 + 96) * 4;
                if (normal[sample] > 5 || negative[sample] < 250 || !normal.SequenceEqual(Post("{}", ("posx",1))))
                    throw new InvalidOperationException("CGMK inversion or periodic movement mismatch.");
                var wave = Post("{}", ("cosa",1), ("cosp",2), ("sina",1));
                var low = Post(pixel, ("cosa",1), ("cosp",2), ("sina",1));
                if (wave.SequenceEqual(low)) throw new InvalidOperationException("Missing pixelized custom shader.");
                var tv = Post("{}", ("fx_crt",1));
                if (tv.SequenceEqual(normal) || tv.SequenceEqual(Post("{}", ("fx_crt",1), ("fx_crt_scanline",0))) ||
                    !normal.SequenceEqual(Post("""{"ENABLE_NON_BASE_FX":false}""", ("fx_crt",1))))
                    throw new InvalidOperationException("CRT capture, scanline or configuration gate mismatch.");
                Console.WriteLine("PASS CGMK 1.15 GPU: inversion, wrap, pixelization, OLDTV and configuration gates");
            }
            finally { Renderer.PresentationWidth = previous; }
        }
        finally { temp.Delete(true); }
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string,double[]>),TypeInfoPropertyName="DictionaryStringDoubleArray")]
internal partial class FixtureJson : System.Text.Json.Serialization.JsonSerializerContext { }
