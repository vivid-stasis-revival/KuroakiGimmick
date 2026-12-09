using KenomaGMK.SDL3;
using static KuroakiGimmick.Native.Sdl;

namespace KuroakiGimmick.Graphics;

/// <summary>Supplies platform-specific resource locations to the shared shader library.</summary>
internal static class ShaderCompiler
{
    internal static readonly ShaderLibrary SharedLibrary = new(ShaderCompilationOptions.Load());

    internal static PackedShader Compile(string source,bool vertex,GpuShaderFormat format,bool iosMsl=false)
    {
        var target=(PackedShaderFormat)format;
#if KG_SWITCH
        if(format!=GpuShaderFormat.SpirV)throw new PlatformNotSupportedException("Switch requires SPIR-V.");
        return SharedLibrary.ResolveSource(source,vertex,target,packaged:()=>SwitchShaderPack.Load(source,vertex),requirePackage:true);
#elif KG_MOBILE
        if(format is not (GpuShaderFormat.SpirV or GpuShaderFormat.Msl))
            throw new PlatformNotSupportedException($"Unsupported mobile shader format: {format}");
        return SharedLibrary.ResolveSource(source,vertex,target,iosMsl,()=>
        {
            try {return MobileShaderPack.LoadIfPresent(source,vertex,format);}
            catch(Exception ex) when(ex is InvalidDataException or EndOfStreamException)
            {
                Console.Error.WriteLine($"Ignoring invalid legacy mobile shader: {ex.Message}");
                return null;
            }
        });
#else
        return SharedLibrary.ResolveSource(source,vertex,target,iosMsl);
#endif
    }
}
