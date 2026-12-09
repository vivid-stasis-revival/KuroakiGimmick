// 管理 SDL GPU 设备、命令提交和窗口呈现使用的资源。

using System.Buffers;
using System.Runtime.InteropServices;
using KuroakiGimmick.Native;
using static KuroakiGimmick.Native.Sdl;

namespace KuroakiGimmick.Graphics;

// 批次一直保留到提交，让全部顶点数据在渲染前用一次 copy pass 统一上传。
// 每次 Draw 都对 uniform、纹理绑定和裁剪做快照。
/// <summary>GPU 设备与 CPU 批次队列。所有调用留在创建设备的线程；Dispose 晚于依附它的纹理和 shader。</summary>
public sealed unsafe partial class GpuDevice : IDisposable
{
    // SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM。它是原生枚举值，不是每像素字节数。
    /// <summary>设备纹理操作使用的 RGBA8 格式常量。</summary>
    public const uint Rgba8 = 4;

    /// <summary>SDL_GPUDevice 原生句柄。</summary>
    public nint Handle { get; private set; }

    /// <summary>SDL 为本设备实际选中的后端驱动名，形如 metal / direct3d12 / vulkan；查询成功前保持 unknown，比较时忽略大小写。</summary>
    public string Driver { get; private set; } = "unknown";

    /// <summary>本设备需要生成的 shader 字节码格式，由驱动决定；不同后端的字节码不可互换。</summary>
    public GpuShaderFormat ShaderFormat { get; private set; } = GpuShaderFormat.Invalid;

    /// <summary>窗口交换链颜色格式；离屏设备使用 RGBA8。</summary>
    public uint SwapchainFormat { get; private set; } = Rgba8;

    /// <summary>当前设备是否使用 Metal 后端。</summary>
    public bool Metal => Driver.Equals("metal", StringComparison.OrdinalIgnoreCase);
    /// <summary>当前设备是否使用 Direct3D 12 后端。</summary>
    public bool Direct3D12 => Driver.Equals("direct3d12", StringComparison.OrdinalIgnoreCase);
    /// <summary>当前设备是否使用 Vulkan 后端。</summary>
    public bool Vulkan => Driver.Equals("vulkan", StringComparison.OrdinalIgnoreCase);

    // 每个设备单独拥有已登记程序的 GPU 句柄，离屏导出与主窗口使用同一份转换缓存。
    private readonly Dictionary<string,(KenomaGMK.SDL3.PackedShader Program,nint Handle)> builtins = [];
    private string PackDirectory => Path.Combine(KuroakiGimmick.Core.Paths.Assets,"KenomaShaders");
    bool shaderStartupComplete;
    internal bool ShaderStartupComplete => shaderStartupComplete;

    private (KenomaGMK.SDL3.PackedShader Program,nint Handle) LoadStage(string key)
    {
        if (builtins.TryGetValue(key,out var existing)) return existing;
        using var stream = File.OpenRead(Path.Combine(PackDirectory,key+".ksp"));
        var pack = KenomaGMK.SDL3.PortableShader.Read(stream);
        var program = pack.Prepare(ShaderCompiler.SharedLibrary,(uint)ShaderFormat);
        ShaderCompiler.SharedLibrary.RecordShaderPreparation(
            ShaderCompiler.SharedLibrary.Options.Mode == KenomaGMK.SDL3.ShaderCompilationMode.OnDemand,
            builtIn: true, unexpected: shaderStartupComplete);
        var result = (program,Shader.Create(this,program,pack.Vertex, builtIn: true));
        builtins.Add(key,result);
        return result;
    }

    internal (KenomaGMK.SDL3.PackedShader Program,nint Handle,bool Owned) Stage(string source,bool vertex, bool builtIn)
    {
        string key = SwitchShaderPack.Key(source,vertex);
        if (builtins.TryGetValue(key,out var existing)) return (existing.Program,existing.Handle,false);
        if (Directory.Exists(PackDirectory) && File.Exists(Path.Combine(PackDirectory,key+".ksp")))
        {
            var loaded=LoadStage(key);
            return (loaded.Program,loaded.Handle,false);
        }
        var program=ShaderCompiler.Compile(source,vertex,ShaderFormat);
        ShaderCompiler.SharedLibrary.RecordShaderPreparation(
            ShaderCompiler.SharedLibrary.Options.Mode == KenomaGMK.SDL3.ShaderCompilationMode.OnDemand,
            builtIn, unexpected: shaderStartupComplete);
        return (program,Shader.Create(this,program,vertex,builtIn),true);
    }

    private void PrepareStages()
    {
        if (ShaderCompiler.SharedLibrary.Options.Mode != KenomaGMK.SDL3.ShaderCompilationMode.Startup || !Directory.Exists(PackDirectory)) return;
        var timer=System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var paths = Directory.GetFiles(PackDirectory,"*.ksp");
            for (int i = 0; i < paths.Length; i++)
            {
                LoadStage(Path.GetFileNameWithoutExtension(paths[i]));
                Console.WriteLine($"[KenomaGMK] Prepared shader {i+1}/{paths.Length}");
            }
        }
        catch { ReleaseStages(); throw; }
        Console.WriteLine($"[KenomaGMK] {Driver}: {builtins.Count} GPU shaders, cache hits={ShaderCompiler.SharedLibrary.Hits} misses={ShaderCompiler.SharedLibrary.Misses}, {timer.Elapsed.TotalMilliseconds:F2} ms");
    }

    nint surfaceVertex;
    internal nint SurfaceVertex=>surfaceVertex!=0?surfaceVertex:surfaceVertex=KenomaGMK.SDL3.FullscreenQuad.CreateStage(
        Handle,ShaderCompiler.SharedLibrary,(uint)ShaderFormat);

    KenomaGMK.SDL3.ProxyShaders? proxyShaders;
    internal KenomaGMK.SDL3.ProxyShaders ProxyShaders => proxyShaders ??= new(Handle, ShaderCompiler.SharedLibrary,
        new KenomaGMK.SDL3.ProxyPipelineDescription(Rgba8, 32));

    private void ReleaseStages()
    {
        foreach (var item in builtins.Values) SDL_ReleaseGPUShader(Handle,item.Handle);
        builtins.Clear();
        proxyShaders?.Dispose();
        proxyShaders = null;
        if(surfaceVertex!=0)SDL_ReleaseGPUShader(Handle,surfaceVertex);
        surfaceVertex=0;
    }

    public void MarkShaderStartupComplete() => shaderStartupComplete = true;

    internal void PrewarmPipeline(Shader shader, params (BlendFactor Source, BlendFactor Destination)[] descriptions)
    {
        shader.Prewarm(descriptions);
    }

    /// <summary>当前设备实际创建的 Shader、管线及缓存诊断。</summary>
    public KenomaGMK.SDL3.ShaderLibrary ShaderDiagnostics => ShaderCompiler.SharedLibrary;

    /// <summary>输出本设备当前的真实 Shader 与管线计数；所有数字来自实际创建路径，不参与渲染逻辑。</summary>
    /// <param name="output">接收诊断行的文本输出；为 null 时使用控制台。</param>
    public void ReportShaderDiagnostics(TextWriter? output = null)
    {
        output ??= Console.Out;
        var d = ShaderCompiler.SharedLibrary;
        output.WriteLine(
            $"[KenomaGMK] shader diagnostics: startup={shaderStartupComplete} builtinStages={builtins.Count} " +
            $"registered={d.RegisteredShaderStages} prepared={d.PreparedShaderStages} keys={d.UniqueShaderStageKeys} " +
            $"gpuShaders={d.GpuShaderCreations} pipelines={d.GraphicsPipelineCreations} pipelineCacheHits={d.PipelineCacheHits} " +
            $"diskHits={d.Hits} memoryHits={d.MemoryHits} conversions={d.BackendConversions} " +
            $"unexpectedPrep={d.UnexpectedBuiltInShaderPreparations} unexpectedShaders={d.UnexpectedBuiltInShaderCreations} " +
            $"unexpectedPipelines={d.UnexpectedBuiltInPipelineCreations}");
    }


    readonly nint window;
    readonly bool hidden;
    internal bool Offscreen => window == 0;
    readonly List<Batch> batches = [];
    const int MaxRecordedFloatCount = 64 * 1024 * 1024 / sizeof(float);
    const int MaxRecordedBatches = 16384;
    readonly Queue<SubmissionFence> presentationFences = new(2);
    readonly List<float> vertices = [];
    readonly Dictionary<int, Texture> textures = [];

    sealed class SubmissionFence(nint handle)
    {
        nint handle = handle;
        public bool Complete(nint device) => handle == 0 || SDL_QueryGPUFence(device, handle);
        public void Release(nint device)
        {
            if (handle != 0)
            {
                SDL_ReleaseGPUFence(device, handle);
                handle = 0;
            }
        }
    }
    sealed class MeshSlot
    {
        public nint Vertex, Upload;
        public uint Capacity;
        public SubmissionFence? Fence;
    }
    readonly MeshSlot[] meshSlots = [new(), new(), new()];
    int meshCursor;
    bool aborted;

    // 批次必须持有提交时不再变化的状态快照；不能保留可继续写入的 uniform 数组引用。
    // 用 value-type batch + ArrayPool 避免 Vulkan 路径每帧制造成百上千个短命数组/对象，
    // 这些分配在老 CPU 上会放大成周期性的 GC 掉帧。
    /// <summary>提交前的绘制快照。uniform 与 sampler 数组都是 ArrayPool 租借，只在 Submit 的 finally 里归还。</summary>
    internal readonly record struct Batch(
        nint Target, int Width, int Height, Color? Clear, Shader? Shader = null,
        byte[]? VertexUniforms = null, int VertexUniformLength = 0,
        byte[]? FragmentUniforms = null, int FragmentUniformLength = 0,
        GPUTextureSamplerBinding[]? Textures = null, int TextureCount = 0,
        IntRect? Clip = null, BlendFactor Source = BlendFactor.SourceAlpha,
        BlendFactor Destination = BlendFactor.InverseSourceAlpha, uint First = 0, uint Count = 0,
        bool Surface = false, bool Proxy = false, bool Projective = false);

    /// <summary>建立下一帧前轮询有界的主窗口 GPU 队列，队列繁忙时仍处理 SDL 事件。</summary>
    /// <returns>当前窗口允许继续构建呈现帧时为 true。</returns>
    public bool PresentationReady()
    {
        while (presentationFences.TryPeek(out var fence) && fence.Complete(Handle))
        {
            presentationFences.Dequeue();
            fence.Release(Handle);
        }
        return presentationFences.Count < 2;
    }

    /// <summary>导出工作线程持有的独立 GPU 上下文，不创建窗口或交换链，所有调用留在所属渲染线程上。</summary>
    internal GpuDevice(string driver)
    {
        hidden = true;
        Handle = Check(CreateOffscreenGpuDevice(driver, Environment.GetEnvironmentVariable("KUROAKI_GPU_DEBUG") == "1"), "Create export GPU");
        try
        {
            Driver = GetGpuDriverName(Handle);
            ShaderFormat = SelectShaderFormat(Driver, SDL_GetGPUShaderFormats(Handle));
            PrepareStages();
        }
        catch
        {
            SDL_DestroyGPUDevice(Handle);
            Handle = 0;
            throw;
        }
    }

    /// <summary>沿用输入版本的平台选择、双帧在途上限及隐藏窗口 present 策略。</summary>
    /// <param name="window">SDL 窗口句柄。</param>
    /// <param name="hidden">窗口是否以隐藏状态启动。</param>
    public GpuDevice(nint window, bool hidden)
    {
        this.window = window;
        this.hidden = hidden;
        Handle = CreatePlatformGpuDeviceForWindow(window, debugMode: Environment.GetEnvironmentVariable("KUROAKI_GPU_DEBUG") == "1");
        try
        {
            Driver = GetGpuDriverName(Handle);
            ShaderFormat = SelectShaderFormat(Driver, SDL_GetGPUShaderFormats(Handle));
            SwapchainFormat = SDL_GetGPUSwapchainTextureFormat(Handle, window);
            if (SwapchainFormat == 0) SwapchainFormat = Rgba8;
            PrepareStages();
            Require(SDL_SetGPUAllowedFramesInFlight(Handle, 2));
            // 隐藏窗口只用于离屏导出：后端支持时走 Immediate，不让 VSync 把导出速度压到刷新率。
            var mode = hidden && SDL_WindowSupportsGPUPresentMode(Handle, window,
                GpuPresentMode.Immediate) ? GpuPresentMode.Immediate : GpuPresentMode.VSync;
            Require(SDL_SetGPUSwapchainParameters(Handle, window, GpuSwapchainComposition.Sdr, mode));
        }
        catch
        {
            ReleaseStages();
            DestroyGpuDeviceForWindow(Handle, window);
            Handle = 0;
            throw;
        }
    }


    /// <summary>按驱动名选出本项目唯一能生成的格式；驱动不提供该格式就直接抛出，不做降级回退。</summary>
    static GpuShaderFormat SelectShaderFormat(string driver, GpuShaderFormat supported)
    {
        GpuShaderFormat required = ShaderFormatFor(driver);

        if (required == GpuShaderFormat.Invalid || (supported & required) == 0)
        {
            throw new PlatformNotSupportedException(
                $"SDL_GPU backend '{driver}' does not expose a shader format Kuroaki can generate. " +
                $"Driver formats: {supported}.");
        }

        return required;
    }

    internal static nint Check(nint handle, string operation) => handle != 0 ? handle : throw new InvalidOperationException(operation + ": " + Error);

    /// <summary>登记辅助纹理单元。主纹理 unit 0 由每次 Draw 单独提供。</summary>
    /// <param name="unit">要绑定的纹理槽位。</param>
    /// <param name="texture">用于该操作的 GPU 纹理。</param>
    public void BindTexture(int unit, Texture texture) => textures[unit] = texture;

    /// <summary>unit 0 恒为本次 Draw 传入的主纹理；unit 大于等于 1 必须先由 BindTexture 登记，否则抛出。</summary>
    GPUTextureSamplerBinding ResolveBinding(int unit, Texture primary)
    {
        var texture = unit == 0
            ? primary
            : textures.GetValueOrDefault(unit) ?? throw new InvalidOperationException($"GPU texture unit {unit} is not bound.");
        return new GPUTextureSamplerBinding
        {
            texture = texture.Id,
            sampler = texture.Sampler
        };
    }

    /// <summary>将 shader 逻辑采样器索引转换为当前纹理与 sampler 的池化句柄快照。</summary>
    GPUTextureSamplerBinding[]? RentBindings(Shader shader, Texture primary, out int count)
    {
        count = shader.SamplerUnits.Length;
        if (count == 0)
        {
            return null;
        }
        var result = ArrayPool<GPUTextureSamplerBinding>.Shared.Rent(count);
        try
        {
            for (int i = 0; i < count; i++)
                result[i] = ResolveBinding(shader.SamplerUnits[i], primary);
            return result;
        }
        catch
        {
            ArrayPool<GPUTextureSamplerBinding>.Shared.Return(result);
            throw;
        }
    }

    /// <summary>把可写的 uniform 暂存数组复制进池化数组；长度为 0 时不租借，返回 null。</summary>
    static byte[]? RentBytes(byte[] source, out int length)
    {
        length = source.Length;
        if (length == 0)
        {
            return null;
        }
        var result = ArrayPool<byte>.Shared.Rent(length);
        source.AsSpan().CopyTo(result);
        return result;
    }

    static bool SameRect(IntRect? a, IntRect? b)
    {
        if (!a.HasValue || !b.HasValue)
        {
            return a.HasValue == b.HasValue;
        }
        var x = a.Value;
        var y = b.Value;
        return x.x == y.x && x.y == y.y && x.w == y.w && x.h == y.h;
    }

    /// <summary>比较 uniform 的字节内容而非 shader 引用：暂存数组每次 Draw 都会被重写，引用相同不代表内容相同。</summary>
    static bool SameBytes(byte[] current, byte[]? snapshot, int length) =>
        current.Length == length && (length == 0 || snapshot != null && current.AsSpan().SequenceEqual(snapshot.AsSpan(0, length)));

    /// <summary>按当前绑定重新解析后逐个比较 texture/sampler 句柄；任一单元换了纹理就不能并入上一批次。</summary>
    bool SameBindings(Batch batch, Shader shader, Texture primary)
    {
        if (batch.TextureCount != shader.SamplerUnits.Length)
        {
            return false;
        }
        if (batch.TextureCount == 0)
        {
            return true;
        }
        if (batch.Textures == null)
        {
            return false;
        }
        for (int i = 0; i < batch.TextureCount; i++)
        {
            var binding = ResolveBinding(shader.SamplerUnits[i], primary);
            if (batch.Textures[i].texture != binding.texture || batch.Textures[i].sampler != binding.sampler)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>归还该批次租借的池化数组；归还后数组内容随时可能被别处覆盖，只能在不再读取它之后调用。</summary>
    static void ReleaseBatchStorage(Batch batch)
    {
        if (batch.VertexUniforms != null)
        {
            ArrayPool<byte>.Shared.Return(batch.VertexUniforms);
        }
        if (batch.FragmentUniforms != null)
        {
            ArrayPool<byte>.Shared.Return(batch.FragmentUniforms);
        }
        if (batch.Textures != null)
        {
            ArrayPool<GPUTextureSamplerBinding>.Shared.Return(batch.Textures);
        }
    }

    /// <summary>记录目标/清屏边界，不立即开启原生 pass；上传必须先于所有绘制。</summary>
    internal void Begin(Target? target, int width, int height, Color? clear)
    {
        if(aborted)return;
        if(batches.Count>=MaxRecordedBatches)Submit();
        batches.Add(new(target?.Texture.Id ?? 0, width, height, clear));
    }

    internal void DrawSurface(Target target,Shader shader,Texture primary,BlendFactor source,BlendFactor destination)
    {
        if(aborted)return;
        var texture=target.Texture;
        byte[]? uniform=null; GPUTextureSamplerBinding[]? bindings=null;
        try
        {
            uniform=RentBytes(shader.FragmentUniforms,out int size);
            bindings=RentBindings(shader,primary,out int count);
            for(int i=0;i<count;i++)
                if(bindings![i].texture==texture.Id)
                    throw new InvalidOperationException("Surface pass cannot sample its output attachment.");
            var draw=new Batch(texture.Id,texture.Width,texture.Height,null,shader,FragmentUniforms:uniform,
                FragmentUniformLength:size,Textures:bindings,TextureCount:count,Source:source,Destination:destination,Surface:true);
            // Begin already queued the load/clear. Fold it into this draw when there is no intervening work.
            if(batches.Count>0 && batches[^1] is {Shader:null, Proxy:false} begin && begin.Target==texture.Id)
                batches[^1]=draw with{Clear=begin.Clear};
            else batches.Add(draw);
        }
        catch
        {
            if(uniform!=null)ArrayPool<byte>.Shared.Return(uniform);
            if(bindings!=null)ArrayPool<GPUTextureSamplerBinding>.Shared.Return(bindings);
            throw;
        }
    }

    internal void DrawProxy(Target? target, int width, int height, Texture primary, IntRect? clip,
        BlendFactor source, BlendFactor destination, bool projective,
        in KenomaGMK.SDL3.ProxyProjectionUniforms projection, in KenomaGMK.SDL3.ProxyUniforms uniforms,
        ReadOnlySpan<KenomaGMK.Graphics.Scene.RenderPipeline.ProxyVertex> quadVertices)
    {
        if (aborted || quadVertices.IsEmpty) return;
        ReadOnlySpan<float> data = MemoryMarshal.Cast<KenomaGMK.Graphics.Scene.RenderPipeline.ProxyVertex, float>(quadVertices);
        if (vertices.Count > 0 && (vertices.Count > MaxRecordedFloatCount - data.Length || batches.Count >= MaxRecordedBatches)) Submit();
        uint first = checked((uint)vertices.Count * 4);
        uint count = (uint)quadVertices.Length;
        vertices.AddRange(data);
        nint targetId = target?.Texture.Id ?? 0;

        byte[]? vertexUniforms = null, fragmentUniforms = null;
        GPUTextureSamplerBinding[]? bindings = null;
        try
        {
            int vLen = projective ? sizeof(KenomaGMK.SDL3.ProxyProjectionUniforms) : 0;
            if (projective)
            {
                vertexUniforms = ArrayPool<byte>.Shared.Rent(vLen);
                MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in projection, 1)).CopyTo(vertexUniforms);
            }
            int fLen = sizeof(KenomaGMK.SDL3.ProxyUniforms);
            fragmentUniforms = ArrayPool<byte>.Shared.Rent(fLen);
            MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in uniforms, 1)).CopyTo(fragmentUniforms);
            bindings = ArrayPool<GPUTextureSamplerBinding>.Shared.Rent(1);
            bindings[0] = new GPUTextureSamplerBinding { texture = primary.Id, sampler = primary.Sampler };
            batches.Add(new Batch(
                targetId, width, height, null, null,
                vertexUniforms, vLen, fragmentUniforms, fLen,
                bindings, 1, clip, source, destination, first, count,
                Proxy: true, Projective: projective));
        }
        catch
        {
            if (vertexUniforms != null) ArrayPool<byte>.Shared.Return(vertexUniforms);
            if (fragmentUniforms != null) ArrayPool<byte>.Shared.Return(fragmentUniforms);
            if (bindings != null) ArrayPool<GPUTextureSamplerBinding>.Shared.Return(bindings);
            throw;
        }
    }

    /// <summary>复制顶点、uniform 和采样器状态。相邻完全相同的状态直接合并成一个 draw。</summary>
    internal void Draw(Target? target, int width, int height, Shader shader, Texture primary, IntRect? clip, BlendFactor source,
        BlendFactor destination, ReadOnlySpan<float> data)
    {
        if (aborted) return;
        if (data.Length > MaxRecordedFloatCount)
        {
            int quantum = shader.Instanced ? 16 : 48; // 切分边界保持实例或四边形的两个三角形完整。
            int block = MaxRecordedFloatCount / quantum * quantum;
            for (int offset = 0; offset < data.Length; offset += block)
                Draw(target, width, height, shader, primary, clip, source, destination, data.Slice(offset, Math.Min(block, data.Length - offset)));
            return;
        }
        // 在内存边界处拆分超大逻辑帧，后续 pass 以 LOAD 保留已有结果；图元与透明图层顺序不变。
        if (vertices.Count > 0 && (vertices.Count > MaxRecordedFloatCount - data.Length || batches.Count >= MaxRecordedBatches)) Submit();
        uint stride = shader.Instanced ? 64u : 32u;
        uint first = checked((uint)vertices.Count * 4);
        uint count = (uint)data.Length * 4 / stride;
        vertices.AddRange(data);
        nint targetId = target?.Texture.Id ?? 0;

        // Canvas.Flush() 既用于真正的状态边界，也有不少只是逻辑上的提交点。
        // 如果状态完全没有变化，把相邻几何重新并回同一个 draw，Vulkan 的 descriptor/command 开销会小很多。
        if (batches.Count > 0)
        {
            var last = batches[^1];
            if (!last.Surface && !last.Proxy && last.Clear == null && ReferenceEquals(last.Shader, shader) && last.Target == targetId &&
                last.Width == width && last.Height == height && last.Source == source && last.Destination == destination &&
                last.First + last.Count * stride == first && SameRect(last.Clip, clip) &&
                SameBytes(shader.VertexUniforms, last.VertexUniforms, last.VertexUniformLength) &&
                SameBytes(shader.FragmentUniforms, last.FragmentUniforms, last.FragmentUniformLength) &&
                SameBindings(last, shader, primary))
            {
                batches[^1] = last with { Count = last.Count + count };
                return;
            }
        }

        byte[]? vertexUniforms = null, fragmentUniforms = null;
        GPUTextureSamplerBinding[]? bindings = null;
        try
        {
            vertexUniforms = RentBytes(shader.VertexUniforms, out int vertexUniformLength);
            fragmentUniforms = RentBytes(shader.FragmentUniforms, out int fragmentUniformLength);
            bindings = RentBindings(shader, primary, out int textureCount);
            batches.Add(new Batch(
                targetId, width, height, null, shader,
                vertexUniforms, vertexUniformLength, fragmentUniforms, fragmentUniformLength,
                bindings, textureCount, clip, source, destination, first, count));
        }
        catch
        {
            if (vertexUniforms != null) ArrayPool<byte>.Shared.Return(vertexUniforms);
            if (fragmentUniforms != null) ArrayPool<byte>.Shared.Return(fragmentUniforms);
            if (bindings != null) ArrayPool<GPUTextureSamplerBinding>.Shared.Return(bindings);
            throw;
        }
    }

    /// <summary>释放纹理前先提交引用它的批次，再清除辅助单元中的绑定。</summary>
    internal void Forget(Texture texture)
    {
        Submit();
        foreach (int unit in textures.Where(x => ReferenceEquals(x.Value, texture)).Select(x => x.Key).ToArray())
        {
            textures.Remove(unit);
        }
    }

    /// <summary>幂等释放：提交未完成队列，等待 GPU 空闲，最后释放设备和交换链关联。</summary>
    public void Dispose()
    {
        if (Handle == 0)
        {
            return;
        }
        try
        {
            Submit();
        }
        finally
        {
            SDL_WaitForGPUIdle(Handle);
            while (presentationFences.TryDequeue(out var fence)) fence.Release(Handle);
            foreach (var slot in meshSlots)
            {
                slot.Fence?.Release(Handle);
                if (slot.Vertex != 0) SDL_ReleaseGPUBuffer(Handle, slot.Vertex);
                if (slot.Upload != 0) SDL_ReleaseGPUTransferBuffer(Handle, slot.Upload);
            }
            ReleaseStages();
            DestroyGpuDeviceForWindow(Handle, window);
            Handle = 0;
        }
    }
}

