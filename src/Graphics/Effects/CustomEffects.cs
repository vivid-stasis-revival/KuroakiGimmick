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

    readonly Canvas canvas;
    /// <summary>房间与公共 FX 用到的全部 shader，构造时一次性加载，运行期不重建。</summary>
    readonly Shader main, glow, combine, water, posterize, roomPosterize, heat, largeBlur, colourise, hue, colourBalance, contrast, film, edge, nativeTwirl, nativeZoom;
    readonly KenomaGMK.SDL3.FrameTargets<Target> attachments;
    readonly bool ownsAttachments;
    readonly Texture noise, waterNoise, blurNoise;
    // Borrowed only for repeat + nearest. Never expose the synthetic fallback as an atlas.
    internal (string Path, Texture Image)? SharedNoisePage { get; }
    Target distorted => attachments[Attachment.UnderwaterInput];
    Target fxA => attachments[Attachment.PassA];
    Target fxB => attachments[Attachment.PassB];
    Target bgA => attachments[Attachment.BackgroundA];
    Target bgB => attachments[Attachment.BackgroundB];
    readonly Dictionary<string, Texture> roomTextures = [];
    GameFxProfile? loadedProfile;
    /// <summary>为画布初始化演出 shader 及中间渲染目标。</summary>
    /// <param name="canvas">提交绘制命令的画布。</param>
    public CustomEffects(Canvas canvas) : this(canvas,null) {}
    internal CustomEffects(Canvas canvas,KenomaGMK.SDL3.FrameTargets<Target>? shared)
    {
        this.canvas = canvas;
        var gpu = canvas.Gpu;
        ownsAttachments=shared==null;
        attachments=shared??new((slot,w,h)=>new(gpu,w,h,linear:KenomaGMK.Graphics.Scene.RenderPipeline.LinearSampling(slot)),t=>t.Dispose(),_=>canvas.Flush());
        Shader Load(string name) => new(gpu, Canvas.VertexSource, Shader.AdaptGml(File.ReadAllText(Path.Combine(Paths.Assets, "Shaders", name))));
        main = Load("custom.frag");
        film = Load("old-film.frag");
        edge = Load("edge.frag");
        glow = Load("disk-glow.frag");
        water = Load("water.frag");
        heat = Load("heathaze.frag");
        largeBlur = Load("large-blur.frag");
        colourise = Load("colourise.frag");
        hue = Load("hue.frag");
        colourBalance = Load("colour-balance.frag");
        contrast = Load("contrast.frag");
        roomPosterize = Load("room-posterize.frag");
        combine = new(gpu, Canvas.VertexSource,
            CombineFragmentSource);
        posterize = new(gpu, Canvas.VertexSource,
            PosterizeFragmentSource);
        nativeTwirl = Load("native-twirl.frag");
        nativeZoom = Load("native-zoom.frag");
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
        blurNoise = Texture.Load(gpu, Path.Combine(Paths.Assets, "GameFX", "_filter_large_blur_noise.png"), repeat: true);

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
        var material=RoomEffectEvaluator.EvaluateLayer(layer,time,custom,session.NonBaseFxEnabled,
            session.NativeGimmick.UseNativeColorControls,session.NativeGimmick.Data?.UseRecolorTint==true,M);
        Texture? tex=layer.TexturePath==null?null:Noise(layer);
        DrawMaterial(output,input,new(material.Shader,material.Uniforms,material.Samplers,material.Samplers.Keys.ToArray(),[]),tex);
    }

    void DrawMaterial(Target output,Texture input,KenomaGMK.Graphics.Scene.NativeShaderPass material,Texture? texture=null)
    {
        var grid=new KenomaGMK.Graphics.Scene.RenderPipeline.Extent(output.Texture.Width,output.Texture.Height);
        KenomaGMK.Graphics.Scene.RenderPipeline.ExecuteMaterial(material,input,output,
            slot=>attachments.ForPass(slot,grid),static t=>t.Texture,static image=>new(image.Width,image.Height),
            (target,source,pass,auxiliaryName,auxiliary)=>
            {
                Shader shader = pass.Shader switch
                {
                    "_filter_old_film_shader" => film,
                    "_filter_edgedetect_shader" => edge,
                    "_filter_heathaze_shader" => heat,
                    "_filter_underwater_shader" => water,
                    "_filter_colourise_shader" => colourise,
                    "_filter_hue_shader" => hue,
                    "_filter_colour_balance_shader" => colourBalance,
                    "_filter_contrast_shader" => contrast,
                    "_filter_posterise_shader" => roomPosterize,
                    "_filter_twirl_distort_shader" => nativeTwirl,
                    "_filter_zoom_blur_shader" => nativeZoom,
                    KenomaGMK.Graphics.Scene.BuiltinMaterial.DiskBlur=>glow,
                    KenomaGMK.Graphics.Scene.BuiltinMaterial.Combine=>combine,
                    _ => throw new InvalidDataException("Unknown source FX filter")
                };
                var inputs=shader.ResolveMaterial(pass,source,(id,_,_)=>texture ?? throw new InvalidDataException("Missing room sampler: "+id),
                    auxiliaryName,auxiliary);
                canvas.Pass(target,source,shader,program=>program.BindMaterial(pass,inputs,source,
                    pass.Uniforms.TryGetValue("gm_pTime",out var t)&&t.Length!=0?t[0]:0));
            },(target,source)=>canvas.Pass(target,source,canvas.Basic));
    }

    /// <summary>渲染配置中的背景与效果层。</summary>
    /// <param name="scene">要绘制到的场景目标。</param>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void RenderBackground(Target scene, Session session, double time)
    {
        Prepare(session);
        var t = session.Timeline;
        Texture input = scene.Texture;
        var layer = session.Fx.Find("LBG");
        if (layer is { Enabled: true, Visible: true } && t.Get("BG_ditortAmount", time) != 0 && t.Get("BG_ditortScale", time) > 0)
        {
            RunLayer(bgA, input, layer, session, time);
            input = bgA.Texture;
        }
        double radius = t.Get("BG_blurRadius", time);
        if (radius != 0)
        {
            Bind(blurNoise, 1);
            canvas.Pass(bgB, input, largeBlur, s =>
            {
                s.Int("g_NoiseTexture", 1);
                s.Vec2("g_NoiseTextureDimensions", blurNoise.Width, blurNoise.Height);
                s.Vec2("gm_pSurfaceDimensions", 320, 180);
                s.Float("g_Radius", radius);
            });
            input = bgB.Texture;
        }
        if (input != scene.Texture)
        {
            canvas.Pass(scene, input, canvas.Basic);
        }
    }

    // 原版 io_gamemaker_gm_effect_glow 的 layer_end：每遍采样上一遍的模糊结果，
    // 半径逐遍取反号，再以 bm_max（src_alpha + inv_src_colour 的 ADD）合成回底图。
    // 两组 ping-pong 对支撑原版可配置的质量档（而不是一次绑定 5 张近似纹理）。
    // 我们的场景是不透明的，所以用 g_GlowAlpha 画自己的副本不会改变底图。
    internal void RunGlow(Target output, Texture input, GameFxProfile.Layer layer, double intensity)
    {
        DrawMaterial(output,input,KenomaGMK.Graphics.Scene.BuiltinMaterial.Glow(intensity,
            layer.Number("g_GlowRadius"),(int)layer.Number("g_GlowQuality"),layer.Number("g_GlowGamma")));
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
        Texture input = scene.Texture;
        foreach (var layer in session.Fx.Layers.Where(l => l.Name == name))
        {
            bool visible = layer.VisibilityMod != null && session.Chart.ObjectName != "obj_custom_gimmick"
                ? RoomFxState.Enabled(session.Timeline.Get(layer.VisibilityMod, time)) : layer.Visible;
            if (!visible || !layer.Enabled)
            {
                continue;
            }
            // 背景链同样 ping-pong：输出取当前输入之外的那一块，绝不能读写同一张纹理。
            var target = input == bgA.Texture ? bgB : bgA;
            if (layer.Filter == "_effect_glow")
            {
                RunGlow(target, input, layer, session.Timeline.Get("fx_particleglow", time));
            }
            else
            {
                RunLayer(target, input, layer, session, time);
            }
            input = target.Texture;
        }
        if (input != scene.Texture)
        {
            canvas.Pass(scene, input, canvas.Basic);
        }
    }

    /// <summary>A declared but inactive room layer suppresses the fallback. Active native
    /// room quantization stays at room depth; custom terminal quantization is a frame graph step.</summary>
    internal readonly record struct RoomPlan(GameFxProfile.Layer? Poster,CommonPostOrder.PosterizePass Placement)
    {
        internal bool Terminal => Placement is CommonPostOrder.PosterizePass.AfterShaderRoom or CommonPostOrder.PosterizePass.AfterShaderFallback;
    }

    internal RoomPlan PlanRoom(Session session,double time)
    {
        var poster=session.Fx.Find(CommonPostOrder.PosterizeLayer);
        double M(string name)=>session.Timeline.Get(name,time);
        bool custom=session.Chart.ObjectName=="obj_custom_gimmick";
        return new(poster,CommonPostOrder.ResolvePosterize(custom,poster==null?null:poster.Depth<0&&
            RoomFxState.IsForegroundActive(poster,custom,session.NonBaseFxEnabled,session.NativeGimmick.UseNativeColorControls,M),
            poster==null?M("fx_posterize_vis"):0));
    }

    internal Texture RenderRoom(Texture input,Session session,double time,RoomPlan plan)
    {
        Prepare(session);
        double M(string name)=>session.Timeline.Get(name,time);
        if (session.Fx.Find("FX_underwater") == null && Math.Abs(M("fx_underwater")) > .02)
        {
            Bind(waterNoise, 1);
            canvas.Pass(distorted, input, water, s =>
            {
                s.Int("g_DistortTexture", 1);
                s.Vec2("gm_pSurfaceDimensions", 320, 180);
                s.Vec2("gm_pSurfaceTexelSize", 1.0 / 320, 1.0 / 180);
                // 这遍独立的 underwater 是唯一取 1 的地方：它直接吃预乘的场景纹理。
                s.Float("gm_pPreMultiplyAlpha", 1);
                s.Vec2("gm_pCamOffset", 0, 0);
                s.Float("gm_pTime", time);
                s.Vec2("g_DistortTextureTexelSize", 1.0 / waterNoise.Width, 1.0 / waterNoise.Height);
                s.Vec2("g_Distort1Scale", 20, 20);
                s.Vec2("g_Distort2Scale", 100, 100);
                s.Float("g_Distort1Speed", time * .036 % 1);
                s.Float("g_Distort2Speed", time * .011 % 1);
                s.Float("g_Distort1Amount", M("fx_underwater"));
                s.Float("g_Distort2Amount", M("fx_underwater"));
                s.Float("g_ChromaSpreadAmount", 0);
                s.Float("g_CamOffsetScale", 1);
                s.Vec4("g_GlintCol", new(0, 0, 0));
                s.Vec4("g_TintCol", Color.White);
                s.Vec4("g_AddCol", new(0, 0, 0));
            });
            input = distorted.Texture;
        }
        var roomPoster = plan.Poster;
        bool custom = session.Chart.ObjectName == "obj_custom_gimmick";
        bool Active(GameFxProfile.Layer l) => RoomFxState.IsForegroundActive(l, custom,
            session.NonBaseFxEnabled, session.NativeGimmick.UseNativeColorControls, M);
        var placement=plan.Placement;
        // ping-pong 的核心：输出永远取当前输入之外的那一块。Canvas.Pass 不允许一遍里同时读写同一张纹理，
        // 把 fxA/fxB 并成一个目标就会踩这条禁令。
        Target Next() => input == fxA.Texture ? fxB : fxA;
        bool tintDrawn = false;
        // 染色插在深度 < -2400 的图层之前；整条链没有图层触发时，结尾再强制补一次，保证只画一遍。
        void Tint()
        {
            tintDrawn = true;
            if (!session.NonBaseFxEnabled || M("fx_colorise_intensity") == 0)
            {
                return;
            }
            var target = Next();
            canvas.Pass(target, input, colourise, s =>
            {
                s.Float("gm_pPreMultiplyAlpha", 0);
                s.Float("g_Intensity", M("fx_colorise_intensity"));
                s.Vec4("g_TintCol", Color.Hex((uint)Math.Clamp(M("fx_colorise_col_rgb"), 0, 16777215)).Alpha(M("fx_colorise_col_alpha")));
            });
            input = target.Texture;
        }
        foreach (var layer in session.Fx.Layers)
        {
            if (!layer.Enabled || layer.Depth >= 0)
            {
                continue;
            }
            if (!tintDrawn && layer.Depth < -2400)
            {
                Tint();
            }
            if (layer == roomPoster ? placement != CommonPostOrder.PosterizePass.AtRoomDepth : !Active(layer))
            {
                continue;
            }
            var target = Next();
            if (layer.Filter == "_effect_glow")
            {
                RunGlow(target, input, layer, layer.ParameterMods.TryGetValue("g_GlowIntensity", out var glowMod)
                    ? M(glowMod) : layer.Name == "FX_glow" ? M("fx_glow") : layer.Number("g_GlowIntensity"));
            }
            else
            {
                RunLayer(target, input, layer, session, time);
            }
            input = target.Texture;
        }
        if (session.NonBaseFxEnabled && (session.Fx.Source == "none" || session.Fx.AutoFallback))
        {
            // 文档里的 FX_red 用的就是同一个 colourise 滤镜。外部房间 profile 会给出它真实的深度；
            // 没有 profile 时保持已报告的顺序。
            if (session.Fx.Find("FX_red") == null && RoomFxState.Enabled(M("fx_red")))
            {
                var target = Next();
                canvas.Pass(target, input, colourise, s =>
                {
                    s.Float("gm_pPreMultiplyAlpha", 0);
                    s.Float("g_Intensity", M("fx_red_intensity"));
                    var c = Color.Hsv((float)M("curcolor") / 255, 1);
                    s.Vec4("g_TintCol", new Color(c.R * 255f, c.G * 255f, c.B * 255f, c.A));
                });
                input = target.Texture;
            }
            if (session.Fx.Find("FX_hue") == null && (M("fx_hue_hue") != 0 || M("fx_hue_saturation") != 1))
            {
                var target = Next();
                canvas.Pass(target, input, hue, s =>
                {
                    s.Float("g_HueShift", M("fx_hue_hue"));
                    s.Float("g_HueSaturation", M("fx_hue_saturation"));
                });
                input = target.Texture;
            }
        }
        if (!tintDrawn)
        {
            Tint();
        }
        return input;
    }

    // RenderRoom may leave its result in any of the ping-pong targets. Draw End
    // must write to that very image without resizing it to the presentation grid.
    internal Target RoomTarget(Texture image, Target scene) =>
        image == scene.Texture ? scene : image == fxA.Texture ? fxA : image == fxB.Texture ? fxB :
        image == distorted.Texture ? distorted : throw new InvalidOperationException("Unknown room output.");

    internal Target Intermediate(Texture size)=>attachments.ForPass(Attachment.PreQuantize,new(size.Width,size.Height));

    internal void Quantize(Target target,Texture input,Session session,double time,RoomPlan plan)
    {
        if(plan.Placement==CommonPostOrder.PosterizePass.AfterShaderRoom)
            RunLayer(target,input,plan.Poster!,session,time);
        else canvas.Pass(target,input,posterize,s=>s.Float("levels",session.Timeline.Get("fx_posterize",time)));
    }

    internal void RunMain(Target output,Texture input,Session session,double time)
    {
        double M(string name)=>session.Timeline.Get(name,time);
        Bind(noise, 1);
        canvas.Pass(output, input, main, s =>
        {
            s.Int(CustomMaterial.NoiseSampler,1);
            CustomMaterial.Evaluate(time,M,s);
        });
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        main.Dispose();
        film.Dispose();
        edge.Dispose();
        glow.Dispose();
        combine.Dispose();
        water.Dispose();
        posterize.Dispose();
        roomPosterize.Dispose();
        heat.Dispose();
        largeBlur.Dispose();
        colourise.Dispose();
        hue.Dispose();
        colourBalance.Dispose();
        contrast.Dispose();
        nativeTwirl.Dispose();
        nativeZoom.Dispose();
        if(ownsAttachments)attachments.Dispose();
        foreach (var t in roomTextures.Values)
        {
            t.Dispose();
        }
        noise.Dispose();
        waterNoise.Dispose();
        blurNoise.Dispose();
    }
}
