# Exporting custom shaders

[简体中文](../zh-CN/CustomShaderConversion.md) | [English](CustomShaderConversion.md)

## Export from Unity

1. Configure the RimWorld installation and `RimUnity.ShaderTool.exe` paths in the RimUnity build manager settings.
2. Use the material on a prefab, or export it as a standalone asset.
3. Use the default configuration for map materials. Set `ExportRequest.ui = true` for standalone materials intended for IMGUI.
4. Distribute the catalog and all shader, material and texture dependencies with your content mod.

The exporter collects material parameters, textures and render states automatically. There is no need to write a ShaderDef for each material. Custom shaders require readable source files in the project.

## Supported shader authoring

Use explicit vertex/fragment programs for UV animation, masks, dissolves, vertex colors, time-based animation and texture sampling.

- Properties: Float, Range, Int/Integer, Color, Vector and textures.
- States: Blend, BlendOp, Cull, ZTest, ZWrite, ZClip, AlphaToMask, ColorMask, Offset, Stencil and Tags.
- Keywords: regular, local and fragment groups in shader_feature/multi_compile, with one selected keyword per group.
- Common transforms: UnityObjectToClipPos, TransformObjectToHClip, TransformObjectToWorld, TransformWorldToHClip and TRANSFORM_TEX.
- UI: UnityGet2DClipping.
- Sampling: tex2D/lod/bias/proj/grad and URP TEXTURE2D, SAMPLER, SAMPLE_TEXTURE2D/LOD/BIAS.

Relative includes, UnityCG, UnityShaderVariables, UnityUI and selected URP Core/SpaceTransforms interfaces are supported. The complete Unity render pipeline libraries are not.

World materials can export supported multiple color passes. Unlit Surface support is limited to forms accepted by the converter. Custom multipass UI, Shader Graph and the complete lighting/shadow pipeline are unsupported. Other unsupported syntax, macros or layouts are reported with their locations during export.

Supported world fragment shaders using `_CameraDepthTexture` can read map depth at queues 3000 and above. The runtime recognizes the protocol 1 ground helper and takes one snapshot on demand before queue 3000 in native, Legacy and Experiment modes. It includes earlier depth writes such as surviving Cutout pixels at queue 2900. Unwritten pixels, earlier queues, offscreen previews and preserved backgrounds use the Y=0 ground plane. The `MapDepth` render trace reports the format and submission slot or the fallback reason.

Turn off “Use map depth for effects” in map rendering settings for ground-only sampling independent of HDR and Bloom. Each map pass reuses a single snapshot on the graphics queue and schedules deferred disposal after 180 idle map frames. If no draw intervenes, the next scene grab provides the queue boundary.

UI vertices use screen coordinates and have no object model matrix. For world shaders, pass object- or camera-dependent results needed by the fragment stage through vertex varyings.

## Working with parameters

Use the original material property names in scripts, such as `_MainTex` and `_Color`. Set texture transforms with `SetTextureScale` and `SetTextureOffset`, or write `(scale.x, scale.y, offset.x, offset.y)` to `_MainTex_ST`.

Time-based animation can use `_Time`, `_SinTime`, `_CosTime` and `unity_DeltaTime`. See [color and Bloom](ColorAndBloom.md) for color handling.

## Math compatibility

ShaderLab and command-line HLSL conversion share a pass over Slang-generated GLSL:

- Constant positive integer powers from 2 through 64 use multiplication, evaluating the base once. Scalars and vectors with a uniform exponent are supported. Negative bases follow integer-power arithmetic as an explicit compatibility extension; HLSL itself does not guarantee valid negative-base `pow` results. The converter reports this in console diagnostics. Legacy manifest notices appear as informational game logs.
- `smoothstep` uses the HLSL saturated Hermite formula, including reversed edges, for float scalars and vectors. Equal edges use `step(low, x)` independently for each component without dividing by zero.
- Other powers remain unchanged. Fractional, dynamic or differing vector exponents require valid inputs; the converter does not silently add absolute values or clamps.

Re-export existing GLSL with the updated tool. Updating the runtime DLL alone does not rewrite previously exported shaders.

Shadow passes output depth and do not report color blending differences. Screen UI uses the host's Gamma blending; its Linear computation and output encoding notice remains informational. This does not provide linear HDR UI compositing. Unknown approximations and the division-by-zero risk in older `smoothstep` exports still produce warnings.

## Command line

To convert a shader file separately:

```powershell
& .\Tools\bin\ShaderTool\RimUnity.ShaderTool.exe '<RimWorldDirectory>' shaderlab '<Source.shader>' '<OutputDirectory>' world 'KEYWORD_A,KEYWORD_B'
```

Replace `world` with `ui` for interface programs. Output includes `shader.json`, `shader.vert.glsl`, `shader.frag.glsl` and `shader.hlsl` for diagnostics. Use the Unity exporter to generate a complete catalog for game assets.

## Export errors

Use diagnostics to check shader source, include paths, keyword combinations, material states and the target game directory. Conversion failure does not publish a successful catalog for that transaction. Do not replace a failed asset with a material whose shader is missing.
