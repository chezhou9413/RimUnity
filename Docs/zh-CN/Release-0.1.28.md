# 0.1.28 更新说明

- Unity 导出窗口和 `ResourcePacker --catalog-zip` 支持把资源发布为一个 `catalog.zip`。游戏可直接从归档按需加载贴图、音频、视频和 Shader。
- 内置运行时可以从模组目录直接加载，切换游戏语言后会重新挂载资源并恢复延迟加载的脚本。使用新版内置包的模组请同时分发 `1.7/Assemblies/RimUnity.Embedded.dll` 和 `1.7/RimUnityRuntime/`。
- 优化粒子模拟、拖尾几何更新和网格包围盒计算。卡顿诊断按渲染线程实际处理的帧记录耗时。
- 修复渲染扩展重复注册、UGUI 鼠标穿透和窗口焦点异常，以及多层预制体克隆、布局同步、贴图 Mipmap 缓存和 TMP 富文本透明度问题。
