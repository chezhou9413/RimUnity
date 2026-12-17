# 自定义 Shader 导出

[简体中文](CustomShaderConversion.md) | [English](../en/CustomShaderConversion.md)

## 在 Unity 中导出

1. 在 RimUnity 构建管理器的「构建设置」中设置 RimWorld 安装目录与 `RimUnity.ShaderTool.exe` 路径。
2. 将材质用于 Prefab，或作为独立资源导出。
3. 地图材质使用默认配置；用于 IMGUI 的独立材质设置 `ExportRequest.ui = true`。
4. 随内容模组发布清单及全部 Shader、材质和纹理依赖。

导出器自动收集材质参数、纹理与绘制状态，无需逐个手写 ShaderDef。自定义 Shader 需要项目中可读取的源码。

## Shader 编写范围

使用显式顶点／片元程序，可以编写 UV 动画、遮罩、溶解、顶点色、时间动画和纹理采样。

- 属性：Float、Range、Int／Integer、Color、Vector、纹理。
- 状态：Blend、BlendOp、Cull、ZTest、ZWrite、ZClip、AlphaToMask、ColorMask、Offset、Stencil、Tags。
- 关键字：shader_feature／multi_compile 的普通、local 与 fragment 组，同组只选择一个关键字。
- 常用变换：UnityObjectToClipPos、TransformObjectToHClip、TransformObjectToWorld、TransformWorldToHClip、TRANSFORM_TEX。
- UI：UnityGet2DClipping。
- 采样：tex2D／lod／bias／proj／grad，以及 URP 的 TEXTURE2D、SAMPLER、SAMPLE_TEXTURE2D／LOD／BIAS。

可使用相对路径 include，以及 UnityCG、UnityShaderVariables、UnityUI 和部分 URP Core／SpaceTransforms 接口；不支持完整 Unity 渲染管线库。

世界材质可导出受支持的多个颜色 Pass。Surface 支持转换器接受的 Unlit、Standard 与三参数自定义 Lighting 写法；内置 `Standard`、`Particles/Standard Surface` 使用随导出器提供的表面程序。支持范围不等同完整 Unity 渲染管线，其他不支持的语法、宏或布局会在导出时报告具体位置。

地图世界材质在队列 3000 及以后可通过受支持的 `_CameraDepthTexture` 片元采样读取场景深度。运行时识别协议 1 的地表采样函数，按需在队列 3000 前复制一次深度。原生、Legacy 和 Experiment 共用该边界。只有此前实际写入深度的几何体会出现在快照中，包括队列 2900 的 Cutout 通过裁剪的像素。未写入的像素、较早的队列、离屏预览及保留背景的绘制沿用 Y=0 地表。渲染诊断中的 `MapDepth` 记录快照格式、提交槽或回退原因。

在地图渲染设置中关闭“特效使用地图深度”即可独立切换到地平面，不影响 HDR 和 Bloom。每个地图绘制通道在同一图形队列上复用一张快照。连续 180 个无需求的地图帧后，运行时将其交给宿主延迟释放。若队列 3000 到下一个抓屏点之间没有绘制，运行时直接复用该抓屏点的分段。

UI 顶点使用屏幕坐标，不提供对象模型矩阵。世界 Shader 在片元阶段需要的对象或相机计算结果应通过顶点 varying 传递。

UI 遮罩绑定在顶点和片元资源合并后统一分配，包含仅在顶点阶段采样的 VAT／VTO 贴图。导出与运行时加载都会拒绝同一阶段重复的 set／binding，以及跨阶段不一致的描述符类型；旧错误资源需要重新导出。

宿主单材质最多容纳 16 张贴图。自定义程序用满这些槽位时，遮罩改用每像素一字节的透明度存储缓冲，保留原有过滤、环绕、九宫格与矩形裁剪。只有实际使用 Mask 时才生成缓冲，静态图集复用到内容变化或画布关闭；生成时需要 GPU 回读，动态遮罩频繁变化仍可能产生同步开销。

## 离屏预制体与阴影

- Prefab 中带 `targetTexture` 的 Camera 可导出到 RimUnity，由宿主离屏绘制服务生成 RenderTexture，再供预制体材质采样。目前要求二维颜色附件、SolidColor 清屏，不支持 Mip 与随机写入。
- 单采样纹理按原尺寸绘制；4× MSAA 资源以宽高各两倍的超采样附件绘制，再线性缩小到原尺寸。这不是硬件 MSAA，显存占用和边缘结果可能不同。
- 离屏预制体可使用同一根对象中的一个 Directional Light；地图表面材质使用地图日月光照。
- MeshRenderer 可保留投影与接收阴影设置。ShadowCaster 导出保留受支持的顶点与裁切程序，Surface 材质使用 RimUnity 的方向光深度图接收阴影。不支持双面投影；阴影不会自动投射到未接入该采样程序的原版地图材质上。
- 这些能力已用于渡鸦的水流、离屏魔方及四种剑特效导出。导出与静态引用校验不代表已经验证游戏内画面，也不保证与 Unity 原场景逐像素一致。

## 参数使用

脚本使用原材质的属性名，例如 `_MainTex`、`_Color`。纹理变换通过 `SetTextureScale`、`SetTextureOffset` 设置，或以 `(scale.x, scale.y, offset.x, offset.y)` 写入 `_MainTex_ST`。

全局 `float4` 数组可以与普通向量合并声明，例如 `float4 _Color, _Hits[4];`。每次绘制的数组参数使用 `MaterialPropertyBlock.SetVectorArray`；设置、复制及绘制提交都保留独立数据，复用属性块不会覆盖已排队实例的受击参数。

时间动画可使用 `_Time`、`_SinTime`、`_CosTime` 和 `unity_DeltaTime`。颜色设置见 [颜色与 Bloom](ColorAndBloom.md)。

## 数学函数兼容

ShaderLab 与命令行 HLSL 转换共用数学兼容处理，作用于 Slang 生成的 GLSL：

- `pow(x, n)` 的常量正整数指数 2～64 使用乘法展开，支持标量与各分量指数一致的向量。底数只求值一次，负底数按整数幂计算。HLSL 本身不保证负底数 `pow` 得到有效值；此兼容处理记录在命令行诊断中，旧清单中的对应说明在游戏中作为普通日志输出。
- `smoothstep(low, high, x)` 使用 `t = clamp((x-low)/(high-low), 0, 1)` 和 `t*t*(3-2*t)`，保留 HLSL 的反向渐变公式，支持浮点标量与向量。边界相等时逐分量使用 `step(low, x)` 硬切，不执行零除。
- 不对其他 `pow` 自动加绝对值或截断。分数幂、动态指数、不同分量指数仍需作者保证输入有效。此处理不承诺覆盖所有 Unity/Cg 数学差异。

已有导出 GLSL 必须用更新后的转换器重新导出，更新游戏中的 RimUnity DLL 不会自动改写这些资源。

阴影 Pass 写出深度，不报告颜色混合差异。屏幕 UI 在宿主中使用 Gamma 混合，其 Linear 计算与输出编码说明保留为普通日志；这不表示 UI 获得了线性 HDR 合成。未知近似和旧版 `smoothstep` 的除零风险仍输出警告。

## 命令行

需要单独转换 Shader 文件时：

```powershell
& .\Tools\bin\ShaderTool\RimUnity.ShaderTool.exe '<RimWorld目录>' shaderlab '<源文件.shader>' '<输出目录>' world 'KEYWORD_A,KEYWORD_B'
```

界面程序将 `world` 改为 `ui`。输出包含 `shader.json`、`shader.vert.glsl`、`shader.frag.glsl` 和用于定位错误的 `shader.hlsl`。游戏资源应通过 Unity 导出器生成完整清单。

## 导出错误

根据诊断检查 Shader 源码、include 路径、关键字组合、材质状态和目标游戏目录。转换失败不会发布该批次的成功清单。不要用缺失 Shader 的材质替代失败资源。
