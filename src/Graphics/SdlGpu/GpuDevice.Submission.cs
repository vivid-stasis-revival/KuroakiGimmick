// SDL_GPU 命令提交：先统一上传，再按目标/清屏边界切换 render pass。

using System.Runtime.InteropServices;
using KuroakiGimmick.Native;
using KuroakiGimmick.Core;
using static KuroakiGimmick.Native.Sdl;

namespace KuroakiGimmick.Graphics;

public sealed unsafe partial class GpuDevice : IDisposable
{
    /// <summary>仅扩容共享顶点/上传缓冲，最少分配 1 MiB；不逐帧分配或缩容。</summary>
    void EnsureVertices(MeshSlot slot, uint size)
    {
        if (size <= slot.Capacity)
        {
            return;
        }
        ulong grown = Math.Max(1024UL * 1024, Math.Max(size, (ulong)slot.Capacity * 2));
        uint capacity = checked((uint)Math.Min(grown, uint.MaxValue));
        nint nextVertex = Check(SDL_CreateGPUBuffer(Handle, new GPUBufferCreateInfo { usage = 1, size = capacity }), "Create vertex buffer");
        nint nextUpload;
        try
        {
            nextUpload = Transfer(capacity);
        }
        catch
        {
            SDL_ReleaseGPUBuffer(Handle, nextVertex);
            throw;
        }
        // LIFETIME: 槽位的 fence 已完成，此时才可扩容或复用其中的资源。
        if (slot.Vertex != 0) SDL_ReleaseGPUBuffer(Handle, slot.Vertex);
        if (slot.Upload != 0) SDL_ReleaseGPUTransferBuffer(Handle, slot.Upload);
        slot.Vertex = nextVertex;
        slot.Upload = nextUpload;
        slot.Capacity = capacity;
    }

    /// <summary>异常退出时丢弃尚未提交的 CPU 批次，避免 Dispose 再提交并掩盖原始异常。</summary>
    public void DiscardPendingCommands()
    {
        foreach (var batch in batches) ReleaseBatchStorage(batch);
        batches.Clear();
        vertices.Clear();
    }

    /// <summary>退出失败帧后阻止 Canvas.Dispose/Flush 再次排队并覆盖原始错误。</summary>
    public void AbortPendingCommands()
    {
        aborted = true;
        DiscardPendingCommands();
    }

    bool SubmitTracked(ref nint command, MeshSlot? mesh, bool presentation, bool acquired, bool abort = false)
    {
        bool tracked = mesh != null || presentation;
        bool ok = KenomaGMK.SDL3.FrameSubmission.Finish(ref command, acquired, abort, tracked, out var handle);
        if (!tracked || (abort && !acquired)) return ok;
        if (handle == 0)
        {
            SDL_WaitForGPUIdle(Handle);
            return false;
        } // 异常路径不再复用无法追踪完成状态的上传资源。
        var fence = new SubmissionFence(handle);
        if (mesh != null) mesh.Fence = fence;
        if (presentation) presentationFences.Enqueue(fence);
        return true;
    }

    /// <summary>一次 copy pass 上传全部顶点，随后消费批次。即使窗口无交换链纹理，离屏导出仍继续。</summary>
    /// <param name="present">是否提交呈现。</param>
    /// <param name="presentWindow">接收呈现的窗口句柄。</param>
    public void Submit(bool present = false, nint presentWindow = 0)
    {
        nint outputWindow = presentWindow == 0 ? window : presentWindow;
        // 1. 排除已中止或空批次，随后取得本次提交的命令缓冲区。
        if (aborted || batches.Count == 0)
        {
            return;
        }
        nint command;
        using (PerformanceStats.Measure(PerformanceStats.Stage.GpuWait)) command = Check(SDL_AcquireGPUCommandBuffer(Handle), "Acquire render command");
        PerformanceStats.Add(PerformanceStats.Counter.Batches, batches.Count);
        var encoder = new KenomaGMK.SDL3.SpriteBatchEncoder(command);
        bool acquired = false;
        MeshSlot? mesh = null;
        nint vertexBuffer = 0, uploadBuffer = 0;
        try
        {
            nint swapchain = 0;
            uint swapWidth = 0, swapHeight = 0, swapchainFormat = 0;
            // 2. 需要呈现时先取得对应窗口的交换链纹理。
            if (present && (!hidden || presentWindow != 0))
            {
                using (PerformanceStats.Measure(PerformanceStats.Stage.GpuWait))
                {
                    // 辅助窗口不能因为最小化或合成器限速而阻塞主工作区；交换链纹理暂不可用时 SDL 返回空句柄。
                    if (presentWindow != 0)
                        Require(SDL_AcquireGPUSwapchainTexture(command, outputWindow, out swapchain, out swapWidth, out swapHeight));
                    else
                        Require(SDL_WaitAndAcquireGPUSwapchainTexture(command, outputWindow, out swapchain, out swapWidth, out swapHeight));
                }
                acquired = swapchain != 0;
                if (acquired)
                {
                    // 格式属于这个呈现目标本身，而不是每个绘制批次的属性。
                    // 每个屏幕批次都查一次原生格式，在老 Vulkan 驱动上开销意外地明显。
                    swapchainFormat = SDL_GetGPUSwapchainTextureFormat(Handle, outputWindow);
                }
            }
            // 3. 等待网格槽可复用，再上传本帧的顶点或实例数据。
            if (vertices.Count > 0)
            {
                using var uploadTiming = PerformanceStats.Measure(PerformanceStats.Stage.GpuUpload);
                uint size = checked((uint)vertices.Count * 4);
                mesh = meshSlots[meshCursor];
                meshCursor = (meshCursor + 1) % meshSlots.Length;
                if (mesh.Fence is { } previous)
                {
                    using var backpressure = PerformanceStats.Measure(PerformanceStats.Stage.GpuWait);
                    while (!previous.Complete(Handle))
                    {
                        if (!Offscreen) SDL_PumpEvents();
                        SDL_Delay(1);
                    }
                    previous.Release(Handle);
                    mesh.Fence = null;
                }
                EnsureVertices(mesh, size);
                vertexBuffer = mesh.Vertex;
                uploadBuffer = mesh.Upload;
                PerformanceStats.Add(PerformanceStats.Counter.UploadBytes, size);
                nint mapped;
                using (PerformanceStats.Measure(PerformanceStats.Stage.GpuWait)) mapped = Check(SDL_MapGPUTransferBuffer(Handle, uploadBuffer, false), "Map vertex upload");
                KenomaGMK.SDL3.SpriteStream.UploadMapped(Handle, command, uploadBuffer, vertexBuffer,
                    mapped, CollectionsMarshal.AsSpan(vertices), cycle: false);
            }

            var recordTiming = PerformanceStats.Measure(PerformanceStats.Stage.GpuRecord);
            // 4. 按批次顺序记录渲染 pass、资源绑定与绘制命令。
            foreach (var batch in batches)
            {
                nint target = batch.Target == 0 ? swapchain : batch.Target;
                if (target == 0)
                {
                    continue;
                }
                // 窗口最小化或隐藏时拿不到交换链纹理，但离屏/导出目标仍然照常渲染。
                int width = batch.Target == 0 ? (int)swapWidth : batch.Width;
                int height = batch.Target == 0 ? (int)swapHeight : batch.Height;
                uint format = batch.Target == 0 ? swapchainFormat : Rgba8;
                if(batch.Surface)
                {
                    var surfaceProgram=batch.Shader!.SurfacePipeline(format,batch.Source,batch.Destination,batch.Equation,batch.MatchAlpha);
                    encoder.Surface(target,surfaceProgram,
                        batch.Clear is {} colorValue?new System.Numerics.Vector4(colorValue.R,colorValue.G,colorValue.B,colorValue.A):null,
                        MemoryMarshal.Cast<GPUTextureSamplerBinding,KenomaGMK.SDL3.SurfacePass.Binding>(batch.Textures.AsSpan(0,batch.TextureCount)),
                        batch.FragmentUniforms.AsSpan(0,batch.FragmentUniformLength));
                    PerformanceStats.Add(PerformanceStats.Counter.DrawCalls,1);
                    continue;
                }
                encoder.Begin(target,batch.Clear is { } color
                    ? new System.Numerics.Vector4(color.R,color.G,color.B,color.A) : null,width,height);
                if (!batch.Proxy && batch.Shader == null) continue;
                var clip = batch.Clip ?? new IntRect { w=width, h=height };
                encoder.Clip(clip.x,clip.y,clip.w,clip.h);
                var bindings = MemoryMarshal.Cast<GPUTextureSamplerBinding,KenomaGMK.SDL3.SurfacePass.Binding>(
                    batch.Textures.AsSpan(0,batch.TextureCount));
                var vs = batch.VertexUniforms.AsSpan(0,batch.VertexUniformLength);
                var fs = batch.FragmentUniforms.AsSpan(0,batch.FragmentUniformLength);
                if (batch.Proxy)
                {
                    var desc = KenomaGMK.SDL3.SpriteStream.Pipeline(format,
                        new KenomaGMK.Graphics.SurfaceBlend(true,(BlendFactor)batch.Source,(BlendFactor)batch.Destination)
                            { MatchAlpha=batch.MatchAlpha });
                    encoder.Proxy(ProxyShaders,desc,vertexBuffer,batch.First,0,batch.Count,bindings[0],
                        MemoryMarshal.Read<KenomaGMK.SDL3.ProxyUniforms>(fs),
                        batch.Projective ? MemoryMarshal.Read<KenomaGMK.SDL3.ProxyProjectionUniforms>(vs) : null);
                }
                else
                {
                    var shader = batch.Shader!;
                    nint pipeline = shader.Pipeline(format,batch.Source,batch.Destination,batch.Equation,batch.MatchAlpha);
                    encoder.Draw(pipeline,vertexBuffer,batch.First,0,batch.Count,shader.Instanced,bindings,vs,fs);
                }
                PerformanceStats.Add(PerformanceStats.Counter.DrawCalls,1);
            }
            encoder.End();
            recordTiming.Dispose();
            using (PerformanceStats.Measure(PerformanceStats.Stage.GpuSubmit))
                Require(SubmitTracked(ref command, mesh, acquired && presentWindow == 0, acquired));
        }
        finally
        {
            encoder.End();
            if (command != 0)
                SubmitTracked(ref command, mesh, acquired && presentWindow == 0, acquired, abort:true);
            // 池化数组必须等到这里才归还：上面的循环一直在拿它们和已绑定状态做内容比较。
            foreach (var batch in batches)
            {
                ReleaseBatchStorage(batch);
            }
            batches.Clear();
            vertices.Clear();
        }
    }
}
