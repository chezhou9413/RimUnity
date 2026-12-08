# RimUnity

[简体中文](README.md) | [English](README.en.md)

![RimUnity](Docs/Images/RimUnity-Cover.png)

RimUnity 是面向 RimWorld 1.7 的 Unity 资源导出与运行框架。在 Unity 中制作预制体、粒子、材质、UI 和模型，导出明文资源与依赖，再由游戏的 Waylith 引擎加载和运行。框架提供熟悉的 GameObject、Transform、MonoBehaviour 等接口，让资源制作与模组代码衔接起来。具体功能见[支持范围与限制](Docs/zh-CN/Status.md)。

## 快速开始

**当前源码版本为 0.1.28。已发布的独立模组、内置运行时和 Unity 导出工具见 [Releases](https://github.com/chezhou9413/RimUnity/releases)。**

0.1.28 支持将资源打包为单个 `catalog.zip`，支持从模组目录加载内置运行时，修复切换语言后的资源和脚本重载，并优化粒子拖尾。

| 接入方式 | 使用方法 |
| --- | --- |
| 独立前置 | 玩家启用 Harmony、RimUnity 和内容模组；所有内容共用独立前置。 |
| 内置运行时 | 纯资源模组将 `RimUnity.Embedded.dll` 放在 `Assemblies/` 内，并将 `RimUnityRuntime/` 放在 `Assemblies/` 旁。C# 内容模组通过包内 `.targets` 发布延迟脚本。见[内置接入指南](Docs/zh-CN/EmbeddedRuntime.md)。 |

**两种方式均需要 Harmony。** 从 0.1.13 起，独立版恢复提前加载，以兼容已有普通 DLL 模组；启用时固定使用独立版，内容模组应在它之后加载。未启用独立版时，选择满足内容要求的最高兼容内置版本。`References` 仅用于编译，不能额外复制到模组。没有联网检测或自动更新，支持离线游玩。

RimUnity 基于 Waylith 提供兼容接口，**不包含、也不另行加载真正的 Unity 引擎**。本版功能变化详见[更新说明](Docs/zh-CN/Release-0.1.28.md)。

只玩模组的玩家安装 Harmony、RimUnity 和对应内容模组即可，不需要 Unity 编辑器。制作资源的作者请先阅读[导出工具安装与第一次导出](Docs/zh-CN/ExporterSetup.md)。

玩家请下载独立模组 ZIP，解压到游戏 `Mods`；其中包含 Core、主运行时和 Spine。源码仓库需先构建，完整发行包无需自行编译。

1. 在 RimWorld 中安装并启用 Harmony 和 RimUnity。
2. 在 Unity 2022.3 的 Package Manager 中选择 **Add package from disk**，安装 `UnityPackage/package.json`，也可以安装发布的 UPM TGZ。支持 Built-in 与 URP 14 的指定功能。
3. 制作 Prefab，通过 `RimUnity → 明文资源构建管理器` 导出到内容模组目录。
4. 游戏侧使用 .NET 10，引用 `RimUnity.Core.dll`、`RimUnity.dll` 和所需游戏程序集。

```csharp
var template = RimUnity.Assets.PrefabLoader.Load(contentMod, "Effects/BasicBurst");
var instance = RimUnity.Object.Instantiate(template);
instance.transform.position = new RimUnity.Vector3(x, y, z);
```

`contentMod` 是资源所属模组。导出资源位于该模组的 `1.7/Data/RimUnity`，加载时使用导出窗口中填写的逻辑路径。

## 使用 Dubs Performance Analyzer 分析 CPU 耗时

在 RimWorld 1.7 启用 Steam 版 **Dubs Performance Analyzer** 和 RimUnity，重启游戏，在分析器的 **Modder（模组作者）** 页选择 `RimUnity主循环` 或 `RimUnityHDR与Bloom收集`。复现卡顿后暂停采样。对比 HDR 关闭、Legacy 和 Experiment 时，使用相同地图、视角和 Bloom 设置。

`RimUnityHDR快照细项` 可查看绘制筛选、材质绑定刷新、命令复制和工作区回收。`RimUnityHDR与后处理录制` 统计录制渲染指令的 CPU 时间。父方法耗时已包含子方法。`RimUnityHDR快照细项` 和 `RimUnity逐粒子细项` 可能增加测量开销，适合短时间采样。

独立模组包会将 `Analyzer.xml` 放在模组根目录。仅使用内置运行时的模组列表需要启用开发用模组 **RimUnity DPA Profiles**，由它在运行时载入后注册采样项。DPA 会跳过当前 RimUnity 版本没有的方法，因此不同版本显示的采样项会有差异。 [内置运行时的采样模组构建方法](Tools/DpaProfilerMod/README.md)

## 从源码构建

只使用框架或安装发行版时无需编译。修改框架源码则需要 RimWorld 1.7 安装目录、Harmony 的 `0Harmony.dll` 和 .NET 10 SDK。

| 操作 | Windows（CMD / PowerShell） | Linux / macOS（终端） |
| --- | --- | --- |
| 构建全部产物 | `.\build.cmd` | `sh ./build.sh` |
| 同步修改过的文档 | `.\build.cmd docs` | `sh ./build.sh docs` |
| 打包已有产物 | `.\build.cmd pack` | `sh ./build.sh pack` |
| 查看参数 | `.\build.cmd --help` | `sh ./build.sh --help` |

常用构建和打包只依赖 **.NET 10 SDK**，不需要 PowerShell、Python 或全局环境变量。入口读取 Steam 的安装位置与库清单，查找 RimWorld 1.7 和 Harmony。构建输出位于 `1.7/Assemblies`、`artifacts/Embedded`、`Tools/bin/ShaderTool`；打包输出位于 `artifacts`，不部署或启动游戏。

非 Steam 安装或同时存在多个副本时，传 `--game "游戏程序集目录" --harmony "0Harmony.dll 路径"`。也可把 `build.example.json` 复制成 `build.local.json`，填入 `game` / `harmony` 后一直使用；该文件已被 Git 忽略。路径优先级为：命令参数 → 本地配置 → 已有 `RIMWORLD_DIR` / `HARMONY_PATH` → Steam 自动发现。配置文件中的相对路径以仓库为基准，命令参数以当前终端目录为基准。找不到或有多个候选时会明确报错，不会选用某位开发者的私有目录。

`Tools/` 中的 PowerShell 脚本保留给已有 CI、专项验证和部署流程，日常构建无需逐个寻找或运行。构建入口支持三种桌面系统；游戏渲染和 Unity 导出工具的原生依赖仍需在对应平台单独验证。详细入口、可选工具和直接使用 `dotnet build` 的方式见[工作流](Docs/zh-CN/Workflow.md)与 [Tools 索引](Tools/README.md)。

## 使用文档

Unity 内可打开 **RimUnity → 百科全书**：按主题整理的离线说明书、全文搜索，以及以下文档和 README 原文。导出扩展见[导出前后处理](Docs/zh-CN/ExportProcessors.md)。

- [快速开始](Docs/zh-CN/QuickStart.md)
- [内置运行时接入](Docs/zh-CN/EmbeddedRuntime.md)
- [导出工具安装与第一次导出](Docs/zh-CN/ExporterSetup.md)
- [API 快速接入](Docs/zh-CN/ApiQuickStart.md)
- [MonoBehaviour 与常用方法](Docs/zh-CN/MonoBehaviour.md)
- [类型与脚本用法](Docs/zh-CN/Usage.md)
- [资源载入与目录约定](Docs/zh-CN/ResourceLoading.md)
- [制作、导出与发布工作流](Docs/zh-CN/Workflow.md)
- [Unity 明文资源构建管理器](Docs/zh-CN/Publishing.md)
- [粒子导出与使用](Docs/zh-CN/ParticleQuickStart.md) · [粒子模块](Docs/zh-CN/ParticleExpansion.md)
- [自定义 Shader](Docs/zh-CN/CustomShaderConversion.md) · [IMGUI 材质](Docs/zh-CN/ImmediateUI.md)
- [颜色与 Bloom](Docs/zh-CN/ColorAndBloom.md)
- [Clip 屏幕后处理](Docs/zh-CN/ScreenEfx.md)
- [支持范围与限制](Docs/zh-CN/Status.md)
- [内置 Defs](Docs/zh-CN/Defs.md) · [Shader 目录](Docs/zh-CN/Shaders.md)

## 许可

贡献者：chezhou9413、keeptpa、Karl-441。欢迎新的维护者、贡献者和内容 Mod 作者加入我们！[GitHub 仓库](https://github.com/chezhou9413/RimUnity) · [Steam 创意工坊](https://steamcommunity.com/sharedfiles/filedetails/?id=3819570122)。

本项目使用 [MIT 许可证](LICENSE)。第三方许可见 [版权声明](ThirdParty/NOTICE.md)。内容模组的美术、字体和其他资源按各自许可证分发。
