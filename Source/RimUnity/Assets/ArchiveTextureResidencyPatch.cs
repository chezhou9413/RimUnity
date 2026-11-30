using HarmonyLib;

namespace RimUnity.Assets;

//宿主负责选择预算驱逐候选；不可读归档纹理没有 SourcePath，改由已登记的流恢复。
[HarmonyPatch(typeof(Waylith.Rendering.Texture2D), "TryEvictForResidency")]
internal static class ArchiveTextureResidencyPatch
{
    [HarmonyPostfix]
    private static void Postfix(Waylith.Rendering.Texture2D __instance, ref bool __result)
    {
        if (__result || __instance is not Texture2D.FileTexture { CanEvictFromArchive: true } texture) return;
        texture.Evict();
        __result = true;
    }
}
