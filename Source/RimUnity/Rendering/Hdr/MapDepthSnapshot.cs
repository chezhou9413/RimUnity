using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Waylith.Rendering;
using NativeTarget = Waylith.Rendering.RenderTexture;

namespace RimUnity.Rendering;

//同一地图 pass 的录制和提交走同一条图形队列，所有在途帧复用一张只供片元读取的快照。
internal sealed class MapDepthSnapshot : IDisposable
{
    internal const int Boundary = 3000;
    internal const int IdleLimit = 180;
    private GpuTextureAllocation snapshot;
    private int width, height, idleFrames, retryFrames;
    private string allocationError;

    //按地图帧计数，短暂停用期间保留图像。Dispose 进入 Waylith 的延迟释放队列。
    internal bool Idle() => ++idleFrames >= IdleLimit;

    //沿用宿主分配器、显存统计和销毁路径，避免额外创建同尺寸的颜色附件。
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "Allocate")]
    private static extern GpuTextureAllocation Allocate(NativeTarget scene, string label, VkFormat format,
        VkImageUsageFlags usage, VkImageAspectFlags aspect);

    internal static bool Needed(List<FinalDrawItem> draws)
    {
        foreach (var draw in draws)
        {
            if (draw.RenderQueue < Boundary || (draw.PassId != 0 && draw.PassId != HdrDrawFrame.MapPass)) continue;
            foreach (var slot in draw.Binding.MaterialLayout.TextureSlots)
                if (slot.PropertyName == Material.MapDepthProperty && slot.Kind != MaterialTextureKind.Sampler
                    && ReferenceEquals(draw.Resources[slot.ResourceSlot], Material.MapDepth.Texture)) return true;
        }
        return false;
    }

    internal GpuTextureAllocation Capture(CommandBuffer command, NativeTarget scene, out string failure)
    {
        idleFrames = 0;
        failure = null;
        if (retryFrames > 0) { retryFrames--; failure = allocationError; return null; }
        var aspect = scene.DepthFormat switch
        {
            VkFormat.D32SFloat or VkFormat.D16UNorm => VkImageAspectFlags.DepthBit,
            VkFormat.D32SFloatS8UInt or VkFormat.D24UNormS8UInt => VkImageAspectFlags.DepthBit | VkImageAspectFlags.StencilBit,
            _ => default
        };
        if (aspect == 0 || scene.Depth == null || scene.Width < 2 || scene.Height < 2)
        { failure = $"深度附件不可用 {scene.DepthFormat} {scene.Width}x{scene.Height}"; return null; }
        if (snapshot != null && (width != scene.Width || height != scene.Height || snapshot.Format != scene.DepthFormat))
            Dispose();
        if (snapshot == null)
        {
            try
            {
                snapshot = Allocate(scene, "RimUnity.MapDepth", scene.DepthFormat,
                    VkImageUsageFlags.TransferDstBit | VkImageUsageFlags.SampledBit, VkImageAspectFlags.DepthBit);
                width = scene.Width;
                height = scene.Height;
            }
            catch (Exception error)
            {
                retryFrames = IdleLimit;
                failure = allocationError = error.Message;
                return null;
            }
        }
        var source = scene.Depth;
        const VkPipelineStageFlags tests = VkPipelineStageFlags.EarlyFragmentTestsBit | VkPipelineStageFlags.LateFragmentTestsBit;
        const VkAccessFlags depth = VkAccessFlags.DepthStencilAttachmentReadBit | VkAccessFlags.DepthStencilAttachmentWriteBit;
        const VkImageLayout attachment = VkImageLayout.DepthStencilAttachmentOptimal;
        const VkImageLayout sampled = VkImageLayout.ShaderReadOnlyOptimal;
        Span<VkImageMemoryBarrier> barriers = stackalloc VkImageMemoryBarrier[2];
        barriers[0] = Barrier(source, aspect, attachment, VkImageLayout.TransferSrcOptimal, depth, VkAccessFlags.TransferReadBit);
        //跨提交的读后写和写后写都要排序。即使上一帧没有实际片元，复制也必须先完成。
        //全图覆盖可丢弃旧内容，但不能让新布局转换与上一帧采样重叠。
        barriers[1] = Barrier(snapshot, aspect, VkImageLayout.Undefined, VkImageLayout.TransferDstOptimal,
            VkAccessFlags.ShaderReadBit | VkAccessFlags.TransferWriteBit, VkAccessFlags.TransferWriteBit);
        command.PipelineBarrier(tests | VkPipelineStageFlags.FragmentShaderBit | VkPipelineStageFlags.TransferBit, VkPipelineStageFlags.TransferBit,
            VkDependencyFlags.None, default, default, barriers);
        var sub = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.DepthBit, LayerCount = 1 };
        var region = new VkImageCopy { SrcSubresource = sub, DstSubresource = sub, Extent = new VkExtent3D(scene.Width, scene.Height, 1) };
        command.CopyImage(source.Image, VkImageLayout.TransferSrcOptimal, snapshot.Image, VkImageLayout.TransferDstOptimal,
            new ReadOnlySpan<VkImageCopy>(in region));
        barriers[0] = Barrier(source, aspect, VkImageLayout.TransferSrcOptimal, attachment, VkAccessFlags.TransferReadBit, depth);
        barriers[1] = Barrier(snapshot, aspect, VkImageLayout.TransferDstOptimal, sampled, VkAccessFlags.TransferWriteBit, VkAccessFlags.ShaderReadBit);
        command.PipelineBarrier(VkPipelineStageFlags.TransferBit, tests | VkPipelineStageFlags.FragmentShaderBit,
            VkDependencyFlags.None, default, default, barriers);
        snapshot.SetMipLayout(0, sampled);
        return snapshot;
    }

    private static VkImageMemoryBarrier Barrier(GpuTextureAllocation image, VkImageAspectFlags aspect,
        VkImageLayout from, VkImageLayout to, VkAccessFlags src, VkAccessFlags dst) => new()
    {
        Image = image.Image, OldLayout = from, NewLayout = to, SrcAccessMask = src, DstAccessMask = dst,
        SrcQueueFamilyIndex = -1, DstQueueFamilyIndex = -1,
        SubresourceRange = new VkImageSubresourceRange { AspectMask = aspect, LevelCount = 1, LayerCount = 1 }
    };

    public void Dispose()
    {
        snapshot?.Dispose();
        snapshot = null;
    }
}
