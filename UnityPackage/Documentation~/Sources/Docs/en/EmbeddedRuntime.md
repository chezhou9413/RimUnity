# Embedded runtime integration

The embedded package contains the same `RimUnity.Core`, `RimUnity` and `RimUnity.Spine` assemblies and public types as the standalone mod, plus all built-in Defs, GLSL, bilingual settings text and licenses. `RimUnity.Embedded.dll` selects and loads the runtime. The adjacent `RimUnityRuntime/` directory contains the runtime assemblies and resources.

The filename stays `RimUnity.Embedded.dll`. Its internal container assembly name includes a build hash so different versions can coexist during .NET discovery. Bootstrap state is shared process-wide; the three actual API assembly identities remain unchanged.

## Download and dependencies

Build the standalone and embedded release packages together with `Tools/Build.ps1`, then package with `Tools/Pack.ps1`. Keep `RimUnity.Embedded.dll`, `RimUnity.Embedded.targets`, `RimUnityRuntime/` and `References/` together when integrating.

Both integration modes require RimWorld 1.7 and Harmony. Declare `brrainz.harmony` as a dependency in the content mod's About.xml and load after it. Embedded mode does not require a mandatory `Chezhou.RimUnity` dependency. For a resource-only mod, copy the bootstrap into an active load folder's `Assemblies` and put `RimUnityRuntime/` alongside `Assemblies`. References are for compilation only.

## C# content mods

C# assemblies using embedded mode, including MonoBehaviour inheritance, Mod classes, fields and cross-assembly references, must participate. Since 0.1.13, ordinary DLL mods can continue depending on standalone `Chezhou.RimUnity` and loading after it; they need not migrate to `.rimunity`. **Copying the embedded DLL into an arbitrary existing C# mod is not sufficient.**

For a project at `MyMod/Source/MyMod/`, with the package extracted into `MyMod/Dependencies/RimUnity.Embedded/`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <RimUnityModDirectory>$(MSBuildProjectDirectory)/../..</RimUnityModDirectory>
  </PropertyGroup>
  <!--Reference required game assemblies with Private="false"; do not redistribute them.-->
  <Import Project="../../Dependencies/RimUnity.Embedded/RimUnity.Embedded.targets" />
</Project>
```

The import adds all three compile references. Regular DLL output remains in `bin/Release/net10.0/` for ProjectReference consumers; do not set OutputPath to the game's Assemblies folder. Building publishes:

```text
MyMod/1.7/
  Assemblies/
    RimUnity.Embedded.dll
    MyMod.rimunity
    MyMod.rimunity.json
  RimUnityRuntime/
    runtime.json
    Assemblies/
    Defs/
    Shaders/
    Languages/
```

The `.rimunity` file is the original content assembly with a different extension. Its JSON declares the protocol and minimum runtime version, defaulting to 0.1.9. Increase `RimUnityMinimumVersion` when using newer APIs; never declare less than your actual requirement. Every project depending on these deferred types must also import the targets and publish to its own mod. ProjectReference still uses the regular DLL output. Give different content assemblies distinct AssemblyName values.

When migrating, remove old content DLLs and loose RimUnity/Core/Spine DLLs from the deployment Assemblies folder first. The targets reject stale files without deleting them. Ordinary eagerly scanned DLLs must not reference deferred assemblies either.

## Selection and loading

Since 0.1.14, the provider is identified by the three loaded runtime assemblies and their shared owning content pack, with protocol and active resource folder validation. Package IDs, display names and Steam URLs are not required. Manager-renamed IDs remain supported; ambiguous ownership, mixed assemblies or missing resources report explicit errors.

1. Since 0.1.13, standalone `Chezhou.RimUnity` again provides ordinary runtime DLLs under `1.7/Assemblies`, loaded by the game before dependent C# type discovery. When enabled, standalone supplies DLLs, Defs and shaders; embedded payloads cannot replace it and are not read or mounted. Standalone must meet content version requirements; update it when it does not.
2. Without standalone, enabled mods' active load folders compete for the highest compatible embedded payload satisfying all deferred content requirements. For equal versions, the newest UTC `builtAtUtc` in `runtime.json` wins, followed by ascending ordinal payload hash. Different hashes only produce a warning; identical payloads run once. Missing timestamps rank oldest; malformed timestamps warn and rank as missing. Provider ties use package ID and normalized absolute path in ordinal order. Disabled mods, unrelated folders and network releases do not participate. A content mod carrying an embedded runtime cannot directly replace the standalone dependency required by ordinary DLL mods.
3. After the game's first Mod construction pass, the bootstrap runs before `LoadModXML`. It registers runtime assemblies and creates the runtime Mod, then loads deferred content assemblies, registers each with its own ModContentPack, clears type caches and constructs Mod instances only from those assemblies. It never reruns the global Mod factory or retries unrelated failed constructors. This scoped entry point takes precedence when older embedded bootstraps are also installed. Updated coordinators elect by descending revision, descending build time and ascending assembly identity, independently of construction order. Reentry or repeated XML calls cannot initialize twice.
4. The directory package loads in place from the selected mod's `RimUnityRuntime/` directory. The bootstrap checks the manifest and file hashes before attaching resources to that mod. Older ZIP packages are still supported and extract into `RimUnity/Embedded/<payload-SHA256>` under the game's user data directory when selected. Unreadable or incomplete candidates are reported and skipped. After the first runtime assembly starts loading, the runtime choice is final.

Content assets remain under their own `1.7/Data/RimUnity`. Continue passing the owning content mod to `PrefabLoader.Load(contentMod, path)`. Embedding does not merge or overwrite other mods' assets or change content Mod ownership. The Unity export workflow is unchanged; there is no additional export option.

Selection is entirely local, with no connectivity check, background download or automatic update. The Runtime settings page shows the active source, provider, resource location, hash and embedded copy count.

## Errors and licensing

| Error | Action |
| --- | --- |
| Early DLL load or mixed References | Remove regular content/runtime DLLs and rebuild through targets; check every cross-assembly dependency. |
| Incompatible standalone | Update standalone RimUnity; an already loaded runtime cannot be replaced. |
| Different same-version payloads | Select by version, UTC build time and ordinal hash. Logs identify all conflicting providers and the selected artifact; hash differences alone do not establish API incompatibility. |
| Duplicate content identity | Use a unique AssemblyName per content assembly; do not deploy it in multiple mods. |
| Missing JSON or type | Preserve the sidecar JSON and ensure dependent assemblies use deferred integration and their mods are enabled. |

RimUnity's original code is MIT licensed. UGUI retains its MIT notice; Spine Runtime has separate licensing. The distribution package and runtime directory both contain readable `LICENSE` and `ThirdParty/` files. References are for compilation only and must not be deployed as extra runtimes.

The bootstrap scans only Assemblies directories in enabled mods' active load folders, once during startup. Content discovery does not require each content mod to carry an embedded container; disabled mods and unrelated resource directories are not scanned. Embedded mode validates candidate payloads; standalone mode reuses the already loaded runtime. Deferred scripts also require game type-cache refreshes, whose cost depends on the full list's type count.

When reporting a loading issue, include the game log and the version, source and provider shown on the Runtime settings page to identify the selected runtime.

## Build time and shared runtime providers

Pass `-BuiltAtUtc '2026-11-04T08:30:00Z'` to `Tools/Build-Embedded.ps1` for a reproducible timestamp; otherwise it captures current UTC once. Identical files and build times produce identical manifests. Copy the bootstrap and runtime directory together when packaging a mod. Build time orders equal-version candidates; it does not replace API compatibility versions.

On a language change, the elected bootstrap restores the loaded assemblies and the runtime resource folder to their active mod folders. It also rebinds existing deferred Mod instances to the rebuilt content packs.

Directory payload manifests declare `coordinatorRevision=3` so the bootstrap that supports both directory payloads and language changes takes precedence over revision 2. A content mod with a mandatory dependency providing this updated bootstrap may set `RimUnityIncludeEmbeddedRuntime=false` to publish only its `.rimunity` and manifest. Preserve minimum-version declarations and never reference deferred types from an eagerly scanned DLL.
