// 将源 shader 编译为设备资源，并按顶点布局与混合模式创建管线。

using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using KuroakiGimmick.Native;
using KenomaGMK.Graphics.Scene;
using static KuroakiGimmick.Native.Sdl;

namespace KuroakiGimmick.Graphics;

/// <summary>顶点/片元程序、uniform 存储和管线缓存。管线键包含目标格式及混合因子。</summary>
public sealed unsafe class Shader : IDisposable, KenomaGMK.Runtime.Effects.IUniformWriter
{
    readonly GpuDevice gpu;
    readonly KenomaGMK.SDL3.PackedShader vertex, fragment;
    readonly nint vertexHandle, fragmentHandle;
    readonly bool ownVertex,ownFragment;
    readonly KenomaGMK.SDL3.SpritePipelineCache pipelines;
    // 两个 uniform 暂存数组会被每次 Draw 复用并覆盖；
    // GpuDevice 入队时必须复制字节快照，不能保留这里的引用。
    internal byte[] VertexUniforms { get; }
    internal byte[] FragmentUniforms { get; }
    /// <summary>下标是 fragment 中 sampler 的声明顺序，值是该 sampler 取用的纹理单元号。</summary>
    internal int[] SamplerUnits { get; }
    KenomaGMK.SDL3.SpritePipelineCache? surfacePipelines;
    internal bool DefaultSurfaceVertex {get;}
    readonly bool builtInStage;
    bool disposed;
    internal bool Instanced { get; }
    /// <summary>先编译再建立原生对象；第二个 stage 创建失败时释放第一个。</summary>
    /// <param name="gpu">持有渲染资源的 GPU 设备。</param>
    /// <param name="vertex">顶点 shader 源码。</param>
    /// <param name="fragment">片元 shader 源码。</param>
    /// <param name="instanced">是否使用实例化顶点布局。</param>
    public Shader(GpuDevice gpu, string vertex, string fragment, bool instanced = false, bool builtIn = true)
    {
        this.gpu = gpu;
        Instanced = instanced;
        DefaultSurfaceVertex=!instanced && vertex==Canvas.VertexSource;
        builtInStage=builtIn;
        (this.vertex,vertexHandle,ownVertex) = gpu.Stage(vertex,true,builtIn);
        try
        {
            (this.fragment,fragmentHandle,ownFragment) = gpu.Stage(fragment,false,builtIn);
            VertexUniforms = new byte[this.vertex.Uniforms.Length * 16];
            FragmentUniforms = new byte[this.fragment.Uniforms.Length * 16];
            SamplerUnits = new int[this.fragment.Samplers.Length];
            pipelines = new(gpu.Handle, vertexHandle, fragmentHandle, Instanced, depthClip: false,
                ShaderCompiler.SharedLibrary, builtIn: builtIn, startupComplete: () => gpu.ShaderStartupComplete);
            if (ShaderCompiler.SharedLibrary.Options.Mode == KenomaGMK.SDL3.ShaderCompilationMode.Startup &&
                ShaderCompiler.SharedLibrary.Options.PrewarmPipelines)
                Prewarm(GpuDevice.Rgba8,(BlendFactor.SourceAlpha,BlendFactor.InverseSourceAlpha));
        }
        catch
        {
            surfacePipelines?.Dispose();
            pipelines?.Dispose();
            if (ownFragment && fragmentHandle != 0) SDL_ReleaseGPUShader(gpu.Handle,fragmentHandle);
            if (ownVertex) SDL_ReleaseGPUShader(gpu.Handle,vertexHandle);
            throw;
        }
    }
    internal static nint Create(GpuDevice gpu, KenomaGMK.SDL3.PackedShader compiled, bool vertex, bool builtIn = true)
    {
        var shader = KenomaGMK.SDL3.ShaderStage.Create(gpu.Handle, compiled.Code, compiled.Entry,
            (uint)compiled.Format, vertex ? 0u : 1u, (uint)compiled.Samplers.Length,
            compiled.Uniforms.Length > 0 ? 1u : 0u, "Create GPU shader");
        ShaderCompiler.SharedLibrary.RecordGpuShaderCreation(
            ShaderCompiler.SharedLibrary.Options.Mode == KenomaGMK.SDL3.ShaderCompilationMode.OnDemand,
            builtIn, unexpected: gpu.ShaderStartupComplete);
        return shader;
    }
    /// <summary>每顶点固定 32 字节，position/UV/color 偏移为 0/8/16；与 Canvas 顶点布局一致。</summary>
    internal nint Pipeline(uint format, BlendFactor source, BlendFactor destination,
        KenomaGMK.Graphics.BlendEquation equation = KenomaGMK.Graphics.BlendEquation.Add, bool matchAlpha = false)
    {
        return pipelines.Prepare(new(format, Instanced ? 64u : 32u,
            source, destination) { Equation = equation, MatchAlpha = matchAlpha });
    }
    internal nint SurfacePipeline(uint format,BlendFactor source,BlendFactor destination,
        KenomaGMK.Graphics.BlendEquation equation = KenomaGMK.Graphics.BlendEquation.Add, bool matchAlpha = false)
    {
        surfacePipelines??=new(gpu.Handle,gpu.SurfaceVertex,fragmentHandle,false,false,
            ShaderCompiler.SharedLibrary,builtIn:builtInStage,startupComplete:()=>gpu.ShaderStartupComplete,procedural:true);
        return surfacePipelines.Prepare(new(format,0,source,destination) { Equation = equation, MatchAlpha = matchAlpha });
    }
    internal void Prewarm(uint format, params (BlendFactor Source, BlendFactor Destination)[] descriptions)
    {
        if (ShaderCompiler.SharedLibrary.Options.Mode != KenomaGMK.SDL3.ShaderCompilationMode.Startup ||
            !ShaderCompiler.SharedLibrary.Options.PrewarmPipelines) return;
        foreach (var (source, destination) in descriptions)
        {
            Pipeline(format,source,destination);
            if(DefaultSurfaceVertex && format==GpuDevice.Rgba8) SurfacePipeline(format,source,destination);
        }
    }

    internal void Prewarm(params (BlendFactor Source, BlendFactor Destination)[] descriptions) =>
        Prewarm(GpuDevice.Rgba8, descriptions);

    static void WriteStage(KenomaGMK.SDL3.PackedShader stage, byte[] bytes, string name, ReadOnlySpan<float> values)
    {
        var uniform = Array.Find(stage.Uniforms, u => u.Name == name);
        if (uniform == null)
        {
            return;
        }
        // 原版 shader 会故意省略用不到的控制项，所以找不到同名 uniform 时静默忽略，这是设计如此。
        KenomaGMK.Graphics.Scene.UniformBlock.Write<float>(bytes, uniform.Offset,
            values.Length, 1, uniform.Type is "int" or "bool", values);
    }
    /// <summary>同名 uniform 同时写入 vertex 与 fragment 两个阶段；某阶段没有该名字就跳过它。</summary>
    void Set(string name, ReadOnlySpan<float> values)
    {
        WriteStage(vertex, VertexUniforms, name, values);
        WriteStage(fragment, FragmentUniforms, name, values);
    }
    public void Write(string name, ReadOnlySpan<double> values)
    {
        if (values.Length is < 1 or > 4) throw new ArgumentOutOfRangeException(nameof(values));
        Span<float> lanes = stackalloc float[values.Length];
        for (int i=0;i<lanes.Length;i++) lanes[i]=(float)values[i];
        Set(name,lanes);
    }
    internal MaterialInputs<Texture> ResolveMaterial(NativeShaderPass pass,Texture source,Func<string,bool,bool,Texture> load,
        string? transientName=null,Texture? transient=null)
    {
        static MaterialImage<Texture> Image(Texture t)=>new(t,new(t.Width,t.Height));
        return new(pass,fragment.Samplers,Image(source),(id,repeat,linear)=>Image(load(id,repeat,linear)),
            transientName,transient==null?default:Image(transient));
    }

    internal void BindMaterial(NativeShaderPass pass,MaterialInputs<Texture> inputs,Texture source,double seconds,bool premultiplied=false)
    {
        // KG's queued draws snapshot units and uniform blocks. Only this last step depends on KG GPU objects.
        for(int slot=0;slot<inputs.Slots.Length;slot++)
        {
            var resource=inputs.Slots[slot].Resource;
            int unit=ReferenceEquals(resource.Image,source)?0:slot+1;
            if(unit!=0)gpu.BindTexture(unit,resource.Image);
            SamplerUnits[slot]=unit;
        }
        void WriteBlock(KenomaGMK.SDL3.PackedShader stage,byte[] block)
        {
            foreach(var field in stage.Uniforms)
            {
                var value=MaterialLayout.ResolveUniform(field.Name,pass,seconds,new(source.Width,source.Height),inputs.Extents,premultiplied);
                if(value!=null)UniformBlock.Write<double>(block,field.Offset,value.Length,1,field.Type is "int" or "bool",value);
            }
        }
        WriteBlock(vertex,VertexUniforms);
        WriteBlock(fragment,FragmentUniforms);
    }

    /// <summary>同名 sampler 写入纹理单元索引；其它整型 uniform 写入两阶段参数块。</summary>
    /// <param name="name">uniform 名称。</param>
    /// <param name="value">要写入的整数。</param>
    public void Int(string name, int value)
    {
        int sampler = Array.IndexOf(fragment.Samplers, name);
        if (sampler >= 0)
        {
            SamplerUnits[sampler] = value;
        }
        else
        {
            Set(name, [value]);
        }
    }
    /// <summary>将单个数值转换为 float 并写入指定 uniform。</summary>
    /// <param name="n">uniform 名称。</param>
    /// <param name="v">要写入的标量。</param>
    public void Float(string n, double v) => Set(n, [(float)v]);
    /// <summary>将两个数值分量写入指定 uniform。</summary>
    /// <param name="n">uniform 名称。</param>
    /// <param name="x">第一分量。</param>
    /// <param name="y">第二分量。</param>
    public void Vec2(string n, double x, double y) => Set(n, [(float)x, (float)y]);
    /// <summary>将三个数值分量写入指定 uniform。</summary>
    /// <param name="n">uniform 名称。</param>
    /// <param name="x">第一分量。</param>
    /// <param name="y">第二分量。</param>
    /// <param name="z">第三分量。</param>
    public void Vec3(string n, double x, double y, double z) => Set(n, [(float)x, (float)y, (float)z]);
    /// <summary>按 RGBA 顺序将颜色分量写入指定 uniform。</summary>
    /// <param name="n">uniform 名称。</param>
    /// <param name="c">RGBA 四个分量。</param>
    public void Vec4(string n, Color c) => Set(n, [c.R, c.G, c.B, c.A]);
    /// <summary>先提交仍在引用本 shader 的批次，再释放缓存的全部管线与两个 stage；重复调用不再释放。</summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        gpu.Submit();
        disposed = true;
        surfacePipelines?.Dispose();
        pipelines.Dispose();
        if (ownVertex) SDL_ReleaseGPUShader(gpu.Handle, vertexHandle);
        if (ownFragment) SDL_ReleaseGPUShader(gpu.Handle, fragmentHandle);
    }
    /// <summary>仅转换 GameMaker GLSL 接口及已存在的零除防护，不重写原滤镜公式。</summary>
    /// <param name="source">来源 GML shader 文本。</param>
    /// <returns>适配渲染后端的 shader 源码。</returns>
    public static string AdaptGml(string source) => KenomaGMK.SDL3.GameMakerShader.AdaptGml(source);
}
