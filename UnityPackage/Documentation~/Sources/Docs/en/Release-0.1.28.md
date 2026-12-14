# 0.1.28 Release Notes

- The Unity exporter and `ResourcePacker --catalog-zip` can publish assets as one `catalog.zip`. The game reads textures, audio, video and shaders directly from the archive on demand.
- The embedded runtime can load directly from a mod directory. Changing the game language restores mounted resources and deferred scripts. Mods using the new embedded package should ship both `1.7/Assemblies/RimUnity.Embedded.dll` and `1.7/RimUnityRuntime/`.
- Reduced the cost of particle simulation, trail geometry updates and mesh bounds calculation. Spike diagnostics now attribute timings to the frame actually processed by the render thread.
- Fixed duplicate render feature registration, clicks passing through UGUI windows and incorrect window focus. Also fixed nested prefab cloning, layout updates, texture mipmap caching and TMP rich-text opacity.
