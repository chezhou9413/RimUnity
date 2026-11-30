using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Verse;
using Waylith.Assets;

namespace RimUnity.Embedded;

//语言切换会重建内容包，不会卸载程序集或重新构造 Mod。
internal sealed class LoadedContent
{
    private sealed record Entry(string PackageId, string ModRoot, string SourceFile, Assembly[] Assemblies, Mod[] Instances, string ResourceRoot);
    private readonly List<Entry> entries = new();
    private static readonly FieldInfo contentField = AccessTools.Field(typeof(Mod), "intContent");
    private static readonly StringComparison pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    internal void Remember(ModContentPack owner, string sourceFile, Assembly[] assemblies, string resourceRoot = null, bool hostLoaded = false)
    {
        var instances = LoadedModManager.ModHandles.Where(mod => assemblies.Contains(mod.GetType().Assembly)).ToArray();
        entries.Add(new Entry(owner.PackageId, owner.RootDir, Path.GetFullPath(sourceFile), hostLoaded ? Array.Empty<Assembly>() : assemblies, instances, resourceRoot));
    }

    internal void Reattach()
    {
        bool added = false;
        try
        {
            foreach (var entry in entries)
            {
                var owner = LoadedModManager.RunningModsListForReading.FirstOrDefault(mod =>
                    string.Equals(mod.PackageId, entry.PackageId, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(mod.RootDir, entry.ModRoot, pathComparison));
                if (owner == null || !owner.foldersToLoadDescendingOrder.Any(folder => entry.SourceFile.StartsWith(
                    Path.GetFullPath(Path.Combine(folder, "Assemblies")) + Path.DirectorySeparatorChar, pathComparison)) ||
                    !File.Exists(entry.SourceFile)) continue;
                if (entry.ResourceRoot != null) AttachResources(owner, entry.ResourceRoot);
                foreach (var assembly in entry.Assemblies)
                {
                    if (owner.assemblies.loadedAssemblies.Contains(assembly)) continue;
                    owner.assemblies.loadedAssemblies.Add(assembly);
                    added = true;
                }
                foreach (var instance in entry.Instances)
                {
                    if (instance.Content != owner && owner.assemblies.loadedAssemblies.Contains(instance.GetType().Assembly))
                        contentField.SetValue(instance, owner);
                }
            }
        }
        finally
        {
            if (added) GenTypes.ClearCache();
        }
    }

    internal static void AttachResources(ModContentPack owner, string root)
    {
        string archive = Path.Combine(root, "Assets.zip");
        if (File.Exists(archive) && !ContentPack.Mounts.Any(m => string.Equals(m.Root, root, StringComparison.OrdinalIgnoreCase)))
        {
            var pack = AssetPack.TryOpen(archive) ?? throw new InvalidDataException("Cannot open runtime asset pack: " + archive);
            try { ContentPack.Mount(root, pack, AssetPackManifest.ReadStamps(archive)); }
            catch { pack.Dispose(); throw; }
        }
        if (owner.foldersToLoadDescendingOrder.Any(folder => string.Equals(folder, root, pathComparison))) return;
        owner.foldersToLoadDescendingOrder.Add(root);
        ShaderDefRegistry.RegisterShaderDirectories();
    }
}
