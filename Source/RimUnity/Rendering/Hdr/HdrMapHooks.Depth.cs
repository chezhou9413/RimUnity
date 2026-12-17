using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Brutal.VulkanApi;
using HarmonyLib;
using Waylith.Rendering;

namespace RimUnity.Rendering;

internal static partial class HdrMapHooks
{
    private static class Depth
    {
        private static readonly MethodInfo RecordSlice = AccessTools.Method(MapPassType, "RecordSlice");
        private static readonly ConditionalWeakTable<object, MapDepthSnapshot> DepthTargets = new();
        private sealed class DepthFrame
        {
            internal int Boundary;
            internal bool Splitting;
            internal GpuTextureAllocation Image;
        }
        private static readonly ConditionalWeakTable<MeshDrawFrame, DepthFrame> DepthFrames = new();
        private static string pendingDepthWarning;
        private static readonly HashSet<string> DepthWarnings = new();

        internal static void Capture(MeshDrawFrame frame)
        {
            string warning = System.Threading.Interlocked.Exchange(ref pendingDepthWarning, null);
            if (warning != null && DepthWarnings.Add(warning))
                Verse.Log.Warning("[RimUnity] 地图深度快照回退到 Y=0 地表：" + warning);
            if (!Material.HasMapDepth) return;
            if (RimUnityMod.Bloom?.mapDepthEnabled == false)
            {
                if (Diagnostics.RenderDebugReport.Collecting)
                    Diagnostics.RenderDebugReport.Stage("MapDepth", $"frame={frame.FrameNumber}; ground=disabled");
                return;
            }
            if (!MapDepthSnapshot.Needed(frame.Draws) && !MapDepthSnapshot.Needed(frame.PersistentDraws)) return;
            if (frame.PreserveSceneColor)
            {
                if (Diagnostics.RenderDebugReport.Collecting)
                    Diagnostics.RenderDebugReport.Stage("MapDepth", $"frame={frame.FrameNumber}; ground=preserved background");
                return;
            }
            DepthFrames.Add(frame, new DepthFrame { Boundary = SelectBoundary(frame) });
        }

        //若到下一个宿主抓屏点之前没有任何绘制，直接复用其分段。不能跨过深度写入或读取者。
        private static int SelectBoundary(MeshDrawFrame frame)
        {
            const int start = MapDepthSnapshot.Boundary;
            if (frame.SceneGrabs == null) return start;
            for (int i = 0; i < frame.SceneGrabs.Count; i++)
            {
                int next = frame.SceneGrabs[i].Queue;
                if (next < start) continue;
                if (next == start) return start;
                foreach (var draw in frame.Draws)
                    if (draw.RenderQueue >= start && draw.RenderQueue < next) return start;
                foreach (var draw in frame.PersistentDraws)
                    if (draw.RenderQueue >= start && draw.RenderQueue < next) return start;
                return next;
            }
            return start;
        }

        internal static bool Intermediate(MeshDrawFrame frame)
            => DepthFrames.TryGetValue(frame, out var depth) && depth.Splitting;

        internal static bool Prepare(object owner, object scenes, in FrameContext ctx, MeshDrawFrame meshFrame,
            ref PassAttachment attachment, ref bool clear, ref int queueMin, int queueMax)
        {
            if (!DepthFrames.TryGetValue(meshFrame, out var depthFrame))
            {
                //clear 只在地图首段为真，不能把同帧的多个宿主抓屏误计为多帧。
                if (clear && DepthTargets.TryGetValue(owner, out var idle) && idle.Idle())
                {
                    Release(owner);
                    if (Diagnostics.RenderDebugReport.Collecting)
                        Diagnostics.RenderDebugReport.Stage("MapDepth", $"frame={meshFrame.FrameNumber}; retired=idle");
                }
                return false;
            }
            int boundary = depthFrame.Boundary;
            if (queueMax > boundary)
            {
                if (queueMin <= boundary)
                {
                    var load = LoadAttachment(scenes);
                    string failure = null;
                    if (load == null || ctx.SampleCount != VkSampleCountFlags._1Bit)
                        failure = $"缺少可加载附件或采样数不支持 ({ctx.SampleCount})";
                    else
                    {
                        //宿主已有 3000 切片时直接复用。否则先完整录制前半段（含 HDR Postfix），
                        //再用 Load 恢复颜色、深度和模板。不要为深度插入额外的颜色 Grab。
                        if (queueMin < boundary)
                        {
                            depthFrame.Splitting = true;
                            try { RecordSlice.Invoke(owner, new object[] { ctx, meshFrame, attachment, clear, queueMin, boundary }); }
                            finally { depthFrame.Splitting = false; }
                            attachment = load;
                            clear = false;
                            queueMin = boundary;
                        }
                        var target = DepthTargets.GetValue(owner, _ => new MapDepthSnapshot());
                        depthFrame.Image = target.Capture(ctx.CommandBuffer, Current(scenes, ctx.SubmissionFrameIndex), out failure);
                    }
                    if (failure != null) System.Threading.Interlocked.Exchange(ref pendingDepthWarning, failure);
                    if (Diagnostics.RenderDebugReport.Collecting)
                        Diagnostics.RenderDebugReport.Stage("MapDepth", $"frame={meshFrame.FrameNumber}; slot={ctx.SubmissionFrameIndex}; " +
                            (failure == null ? $"snapshot={depthFrame.Image.Format}; queue={boundary}" : "ground=" + failure));
                }
                if (depthFrame.Image != null)
                {
                    Material.MapDepth.Texture.GpuResource = depthFrame.Image;
                    return true;
                }
            }
            return false;
        }

        internal static void Unbind() => Material.MapDepth.Texture.GpuResource = null;
        internal static void ReleaseFrame(MeshDrawFrame frame) => DepthFrames.Remove(frame);
        internal static void Release(object owner)
        {
            if (!DepthTargets.TryGetValue(owner, out var depth)) return;
            depth.Dispose();
            DepthTargets.Remove(owner);
        }
    }
}
