using System;
using System.Text.RegularExpressions;

namespace RimUnity.Rendering;

//协议 1 已发布的程序保留完整地表函数。仅增强可识别的片元入口，旧程序不必重导。
internal static class MapDepthShader
{
    internal const string Ground = "软粒子深度使用世界 Y=0 地表；不包含建筑、模型或其他粒子的遮挡。";

    internal static string Upgrade(string vertex, string fragment)
    {
        const string helper = @"\bfloat\s+RU_GroundDepth(?:_\d+)?\s*\(\s*vec2\s+(\w+)\s*\)\s*\{";
        var matches = Regex.Matches(fragment, helper);
        if (matches.Count != 1 || vertex.Contains("RU_GroundDepth", StringComparison.Ordinal)
            || fragment.Contains(Material.MapDepthProperty, StringComparison.Ordinal)) return null;
        var used = ShaderBindingValidation.Read(vertex, "顶点");
        var frag = ShaderBindingValidation.Read(fragment, "片元");
        int binding = 1;
        while (used.ContainsKey($"set 2/binding {binding}") || frag.ContainsKey($"set 2/binding {binding}")) binding++;
        var match = matches[0];
        //正高度 Vulkan 视口，ComputeScreenPos 已是实际裁剪空间。直接读取原始反向 Z。
        //地形不写深度，清屏值 0 或宿主的单像素占位纹理继续走下方地表解析。
        string prefix = $$"""
            layout(set = 2, binding = {{binding}}) uniform sampler2D {{Material.MapDepthProperty}}; // @default = black
            {{match.Value}}
                ivec2 ruSize = textureSize({{Material.MapDepthProperty}}, 0);
                if (all(greaterThan(ruSize, ivec2(1))))
                {
                    ivec2 ruPixel = ivec2(clamp({{match.Groups[1].Value}}, 0.0, 1.0) * vec2(ruSize));
                    float ruZ = texelFetch({{Material.MapDepthProperty}}, min(ruPixel, ruSize - 1), 0).r;
                    if (ruZ > 0.0) return ruZ;
                }
            """;
        return fragment.Remove(match.Index, match.Length).Insert(match.Index, prefix + "\n");
    }
}
