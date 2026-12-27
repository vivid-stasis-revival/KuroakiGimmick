using Attachment = KenomaGMK.Graphics.Scene.RenderPipeline.Attachment;
// 管理房间滤镜、背景和后处理链所用的 shader 与中间目标。

using KuroakiGimmick.Core;
using KenomaGMK.Runtime.Effects;

namespace KuroakiGimmick.Graphics;

/// <summary>
/// 常规协议和房间滤镜的组合管线。双缓冲 ping-pong 防止同时读写同一离屏纹理，缺失参数不能用另一个滤镜伪装替代。
/// </summary>
public sealed class CustomEffects : IDisposable
{
    internal const string PosterizeFragmentSource = KenomaGMK.Graphics.Scene.BuiltinMaterial.PosterizeFragmentSource;

    // GameMaker 的 bm_max 按 (src_alpha, inv_src_colour) 执行 ADD 混合。
    // https://manual.gamemaker.io/monthly/en/GameMaker_Language/GML_Reference/Drawing/GPU_Control/gpu_set_blendmode.htm
    internal const string CombineFragmentSource = KenomaGMK.Graphics.Scene.BuiltinMaterial.CombineFragmentSource;
    internal const string OptimizedGlowFragmentSource = KenomaGMK.Graphics.Scene.BuiltinMaterial.OptimizedGlowFragmentSource;

    readonly Canvas canvas;
    /// <summary>房间与公共 FX 用到的全部 shader，构造时一次性按 BuiltinMaterial 映射加载，运行期不重建。</summary>
    readonly Dictionary<string, Shader> shaders = new(StringComparer.Ordinal);
    internal static string MainFragmentSource()
    {
        using var stream = typeof(CustomEffects).Assembly.GetManifestResourceStream("KuroakiGimmick.Cgmk115.frag");
        if (stream == null) return Shader.AdaptGml(File.ReadAllText(Path.Combine(Paths.Assets, "Shaders", "custom.frag")));
        using var reader = new StreamReader(stream);
        return Shader.AdaptGml(reader.ReadToEnd());
    }
    readonly KenomaGMK.SDL3.FrameTargets<Target> attachments;
    readonly bool ownsAttachments;
    readonly Texture noise, waterNoise, blurNoise;
    readonly List<KenomaGMK.Graphics.Scene.NativeShaderPass> scratchPasses = [];
    // Borrowed only for repeat + nearest. Never expose the synthetic fallback as an atlas.
    internal (string Path, Texture Image)? SharedNoisePage { get; }
    Target distorted => attachments[Attachment.UnderwaterInput];
    Target fxA => attachments[Attachment.PassA];
    Target fxB => attachments[Attachment.PassB];
    Target bgA => attachments[Attachment.BackgroundA];
    Target bgB => attachments[Attachment.BackgroundB];
    readonly Dictionary<string, Texture> roomTextures = [];
    GameFxProfile? loadedProfile;

    // Two distinct objects in 6222; sharing either their ping-pong targets or their
    // last sample time would bleed the note layer back into the jacket.
    sealed class GlowHistory : IDisposable
    {
        readonly Target?[] levels = new Target?[5];
        double previous = double.NaN;
        public bool Accumulate { get; private set; }
        public bool Reuse { get; private set; }
        public Target Surface(int level) => levels[level]!;
        public void Reset() => previous = double.NaN;

        public void Begin(Canvas canvas, int width, int height, double seconds)
        {
            if (levels[0] is not { } first || first.Texture.Width != width || first.Texture.Height != height)
            {
                canvas.Flush();
                Dispose();
                try
                {
                    for (int i=0; i<levels.Length; i++) levels[i] = new Target(canvas.Gpu,width,height);
                }
                catch { Dispose(); throw; }
            }
            double dt = seconds - previous;
            Reuse = Math.Abs(dt) < 1e-8;
            Accumulate = !Reuse && dt > 0 && dt <= .25;
            previous = seconds;
        }

        public void Dispose()
        {
            Reset();
            for (int i=0; i<levels.Length; i++)
            {
                levels[i]?.Dispose();
                levels[i]=null;
            }
        }
    }

    readonly GlowHistory backgroundGlow = new(), foregroundGlow = new();
    internal double? RoomPlayback { get; set; }
    internal bool Inspecting { get; set; }
    internal void ResetGlow()
    {
        backgroundGlow.Reset();
        foregroundGlow.Reset();
    }
    double Clock(Session session, double time) => session.RoomFxSeconds(time, RoomPlayback);
    double HistoryClock(Session session, double time) => RoomPlayback ?? session.RoomPlaybackAt(time);


    /// <summary>为画布初始化演出 shader 及中间渲染目标。</summary>
    /// <param name="canvas">提交绘制命令的画布。</param>
    public CustomEffects(Canvas canvas) : this(canvas,null) {}
    internal CustomEffects(Canvas canvas,KenomaGMK.SDL3.FrameTargets<Target>? shared)
    {
        this.canvas = canvas;
        var gpu = canvas.Gpu;
        ownsAttachments=shared==null;
        attachments=shared??new((slot,w,h)=>new(gpu,w,h,linear:KenomaGMK.Graphics.Scene.RenderPipeline.LinearSampling(slot)),t=>t.Dispose(),_=>canvas.Flush());
        foreach (var (material, fileName) in KenomaGMK.Graphics.Scene.BuiltinMaterial.ShaderFiles)
            shaders[material] = new(gpu, Canvas.VertexSource, material == CustomMaterial.Shader
                ? MainFragmentSource() : Shader.AdaptGml(File.ReadAllText(Path.Combine(Paths.Assets, "Shaders", fileName))));
        shaders[KenomaGMK.Graphics.Scene.BuiltinMaterial.Combine] = new(gpu, Canvas.VertexSource, CombineFragmentSource);
        shaders[KenomaGMK.Graphics.Scene.BuiltinMaterial.OptimizedGlow] = new(gpu, Canvas.VertexSource, OptimizedGlowFragmentSource);
        shaders[KenomaGMK.Graphics.Scene.BuiltinMaterial.Posterize] = new(gpu, Canvas.VertexSource, PosterizeFragmentSource);
        string noisePath = Path.Combine(Paths.Assets, CustomMaterial.NoisePage);
        if (File.Exists(noisePath))
        {
            noisePath = ResourcePaths.ContainedFile(Paths.Assets, CustomMaterial.NoisePage);
            noise = Texture.Load(gpu, noisePath, repeat: true);
            SharedNoisePage = (noisePath, noise);
        }
        else
        {
            // 无原始图集时，自制谱保持确定性的伪随机噪声。
            byte[] pixels = new byte[256 * 256 * 4];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = i % 4 == 3 ? (byte)255 : (byte)(Timeline.Hash((uint)i + 371) * 255);
            noise = new(gpu, 256, 256, pixels, repeat: true);
        }
        waterNoise = Texture.Load(gpu, Path.Combine(Paths.Assets, "GameFX", "_filter_underwater_noise_sprite.png"), repeat: true, linear: true);
        blurNoise = Texture.Load(gpu, Path.Combine(Paths.Assets, "GameFX", "_filter_large_blur_noise.png"), repeat: true, linear: true);

    }

    /// <summary>绑定附加 sampler。单元 0 留给 gm_BaseTexture，附加纹理一律从 1 开始。</summary>
    void Bind(Texture texture, int unit)
    {
        canvas.Gpu.BindTexture(unit, texture);
    }

    /// <summary>提交当前批次并切换 application 网格；中间附件在下次使用时按所属网格取用。</summary>
    /// <param name="width">目标宽度。</param>
    /// <param name="height">目标高度。</param>
    public void Resize(int width, int height)
    {
        canvas.Flush();
        attachments.SetApplication(new(width,height));
    }

    /// <summary>profile 身份变化才释放房间纹理；释放前必须 Flush，避免队列中的批次引用已销毁的纹理。</summary>
    void Prepare(Session session)
    {
        if (ReferenceEquals(loadedProfile, session.Fx))
        {
            return;
        }
        canvas.Flush();
        foreach (var texture in roomTextures.Values)
        {
            texture.Dispose();
        }
        roomTextures.Clear();
        backgroundGlow.Dispose();
        foregroundGlow.Dispose();
        loadedProfile = session.Fx;
    }

    /// <summary>房间滤镜的噪声纹理按路径缓存，一律 repeat + linear —— 滤镜按 UV 平铺采样，改成钳制会在边缘出现拉伸。</summary>
    Texture Noise(GameFxProfile.Layer layer)
    {
        string path = layer.TexturePath!;
        if (!roomTextures.TryGetValue(path, out var texture))
        {
            roomTextures[path] = texture = Texture.Load(canvas.Gpu, path, repeat: true, linear: true);
        }
        return texture;
    }

    Texture ResolveSampler(GameFxProfile? fx, string id, bool repeat, bool linear)
    {
        if (id == CustomMaterial.NoiseSprite) return noise;
        if (id == "_filter_underwater_noise_sprite" && repeat && linear) return waterNoise;
        if (id == "_filter_large_blur_noise" && repeat && linear) return blurNoise;
        if (fx != null)
        {
            foreach (var layer in fx.Layers)
            {
                if (layer.TexturePath == null) continue;
                foreach (var param in layer.Parameters.Values)
                    if (param.ValueKind == System.Text.Json.JsonValueKind.String && param.GetString() == id)
                        return Noise(layer);
            }
        }
        string path = ResourcePaths.ContainedFile(Path.Combine(Paths.Assets, "GameFX"), id + ".png");
        string cacheKey = $"{path}|{repeat}|{linear}";
        if (!roomTextures.TryGetValue(cacheKey, out var texture))
            roomTextures[cacheKey] = texture = Texture.Load(canvas.Gpu, path, repeat: repeat, linear: linear);
        return texture;
    }

    /// <summary>将指定原版效果层应用到场景目标。</summary>
    /// <param name="output">接收绘制结果的目标。</param>
    /// <param name="input">作为输入画面的纹理。</param>
    /// <param name="layer">要应用的房间效果层。</param>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void RenderNativeLayer(Target output, Texture input, GameFxProfile.Layer layer, Session session, double time)
    {
        Prepare(session);
        RunLayer(output, input, layer, session, time);
    }
    /// <summary>
    /// 把一个房间图层跑成一遍 pass：_filter_* 名字决定 shader，同时补齐 GameMaker 的 gm_p* 配套 uniform。
    /// 未知的 filter 直接抛错，不用别的滤镜顶替。
    /// </summary>
    void RunLayer(Target output, Texture input, GameFxProfile.Layer layer, Session session, double time)
    {
        double M(string n) => session.Timeline.Get(n, time);
        bool custom = session.Chart.ObjectName == "obj_custom_gimmick";
        var pass = RoomEffectEvaluator.BuildLayerPass(layer, Clock(session,time), custom, session.NonBaseFxEnabled,
            session.NativeGimmick.UseNativeColorControls, session.NativeGimmick.Data?.UseRecolorTint == true, M);
        Texture? tex = layer.TexturePath == null ? null : Noise(layer);
        DrawMaterial(output, input, pass, tex, session.Fx);
    }

    void DrawMaterial(Target output, Texture input, KenomaGMK.Graphics.Scene.NativeShaderPass material,
        Texture? texture = null, GameFxProfile? fx = null, bool preserveAlpha = false,
        GlowHistory? history = null, double clock = 0)
    {
        var grid = new KenomaGMK.Graphics.Scene.RenderPipeline.Extent(output.Texture.Width, output.Texture.Height);
        if (Inspecting || material.Shader != KenomaGMK.Graphics.Scene.BuiltinMaterial.OptimizedGlow ||
            !material.Uniforms.TryGetValue("g_GlowQuality", out var quality) || quality is not [5]) history = null;
        history?.Begin(canvas,grid.Width,grid.Height,clock);
        KenomaGMK.Graphics.Scene.RenderPipeline.ExecuteMaterial(material, input, output,
            slot => attachments.ForPass(slot, grid), static t => t.Texture, static image => new(image.Width, image.Height),
            (target, source, pass, auxiliaryName, auxiliary) =>
            {
                if (!shaders.TryGetValue(pass.Shader, out var shader))
                    throw new InvalidDataException("Unknown Kenoma material: " + pass.Shader);
                bool premultiplied = pass.Uniforms.TryGetValue("gm_pPreMultiplyAlpha", out var pm) && pm.Length != 0 && pm[0] != 0;
                var inputs = shader.ResolveMaterial(pass, source,
                    (id, repeat, linear) => texture ?? ResolveSampler(fx, id, repeat, linear),
                    auxiliaryName, auxiliary);
                double seconds = pass.Uniforms.TryGetValue("gm_pTime", out var t) && t.Length != 0 ? t[0]
                    : pass.Uniforms.TryGetValue("time", out var ct) && ct.Length != 0 ? ct[0] : 0;
                // Room FX replace the current surface; alpha is an input to the next glow pass.
                bool loadPrevious = history?.Accumulate == true && pass.Shader == KenomaGMK.Graphics.Scene.BuiltinMaterial.OptimizedGlow;
                canvas.Pass(target, source, shader, program => program.BindMaterial(pass, inputs, source, seconds, premultiplied),
                    preserveAlpha, accumulate: loadPrevious, runnerDiagonal: pass.Shader is
                        KenomaGMK.Graphics.Scene.BuiltinMaterial.CustomMain or KenomaGMK.Graphics.Scene.BuiltinMaterial.LargeBlur or "_filter_underwater_shader");
            }, (target, source) => canvas.Pass(target, source, canvas.Basic, preserveAlpha: preserveAlpha),
            history == null ? null : history.Surface, history?.Reuse == true);
    }

    /// <summary>渲染配置中的背景与效果层。</summary>
    /// <param name="scene">要绘制到的场景目标。</param>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void RenderBackground(Target scene, Session session, double time, RoomEffectEvaluator.BackgroundStage stage)
    {
        Prepare(session);
        double M(string n) => session.Timeline.Get(n, time);
        bool custom = session.Chart.ObjectName == "obj_custom_gimmick";
        RoomEffectEvaluator.EvaluateBackgroundPasses(session.Fx, Clock(session,time), custom, session.NonBaseFxEnabled,
            session.NativeGimmick.UseNativeColorControls, session.NativeGimmick.Data?.UseRecolorTint == true,
            distortBgEnabled: true, M, scratchPasses, stage);
        Texture input = scene.Texture;
        for (int i = 0; i < scratchPasses.Count; i++)
        {
            var target = input == bgA.Texture ? bgB : bgA;
            DrawMaterial(target, input, scratchPasses[i], fx: session.Fx, preserveAlpha: custom);
            input = target.Texture;
        }
        if (input != scene.Texture)
        {
            canvas.Pass(scene, input, canvas.Basic, preserveAlpha: custom);
        }
    }

    // 原版 io_gamemaker_gm_effect_glow 的 layer_end：每遍采样上一遍的模糊结果，
    // 半径逐遍取反号，再以 bm_max（src_alpha + inv_src_colour 的 ADD）合成回底图。
    // 两组 ping-pong 对支撑原版可配置的质量档（而不是一次绑定 5 张近似纹理）。
    // 我们的场景是不透明的，所以用 g_GlowAlpha 画自己的副本不会改变底图。
    internal void RunGlow(Target output, Texture input, GameFxProfile.Layer layer, double intensity)
    {
        DrawMaterial(output, input, KenomaGMK.Graphics.Scene.BuiltinMaterial.Glow(intensity,
            layer.Number("g_GlowRadius"), (int)layer.Number("g_GlowQuality"), layer.Number("g_GlowGamma")));
    }

    // 背景类效果插在 profile 声明的深度处，位于棋盘格、游玩轨道、音符和 HUD 之前。
    /// <summary>绘制位于玩法区域后面的背景内容。</summary>
    /// <param name="scene">要绘制到的场景目标。</param>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    /// <param name="name">背景名称。</param>
    public void RenderBackdrop(Target scene, Session session, double time, string name)
    {
        Prepare(session);
        double M(string n) => session.Timeline.Get(n, time);
        bool custom = session.Chart.ObjectName == "obj_custom_gimmick";
        Texture input = scene.Texture;
        foreach (var layer in session.Fx.Layers.Where(l => l.Name == name))
        {
            bool keep = layer.Name == "glow" && session.UsesBackdropHistory;
            var pass = RoomEffectEvaluator.EvaluateBackdropPass(layer, Clock(session,time), custom, session.NonBaseFxEnabled,
                session.NativeGimmick.UseNativeColorControls, session.NativeGimmick.Data?.UseRecolorTint == true,
                jacketGlow: session.Project.GameplayGlow, M, keepGlowHistory: keep);
            if (pass == null) continue;
            // 背景链同样 ping-pong：输出取当前输入之外的那一块，绝不能读写同一张纹理。
            var target = input == bgA.Texture ? bgB : bgA;
            Texture? tex = layer.TexturePath == null ? null : Noise(layer);
            DrawMaterial(target, input, pass, tex, session.Fx, preserveAlpha: custom,
                history: keep ? backgroundGlow : null, clock: HistoryClock(session,time));
            input = target.Texture;
        }
        if (input != scene.Texture)
        {
            canvas.Pass(scene, input, canvas.Basic, preserveAlpha: custom);
        }
    }

    /// <summary>A declared but inactive room layer suppresses the fallback. Active native
    /// room quantization stays at room depth; custom terminal quantization is a frame graph step.</summary>
    internal readonly record struct RoomPlan(
        CommonPostOrder.PosterizePass Placement,
        KenomaGMK.Graphics.Scene.NativeShaderPass[] Passes,
        KenomaGMK.Graphics.Scene.NativeShaderPass? TerminalPass)
    {
        internal bool Terminal => TerminalPass != null;
    }

    internal RoomPlan PlanRoom(Session session, double time)
    {
        double M(string name) => session.Timeline.Get(name, time);
        bool custom = session.Chart.ObjectName == "obj_custom_gimmick";
        var passes = new List<KenomaGMK.Graphics.Scene.NativeShaderPass>();
        var placement = RoomEffectEvaluator.PlanForegroundRoom(
            session.Fx,
            Clock(session,time),
            custom,
            session.NonBaseFxEnabled,
            session.NativeGimmick.UseNativeColorControls,
            session.NativeGimmick.Data?.UseRecolorTint == true,
            useCommonPostProcessing: true,
            M,
            passes,
            out var terminal, keepGlowHistory: session.UsesForegroundHistory);
        return new(placement, passes.ToArray(), terminal);
    }

    internal Texture RenderRoom(Texture input, Session session, double time, RoomPlan plan)
    {
        Prepare(session);
        var passes = plan.Passes;
        if (passes == null || passes.Length == 0) return input;
        for (int i = 0; i < passes.Length; i++)
        {
            var pass = passes[i];
            var target = i == 0 && pass.Shader == "_filter_underwater_shader"
                && pass.Uniforms.TryGetValue("gm_pPreMultiplyAlpha", out var pm) && pm.Length != 0 && pm[0] != 0
                ? distorted
                : (input == fxA.Texture ? fxB : fxA);
            DrawMaterial(target, input, pass, fx: session.Fx, preserveAlpha: session.Timeline.IsCustomGimmick,
                history: session.UsesForegroundHistory ? foregroundGlow : null, clock: HistoryClock(session,time));
            input = target.Texture;
        }
        return input;
    }

    // RenderRoom may leave its result in any of the ping-pong targets. Draw End
    // must write to that very image without resizing it to the presentation grid.
    internal Target RoomTarget(Texture image, Target scene) =>
        image == scene.Texture ? scene : image == fxA.Texture ? fxA : image == fxB.Texture ? fxB :
        image == distorted.Texture ? distorted : throw new InvalidOperationException("Unknown room output.");

    internal Target Intermediate(Texture size) => attachments.ForPass(Attachment.PreQuantize, new(size.Width, size.Height));

    internal void Quantize(Target target, Texture input, Session session, double time, RoomPlan plan)
    {
        var pass = plan.TerminalPass ?? KenomaGMK.Graphics.Scene.BuiltinMaterial.Quantize(session.Timeline.Get("fx_posterize", time));
        DrawMaterial(target, input, pass, fx: session.Fx);
    }

    Target? pixelized;
    GameFxProfile? crtUnavailable;
    // The stopmotion bundle already contains all seven 6222 OLDTV programs and their sprites.
    static string CrtRoot => Path.Combine(Paths.Assets, "Gimmicks", "obj_stopmotion_gimmick");
    Texture CrtSampler(string id, bool repeat, bool linear)
    {
        string path = ResourcePaths.ContainedFile(CrtRoot, Path.Combine("sprites", id, "0000.png"));
        if (!roomTextures.TryGetValue(path, out var tex))
        {
            HostAssets.ImageBudget().Check(path);
            roomTextures.Add(path, tex = Texture.Load(canvas.Gpu, path, repeat: repeat, linear: linear));
        }
        return tex;
    }

    internal void RunMain(Target output, Texture input, Session session, double time)
    {
        double M(string name) => session.Timeline.Get(name, time);
        var pass = RoomEffectEvaluator.ToShaderPass(FrameBinding.EvaluateCustomMain(time, M));
        bool crt = session.NonBaseFxEnabled && M("fx_crt") >= 1 && !ReferenceEquals(crtUnavailable, session.Fx);
        var grid = new KenomaGMK.Graphics.Scene.RenderPipeline.Extent(output.Texture.Width, output.Texture.Height);
        var capture = crt ? attachments.ForPass(Attachment.FilterA, grid) : output;
        if (session.Timeline.PixelizedCustomShader)
        {
            pixelized ??= new Target(canvas.Gpu, 320, 180);
            DrawMaterial(pixelized, input, pass, noise, session.Fx);
            canvas.Pass(capture, pixelized.Texture, canvas.Basic);
        }
        else DrawMaterial(capture, input, pass, noise, session.Fx);
        if (!crt) return;

        try
        {
            RunCrt(output, capture, time, M, attachments.ForPass(Attachment.FilterB, grid));
        }
        catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
        {
            crtUnavailable = session.Fx;
            session.Chart.Diagnostics.Add(new("fx_crt", 0, "CRT needs the full OLDTV assets: " + ex.Message, true));
            // A later stage may have already overwritten the first ping-pong buffer.
            if (session.Timeline.PixelizedCustomShader) canvas.Pass(output, pixelized!.Texture, canvas.Basic);
            else DrawMaterial(output, input, pass, noise, session.Fx);
        }
    }

    void RunCrt(Target output, Target capture, double time, Func<string,double> mod, Target other)
    {
        foreach (var stage in CustomMaterial.CrtPasses(output.Texture.Width, output.Texture.Height, mod))
        {
            if (!shaders.TryGetValue(stage.Shader, out var shader))
            {
                string path = ResourcePaths.ContainedFile(CrtRoot, Path.Combine("shaders", stage.Shader + ".frag"));
                shaders.Add(stage.Shader, shader = new(canvas.Gpu, Canvas.VertexSource, Shader.AdaptGml(File.ReadAllText(path))));
            }
            var source = capture.Texture;
            var inputs = shader.ResolveMaterial(stage, source, CrtSampler);
            canvas.Pass(other, source, shader, program => program.BindMaterial(stage, inputs, source, time));
            (capture, other) = (other, capture);
        }
        canvas.Pass(output, capture.Texture, canvas.Basic);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var shader in shaders.Values) shader.Dispose();
        shaders.Clear();
        pixelized?.Dispose();
        backgroundGlow.Dispose();
        foregroundGlow.Dispose();
        if (ownsAttachments) attachments.Dispose();
        foreach (var t in roomTextures.Values)
        {
            t.Dispose();
        }
        noise.Dispose();
        waterNoise.Dispose();
        blurNoise.Dispose();
    }
}
