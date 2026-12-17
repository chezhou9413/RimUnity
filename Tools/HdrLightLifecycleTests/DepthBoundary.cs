using Waylith.Rendering;

namespace RimUnity.Rendering;

//These recording doubles have no sampled depth images. SceneColorTests exercises the real Vulkan path.
internal static partial class HdrMapHooks
{
    private static class Depth
    {
        internal static void Capture(MeshDrawFrame frame) { }
        internal static void ReleaseFrame(MeshDrawFrame frame) { }
        internal static void Release(object owner) { }
        internal static void Unbind() { }
        internal static bool Intermediate(MeshDrawFrame frame) => false;
        internal static bool Prepare(object owner, object scenes, in FrameContext ctx, MeshDrawFrame frame,
            ref PassAttachment attachment, ref bool clear, ref int min, int max) => false;
    }
}
