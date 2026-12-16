using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;
using RimUnity.Editor;
using UnityEditor;
using UnityEngine;
using RimUnity.Serialization;

//所有目标准备完毕后统一发布，失败时恢复原有数据。
namespace RimUnity.Editor { public static class RimUnityPublisher
{
    private sealed class Target
    {
        public string Mod, Live, Stage, StageParent, Prepared, Ready, Backup;
        public bool HadOld, Published;
        public FileStream Lock;
        public RimUnityWorkflow.Entry[] Entries;
    }

    public static void Export(RimUnityWorkflow.Profile profile,
        IEnumerable<RimUnityWorkflow.Entry> selection, bool rebuild, Action<string> log)
    {
        var entries = selection.ToArray();
        var uiPaths = RimUnityWorkflow.LoadUiPaths();
        if (entries.Length == 0) throw new InvalidOperationException("没有可发布的入口。");
        string blockers = DescribeBlockers(entries);
        if (blockers != null) throw new InvalidOperationException(blockers);
        if (!File.Exists(profile.shaderTool) || !File.Exists(Path.Combine(profile.gameRoot, "Waylith.dll")))
            throw new InvalidOperationException("ShaderTool 或 RimWorld 1.7 路径无效。");
        var changeSnapshot = ExportChangeTracker.Capture(profile, entries, uiPaths);
        var targets = entries.GroupBy(e => Path.GetFullPath(Path.Combine(profile.repository, e.mod)), StringComparer.OrdinalIgnoreCase)
            .Select(group => new Target { Mod = group.Key, Entries = group.ToArray() }).ToArray();
        var inputRoots = ExportSharing.Roots(targets.Select(t => t.Mod).Concat(
            (profile.mappings ?? Array.Empty<RimUnityWorkflow.Mapping>()).Where(m => !string.IsNullOrWhiteSpace(m.mod))
            .Select(m => Path.GetFullPath(Path.Combine(profile.repository, m.mod)))));
        string InputOwner(string owner) => inputRoots.TryGetValue(owner, out var root) ? root
            : throw new InvalidDataException("工程配置缺少共享资源所属模组：" + owner);
        string oldTool = EditorPrefs.GetString("RimUnity.ShaderTool", ""), oldGame = EditorPrefs.GetString("RimUnity.GameRoot", "");
        bool committed = false;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            foreach (var target in targets)
            {
                string about = Path.Combine(target.Mod, "About/About.xml");
                if (!File.Exists(about) || string.IsNullOrWhiteSpace(XDocument.Load(about).Root.Element("packageId")?.Value))
                    throw new InvalidOperationException("目标必须是有效内容 Mod 根目录：" + target.Mod);
                target.Live = Path.GetFullPath(Path.Combine(target.Mod, "1.7/Data/RimUnity"));
                string data = Path.GetDirectoryName(target.Live);
                Directory.CreateDirectory(data);
                EnsureNoLinks(data);
                target.Lock = new FileStream(Path.Combine(data, ".rimunity-publish.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                //直接导出器正在提交时，不允许覆盖其资源目录。
                string exportLock = Path.Combine(target.Live, ".export.lock");
                if (File.Exists(exportLock)) using (File.Open(exportLock, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                string id = Guid.NewGuid().ToString("N");
                string shortParent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "RimUnity"));
                target.StageParent = shortParent;
                Directory.CreateDirectory(target.StageParent);
                target.Stage = Path.Combine(target.StageParent, ".rimunity-stage-" + id);
                target.Backup = Path.Combine(data, ".rimunity-old-" + id);
                target.Prepared = Path.Combine(target.Stage, "1.7/Data/RimUnity");
                Directory.CreateDirectory(Path.Combine(target.Stage, "About"));
                File.Copy(about, Path.Combine(target.Stage, "About/About.xml"));
                if (!rebuild && ExportStorage.HasCatalog(target.Live))
                {
                    if (ExportStorage.IsArchiveRoot(target.Live))
                        ExportStorage.ExtractArchiveToDirectory(Path.Combine(target.Live, ContentFiles.ARCHIVE_FILE_NAME), target.Prepared);
                    else
                        CopyTree(target.Live, target.Prepared);
                }
            }
            log("准备旧产物耗时 " + timer.Elapsed.TotalSeconds.ToString("F2") + " 秒（直接复用缓存）。");
            EditorPrefs.SetString("RimUnity.ShaderTool", profile.shaderTool);
            EditorPrefs.SetString("RimUnity.GameRoot", profile.gameRoot);
            int finished = 0;
            var errors = new List<Exception>();
            foreach (var target in targets)
            {
                int before = errors.Count;
                var requests = new List<ExportRequest>();
                foreach (var entry in target.Entries)
                {
                    if (EditorUtility.DisplayCancelableProgressBar("RimUnity 明文导出", entry.path, (float)finished / entries.Length))
                        throw new OperationCanceledException("已取消；正式数据未替换。");
                    log("导出：" + entry.path);
                    try
                    {
                        requests.Add(new ExportRequest {
                            asset = AssetDatabase.LoadMainAssetAtPath(entry.path), ui = entry.ui,
                            path = "Bundles/" + entry.bundle + "/" + entry.path, description = "源资源：" + entry.path });
                    }
                    catch (Exception error)
                    {
                        errors.Add(new InvalidOperationException(entry.path + "：" + error.Message, error));
                        log("导出失败：" + entry.path + "\n" + error);
                    }
                    finished++;
                }
                if (errors.Count != before) continue;
                //同一目标一次导出，共享 GUID、材质与 Shader 变体缓存。
                long exportStart = timer.ElapsedMilliseconds;
                PrefabExporter.Export(target.Stage, new ExportOptions {
                    disableCastShadows = profile.disableCastShadows, disableReceiveShadows = profile.disableReceiveShadows,
                    disableLightProbes = profile.disableLightProbes, disableReflectionProbes = profile.disableReflectionProbes,
                    log = log, uiResourcePaths = uiPaths
                }, requests.ToArray());
                log("阶段：序列化 " + requests.Count + " 个入口 " + ((timer.ElapsedMilliseconds - exportStart) / 1000d).ToString("F2") + " 秒。");
                long compactStart = timer.ElapsedMilliseconds;
                string compact = Path.Combine(target.Stage, "compact");
                ExportStorage.CopyForPublish(target.Prepared, compact, InputOwner);
                log("阶段：整理最终产物 " + ((timer.ElapsedMilliseconds - compactStart) / 1000d).ToString("F2") + " 秒。");
                target.Prepared = compact;
                Validate(target.Prepared);
                //跨磁盘先复制到目标盘，再通过同盘重命名发布。
                string data = Path.GetDirectoryName(target.Live);
                if (!profile.packCatalogZip
                    && !string.Equals(Path.GetPathRoot(target.Prepared), Path.GetPathRoot(data), StringComparison.OrdinalIgnoreCase))
                {
                    target.Ready = Path.Combine(data, ".rimunity-ready-" + Guid.NewGuid().ToString("N"));
                    CopyTree(target.Prepared, target.Ready);
                    target.Prepared = target.Ready;
                }
                log("验证通过：" + target.Mod);
            }
            if (errors.Count > 0) throw new AggregateException("导出存在错误，正式数据未替换。", errors);
            var prepared = targets.ToDictionary(t => t.Mod, t => t.Prepared);
            ExportSharing.Share(prepared);
            ResourceOwnership.Apply(profile, prepared, log);
            var preparedRoots = targets.ToDictionary(t => ExportSharing.Owner(t.Mod), t => t.Prepared, StringComparer.OrdinalIgnoreCase);
            foreach (var target in targets) Validate(target.Prepared, owner => preparedRoots[owner]);
            if (profile.packCatalogZip)
            {
                long packStart = timer.ElapsedMilliseconds;
                foreach (var target in targets)
                {
                    string data = Path.GetDirectoryName(target.Live);
                    //先登记准备目录，写包失败也由同一条清理路径处理。
                    target.Ready = Path.Combine(data, ".rimunity-ready-" + Guid.NewGuid().ToString("N"));
                    ExportStorage.WriteArchiveFromDirectory(target.Prepared, Path.Combine(target.Ready, ContentFiles.ARCHIVE_FILE_NAME));
                    target.Prepared = target.Ready;
                }
                var packedRoots = targets.ToDictionary(t => ExportSharing.Owner(t.Mod), t => t.Prepared, StringComparer.OrdinalIgnoreCase);
                foreach (var target in targets)
                {
                    Validate(target.Prepared, owner => packedRoots[owner]);
                }
                log("阶段：封装 catalog.zip " + ((timer.ElapsedMilliseconds - packStart) / 1000d).ToString("F2") + " 秒。");
            }
            //发布期间保留全部旧数据，任意目标失败时整体恢复。
            foreach (var target in targets)
            {
                target.HadOld = Directory.Exists(target.Live);
                if (target.HadOld)
                {
                    using var archiveLock = LockArchiveForMove(target.Live);
                    MoveDirectory(target.Live, target.Backup);
                }
                try { MoveDirectory(target.Prepared, target.Live); target.Published = true; }
                catch { if (target.HadOld) MoveDirectory(target.Backup, target.Live); target.HadOld = false; throw; }
                log("已发布：" + target.Live);
            }
            committed = true;
            try { ExportChangeTracker.RecordSuccess(profile, changeSnapshot, rebuild); }
            catch (Exception cacheError) { log("发布已成功，但变更基线保存失败，下次扫描可能会全部标记为已更改：" + cacheError.Message); }
            bool cleaned = true;
            foreach (var target in targets)
                if (target.HadOld) cleaned &= TryDeleteOwned(target.Backup, Path.GetDirectoryName(target.Live), ".rimunity-old-", log);
            log(rebuild ? "完整重建已发布；新清单只包含本次入口及依赖。" : "增量更新已发布；旧入口及其数据保留。");
            log(cleaned ? "替换前的旧目录已清理。" : "仍有旧版本目录未清理，具体路径见记录。");
        }
        catch
        {
            if (!committed)
                foreach (var target in targets.Reverse())
                    if (target.Published)
                    {
                        //将新数据移回准备目录，再恢复旧版本。
                        MoveDirectory(target.Live, target.Prepared);
                        if (target.HadOld) MoveDirectory(target.Backup, target.Live);
                        target.Published = false;
                    }
            throw;
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            EditorPrefs.SetString("RimUnity.ShaderTool", oldTool);
            EditorPrefs.SetString("RimUnity.GameRoot", oldGame);
            foreach (var target in targets)
            {
                target.Lock?.Dispose();
                if (target.Stage != null) TryDeleteOwned(target.Stage, target.StageParent, ".rimunity-stage-", log);
                if (target.Ready != null) TryDeleteOwned(target.Ready, Path.GetDirectoryName(target.Live), ".rimunity-ready-", log);
            }
        }
    }

    public static string DescribeBlockers(IEnumerable<RimUnityWorkflow.Entry> selection)
    {
        var blocked = selection.Where(e => e.status != "pending").ToArray();
        if (blocked.Length == 0) return null;
        return "以下 " + blocked.Length + " 个入口未通过检查，正式数据未替换：\n" +
            string.Join("\n", blocked.Select(e => e.path + "\n  原因：" + (string.IsNullOrWhiteSpace(e.error) ? e.status : e.error))) +
            "\n请修复这些入口后再导出。移出 AssetBundle 标签或手动入口后，它们不会进入本次发布。";
    }

    public static void Validate(string root, Func<string, string> ownerRoot = null)
    {
        root = Path.GetFullPath(root);
        var ownerReaders = new Dictionary<string, ExportStorage.CatalogReader>(StringComparer.OrdinalIgnoreCase);
        using var mainReader = ExportStorage.CatalogReader.OpenRoot(root);
        try
        {
            var catalog = mainReader.ReadJson(ContentFiles.CATALOG_FILE_NAME);
            var assets = (JArray)catalog["assets"];
            if (((int)catalog["formatVersion"] != 1 && (int)catalog["formatVersion"] != 2) || assets == null || assets.Count == 0) throw new InvalidDataException("导出清单为空或格式无效。");
            ExportStorage.CatalogReader ResolvePayload(string relative)
            {
                ExportStorage.CatalogReader target = mainReader;
                if (catalog["sharedFiles"] is JObject shared && shared[relative] != null)
                {
                    ContentFiles.RequireBlob(relative);
                    string owner = (string)shared[relative];
                    if (ownerRoot == null) throw new InvalidDataException("验证共享资源需要模组目录：" + owner);
                    if (!ownerReaders.TryGetValue(owner, out target))
                        ownerReaders.Add(owner, target = ExportStorage.CatalogReader.OpenRoot(ownerRoot(owner)));
                }
                if (!target.Exists(relative)) throw new FileNotFoundException("缺失资源附属文件", target.Describe(relative));
                return target;
            }
            var ids = new HashSet<string>();
            foreach (JObject asset in assets)
            {
                if (!ids.Add((string)asset["id"])) throw new InvalidDataException("重复资源 ID。");
            }
            foreach (JObject asset in assets)
            {
                string relative = (string)asset["file"];
                var reader = ResolvePayload(relative);
                foreach (string dependency in (asset["dependencies"] as JArray ?? new JArray()).Values<string>())
                {
                    if (!ids.Contains(dependency)) throw new InvalidDataException("缺失依赖：" + dependency);
                }
                var json = reader.ReadJson(relative);
                //附属文件路径以资源根目录为基准。
                foreach (string field in new[] { "vertexFile", "fragmentFile", "descriptorFile" })
                {
                    if (json[field]?.Type == JTokenType.String) ResolvePayload((string)json[field]);
                }
                if (json["members"] is not JArray members) continue;
                foreach (JObject member in members)
                {
                    if ((string)member["name"] == "file") ResolvePayload((string)member["value"]?["text"]);
                }
            }
        }
        finally
        {
            foreach (var reader in ownerReaders.Values)
            {
                reader.Dispose();
            }
        }
    }
    private static void EnsureNoLinks(string root)
    {
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) throw new IOException("数据目录不可为链接：" + root);
        foreach (string entry in Directory.EnumerateFileSystemEntries(root))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("数据目录包含链接：" + entry);
            if ((attributes & FileAttributes.Directory) != 0) EnsureNoLinks(entry);
        }
    }
    //允许本次发布移动旧目录，移动完成前不允许游戏重新打开旧归档。
    private static FileStream LockArchiveForMove(string directory)
    {
        string path = Path.Combine(directory, ContentFiles.ARCHIVE_FILE_NAME);
        if (!File.Exists(path)) return null;
        try { return File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Delete); }
        catch (IOException error)
        {
            throw new IOException("无法替换资源归档，请关闭正在使用它的游戏或工具后重试：" + path, error);
        }
    }

    //优先整体重命名；Windows 长路径导致目录移动失败时逐项移动，失败则恢复。
    private static void MoveDirectory(string source, string destination)
    {
        source = Path.GetFullPath(source);
        destination = Path.GetFullPath(destination);
        if (Directory.Exists(destination)) throw new IOException("目标目录已存在：" + destination);
        try { Directory.Move(source, destination); return; }
        catch (IOException) when (Directory.Exists(source)) { }
        try { Relocate(source, destination); }
        catch (Exception error)
        {
            if (Directory.Exists(destination))
            {
                try { Relocate(destination, source); }
                catch (Exception rollback) { throw new IOException("目录移动失败且回滚失败，请手动检查目录：" + source, rollback); }
                if (Directory.Exists(destination) && Directory.GetFileSystemEntries(destination).Length == 0) Directory.Delete(destination);
            }
            throw new IOException("无法移动目录：" + source, error);
        }
    }
    private static void Relocate(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string entry in Directory.GetFileSystemEntries(source))
        {
            string target = Path.Combine(destination, Path.GetFileName(entry));
            if (Directory.Exists(entry)) MoveDirectory(entry, target);
            else File.Move(entry, target);
        }
        Directory.Delete(source);
    }
    private static void CopyTree(string source, string target)
    {
        EnsureNoLinks(source);
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        foreach (string directory in Directory.GetDirectories(source)) CopyTree(directory, Path.Combine(target, Path.GetFileName(directory)));
    }
    private static bool TryDeleteOwned(string path, string parent, string prefix, Action<string> log)
    {
        try
        {
            string full = Path.GetFullPath(path);
            if (!string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                throw new IOException("安全检查失败：不允许清理目标 Mod 数据目录以外的路径：" + full);
            string name = Path.GetFileName(full);
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || !Guid.TryParseExact(name.Substring(prefix.Length), "N", out _))
                throw new IOException("安全检查失败：不允许清理非本次导出创建的目录：" + full);
            if (!Directory.Exists(full)) return true;
            EnsureNoLinks(full);
            Directory.Delete(full, true);
            return true;
        }
        catch (Exception error) { log("清理未完成，请检查目录：" + path + "\n" + error.Message); return false; }
    }
}

}
