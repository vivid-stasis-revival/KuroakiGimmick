using Slot = KenomaGMK.Graphics.Scene.RenderPipeline.Attachment;
// 对后处理目标执行 shader 并释放中间目标。

using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    /// <summary>
    /// 全屏后处理。选择器要求是有限、整数且落在 int 范围内的值，并且能对应到已定义的 post mode；任何一步不满足都写诊断。
    /// 失败时复制输入，绝不能把上一帧残留的离屏纹理当成当前输出。
    /// </summary>
    /// <param name="output">接收绘制结果的目标。</param>
    /// <param name="input">作为输入画面的纹理。</param>
    /// <param name="session">提供谱面、时间轴及已加载资源的会话。</param>
    /// <param name="time">采样时刻，单位为秒。</param>
    public void RenderPost(Target output, Texture input, Session session, double time)
    {
        Prepare(session);
        if (current?.Data is not { } definition || definition.PostModes.Count == 0 && definition.PostPasses.Count == 0)
        {
            canvas.Pass(output, input, canvas.Basic);
            return;
        }
        GimmickShaderMode? mode = null;
        if (definition.PostModes.Count > 0)
        {
            double selected = session.Timeline.Get(definition.PostModeMod, time);
            if (!FrameBinding.SelectMode(definition,selected,out mode))
            {
                current.Fail(definition.PostModeMod, "No post shader mode is defined for the evaluated selector.");
                canvas.Pass(output, input, canvas.Basic);
                return;
            }
        }
        int count = definition.PostPasses.Count + (mode == null ? 0 : 1);
        Target Scratch(int slot)=>attachments.ForPass(slot==0?Slot.PostA:Slot.PostB,new(output.Texture.Width,output.Texture.Height));
        KenomaGMK.Graphics.Scene.RenderPipeline.ExecuteChain(input,count,Scratch,static t=>t.Texture,
            (i,source,target)=>
            {
                var pass = mode != null && i == 0 ? mode : definition.PostPasses[i - (mode == null ? 0 : 1)];
                if (!ApplyShader(target,source,session,time,pass)) canvas.Pass(target,source,canvas.Basic);
                return target.Texture;
            },()=>output);
    }

    /// <summary>
    /// 提交 pass 之前先把全部输入验证完：uniform 必须有限且在 float 范围内，sampler 用到的图片必须全部就位，
    /// 任何一项不合格都返回 false 由调用方走复制路径，不留下画到一半的输出。背景滤镜与全屏后处理共用此入口。
    /// sampler 绑定从单元 1 开始（0 留给 gm_BaseTexture）。
    /// </summary>
    private bool ApplyShader(Target output, Texture input, Session session, double time, GimmickShaderMode mode, bool preserveAlpha = false,
        KenomaGMK.Graphics.Scene.NativeShaderPass? evaluated = null)
    {
        var pinned = new List<Texture>();
        if (current == null || !current.IsModeAvailable(mode) || failedModes.Contains(mode) || !shaders.TryGetValue(mode.Shader, out var shader))
        {
            return false;
        }
        try
        {
            var uniforms = evaluated?.Uniforms ?? FrameBinding.Evaluate(mode, scalar => scalar.Value(session.Timeline, time));
            foreach(var (name,values) in uniforms)
                if(values.Any(value=>!double.IsFinite(value)||Math.Abs(value)>float.MaxValue))
                    throw new InvalidDataException("Shader uniform is not a finite float: "+name);
            var samplers = new List<(string Name, Texture Image)>();
            foreach (var (name, textureName) in mode.Samplers)
            {
                var image = Image(textureName, repeat: !mode.ClampSamplers.Contains(name, StringComparer.Ordinal), linear: mode.LinearSamplers.Contains(name, StringComparer.Ordinal));
                if (image == null)
                {
                    return false;
                }
                samplers.Add((name, image));
                PinImage(image);
                pinned.Add(image);
            }
            canvas.Flush();
            for (int index = 0; index < samplers.Count; index++)
            {
                canvas.Gpu.BindTexture(index + 1, samplers[index].Image);
            }
            canvas.Pass(output, input, shader, program =>
            {
                foreach (var (name,values) in uniforms) program.Write(name,values);
                for (int index = 0; index < samplers.Count; index++)
                {
                    var sampler = samplers[index];
                    program.Int(sampler.Name, index + 1);
                    // GameMaker 生成的滤镜都依赖这个约定俗成的 <name>TexelSize 配套 uniform。
                    program.Vec2(sampler.Name + "TexelSize", 1.0 / sampler.Image.Width, 1.0 / sampler.Image.Height);
                }
            }, preserveAlpha: preserveAlpha);
            return true;
        }
        catch (Exception exception) when (ResourcePaths.IsResourceError(exception))
        {
            failedModes.Add(mode);
            current.Fail("shader/" + mode.Shader, exception.Message);
            return false;
        }
        finally
        {
            foreach (var image in pinned) UnpinImage(image);
        }
    }
}

