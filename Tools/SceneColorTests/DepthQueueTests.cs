using System.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Waylith.Rendering;

internal static partial class Program
{
    private sealed partial class GpuRunner
    {
        //Record three different depth patterns before waiting. A single image must be safe
        //across submissions, and disabling depth must never sample a previous frame.
        private void CheckQueuedDepth(RuntimeGeometry geometry, string mode, Action<FrameContext, MeshDrawFrame> record,
            Func<int, RenderTexture> scene, Action<bool> setEnabled)
        {
            var device = app.GraphicsDevice.Device;
            var commands = Enumerable.Range(0, 3).Select(_ => device.AllocateCommandBuffer(new VkCommandBufferAllocateInfo {
                CommandPool = pool, Level = VkCommandBufferLevel.Primary })).ToArray();
            var fences = Enumerable.Range(0, 3).Select(_ => device.CreateFence(new VkFenceCreateInfo(), device.VkAllocator)).ToArray();
            try
            {
                for (int round = 0; round < 4; round++)
                {
                    bool enabled = round != 2;
                    setEnabled(enabled);
                    for (int slot = 0; slot < 3; slot++)
                    {
                        context.Slot = slot;
                        var cmd = commands[slot];
                        var ctx = new FrameContext(context, context.FrameResources[slot], cmd, anchorPass,
                            anchor.GetFramebuffer(anchorPass), anchor.Extent, VkSampleCountFlags._1Bit, anchor.ColorFormat, VkFormat.Undefined);
                        var id = Matrix4x4.Identity;
                        using var map = new MeshDrawFrame(++frame, new CameraView(id, id, id, -1),
                            MeshDrawFrame.RentList(), MeshDrawFrame.RentList(), Vector3.UnitY);
                        int pattern = (slot + round) % 3;
                        if (pattern == 0) geometry.AddWriter(map);
                        if (pattern == 1) geometry.AddCutout(map);
                        if (mode == "Experiment") geometry.AddAdditive(map, 2990);
                        geometry.AddDepthReader(map, 3000);
                        cmd.Begin(VkCommandBufferUsageFlags.OneTimeSubmitBit);
                        record(ctx, map);
                        cmd.End();
                        device.ResetFences(new ReadOnlySpan<VkFence>(in fences[slot]));
                        app.GraphicsDevice.SubmitGraphics(default, default, new Span<CommandBuffer>(ref cmd), default, fences[slot]);
                    }
                    foreach (var pending in fences) device.WaitForFence(pending, -1);
                    for (int slot = 0; slot < 3; slot++)
                    {
                        int pattern = (slot + round) % 3;
                        var expected = Enumerable.Range(0, 64).Select(i => Encode(new Vector3(
                            !enabled ? .125f : pattern == 0 ? .75f : pattern == 1 && i < 32 ? .5f : .125f))).ToArray();
                        CheckImage($"queued depth {mode} round={round} slot={slot}", Transfer(scene(slot), 0), expected);
                    }
                }
            }
            finally
            {
                device.WaitIdle();
                foreach (var pending in fences) device.DestroyFence(pending, device.VkAllocator);
                setEnabled(true);
                context.Slot = 0;
            }
        }
    }
}
