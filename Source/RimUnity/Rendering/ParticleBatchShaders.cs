using System;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Waylith.Rendering;
using NativeShader = Waylith.Rendering.Shader;

namespace RimUnity.Rendering;

//只对已检查过完整程序的 Shader 合并世界空间几何，未知宿主程序保持原提交方式。
internal static class ParticleBatchShaders
{
    internal enum Eligibility { Supported, MultiplePasses, UnknownShader, UnsafeShader }
    private sealed record Support(bool Allowed, MaterialLayout CoreLayout = null);
    private static readonly ConditionalWeakTable<NativeShader, Support> shaders = new();
    private static readonly string[] drawBuiltins =
    {
        "gl_VertexID", "gl_VertexIndex", "gl_InstanceID", "gl_InstanceIndex", "gl_PrimitiveID",
        "gl_DrawID", "gl_BaseVertex", "gl_BaseInstance", "gl_Subgroup", "subgroup", "##", "atomic", "imageAtomic", "imageStore", "subpassLoad"
    };

    //编号和存储缓冲可能依赖原始 Draw 边界，不能因减少提交而改变其语义。
    internal static void Register(NativeShader shader, string vertex, string fragment)
    {
        if (shaders.TryGetValue(shader, out _)) return;
        shaders.Add(shader, new Support(SafeProgram(shader, vertex, fragment)));
    }

    private static bool SafeProgram(NativeShader shader, string vertex, string fragment)
    {
        if (shader.MaterialLayout.StorageBufferSlots.Length != 0 || shader.SceneGrab != null) return false;
        if (Regex.IsMatch(vertex, @"(?m)^\s*#\s*include\b") || Regex.IsMatch(fragment, @"(?m)^\s*#\s*include\b")) return false;
        foreach (string token in drawBuiltins)
            if (vertex.Contains(token, StringComparison.Ordinal) || fragment.Contains(token, StringComparison.Ordinal)) return false;
        return true;
    }

    // 在宿主完成 Def 加载后登记原生对象，兼容直接通过 FromEngineShader 创建的材质。
    internal static void RegisterCoreEffects()
    {
        foreach (var def in Verse.DefDatabase<Verse.ShaderDef>.AllDefsListForReading)
        {
            string key = def.defName;
            if (def.modContentPack?.IsCoreMod != true || !(key.StartsWith("Mote", StringComparison.Ordinal)
                || key is "Transparent" or "TransparentPostLight" or "Cutout")) continue;
            if (!ShaderRegistry.TryResolve(key, out var shader) || shader.Key != key || shaders.TryGetValue(shader, out _)) continue;
            try
            {
                if (shader.HasErrors || shader.PrecompiledStages != null || shader.Keywords.Length != 0 || shader.SceneGrab != null) continue;
                string vertex = ShaderSourceLoader.ReadShaderSource(shader.VertexShaderFileName);
                string fragment = ShaderSourceLoader.ReadShaderSource(shader.FragmentShaderFileName);
                bool allowed = SafeProgram(shader, vertex, fragment) || VerifiedInstanceProgram(key, vertex, fragment);
                shaders.Add(shader, new Support(allowed, shader.MaterialLayout));
            }
            catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                Verse.Log.Warning($"[RimUnity] 无法检查原版 Shader {key}，保留独立绘制。{error.Message}");
            }
        }
    }

    // 1.7.5028 的这三个程序仅在 INSTANCED 分支使用实例索引和存储缓冲。
    // 只豁免已审核的完整展开源码对，更新或覆盖后的程序必须重新审核。
    private static bool VerifiedInstanceProgram(string key, string vertex, string fragment)
    {
        string expected = key switch
        {
            "MoteGlow" => "61372E6C3AB95CCA08BB9C0A7022542AF8D5AC2B69755CFE17F01868AF3335AA",
            "Mote" => "8CBCF68ED838F93B4B0B3BCD4BF2D307B410998D9BF84D12248FD531E0F9A75E",
            "Transparent" => "8CAC133E018EC5C66CD5860610C4A5A30F623F4965BDCDB8E5FB90B536E60AC5",
            _ => null
        };
        if (expected == null) return false;
        string pair = vertex.ReplaceLineEndings("\n") + "\0" + fragment.ReplaceLineEndings("\n");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pair))) == expected;
    }

    //内置映射只在加载阶段读取源码，不在逐帧绘制中做磁盘访问。
    internal static void RegisterMapped(NativeShader shader)
    {
        if (shaders.TryGetValue(shader, out _) || !shader.Key.StartsWith("RimUnity_", StringComparison.Ordinal)) return;
        Register(shader, ShaderSourceLoader.ReadShaderSource(shader.VertexShaderFileName), ShaderSourceLoader.ReadShaderSource(shader.FragmentShaderFileName));
    }

    //多 Pass 保留原来的逐对象 Pass 顺序；实例参数和 UI 遮罩在提交处另外隔离。
    internal static Eligibility Check(Material material)
    {
        if (material.passCount != 1) return Eligibility.MultiplePasses;
        var shader = material.shader.EngineShader;
        if (!shaders.TryGetValue(shader, out var support)) return Eligibility.UnknownShader;
        if (support.CoreLayout != null && (!ReferenceEquals(shader.MaterialLayout, support.CoreLayout)
            || material.enableInstancing || shader.SceneGrab != null || shader.Keywords.Length != 0
            || shader.MaterialLayout.StorageBufferSlots.Length != 0 && material.engineMaterial.StorageArrays.Length != 0))
            return Eligibility.UnsafeShader;
        return support.Allowed ? Eligibility.Supported : Eligibility.UnsafeShader;
    }
    internal static bool Allows(Material material) => Check(material) == Eligibility.Supported;
}
