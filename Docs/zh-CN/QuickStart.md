# 快速开始

[简体中文](QuickStart.md) | [English](../en/QuickStart.md)

普通玩家只需安装游戏侧前置和内容模组。下面面向模组作者；第一次使用请先看[导出工具安装与第一次导出](ExporterSetup.md)，了解应下载的文件、Package Manager 安装入口及工具路径设置。

1. 构建并安装 RimUnity，在游戏中启用 Harmony 与 RimUnity。
2. 在 Unity 2022.3 的 Package Manager 中安装 `UnityPackage/package.json` 或发布的 UPM TGZ。
3. 在自己的 Unity 工程制作 Prefab。目标内容模组应具备有效 `About/About.xml`，并声明 RimUnity 依赖和加载顺序。
4. 打开 `RimUnity → 明文资源构建管理器`，在「构建设置」指定内容仓库、AB 标签对应的目标 Mod、`RimUnity.ShaderTool.exe` 和本机 RimWorld 安装目录。
5. 将 Prefab 加入对应的 AB 分组，选中后点击「导出选中」。从清单读取生成的逻辑路径。
6. 游戏端用 `PrefabLoader.Load(contentMod, logicalPath)` 获取模板，再通过 `RimUnity.Object.Instantiate` 创建实例。

资源清单与依赖位于使用方模组的 `1.7/Data/RimUnity`。发布内容模组时应包含清单引用的全部文件；不要将资源放入 RimUnity 框架目录。

API 用法见 [类型与脚本用法](Usage.md) 与 [粒子快速开始](ParticleQuickStart.md)。
