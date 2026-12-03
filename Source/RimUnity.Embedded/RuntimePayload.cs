using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Verse;

namespace RimUnity.Embedded;

//从未加载的容器读取载荷，避免同名程序集绑定到第一个副本。
internal sealed class RuntimePayload
{
    internal string Path, Hash;
    internal byte[] Bytes;
    private string directory;
    private Dictionary<string, string> fileHashes;
    internal Version Version;
    internal int Protocol;
    internal DateTimeOffset BuiltAtUtc = DateTimeOffset.MinValue;

    //只读取 PE 资源，不执行候选运行时的代码。
    internal static RuntimePayload Read(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        var resources = metadata.ManifestResources.Select(metadata.GetManifestResource)
            .Where(r => r.Implementation.IsNil).ToDictionary(r => metadata.GetString(r.Name), StringComparer.Ordinal);
        byte[] ReadResource(ManifestResource resource)
        {
            var block = pe.GetSectionData(pe.PEHeaders.CorHeader.ResourcesDirectory.RelativeVirtualAddress)
                .GetReader(checked((int)resource.Offset), checked(pe.PEHeaders.CorHeader.ResourcesDirectory.Size - (int)resource.Offset));
            return block.ReadBytes(block.ReadInt32());
        }

        if (resources.TryGetValue("RimUnity.Payload.sha256", out var digest))
        {
            string directory = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(path)), "RimUnityRuntime");
            byte[] manifestBytes = File.ReadAllBytes(System.IO.Path.Combine(directory, "runtime.json"));
            string hash = Convert.ToHexString(SHA256.HashData(manifestBytes));
            if (hash != Encoding.ASCII.GetString(ReadResource(digest)))
                throw new InvalidDataException("Runtime manifest digest mismatch: " + directory);
            using var manifest = JsonDocument.Parse(manifestBytes);
            var payload = ReadManifest(path, hash, manifest.RootElement);
            if (!manifest.RootElement.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Missing runtime file hashes: " + directory);
            payload.directory = directory;
            payload.fileHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files.EnumerateObject())
            {
                string digestValue = file.Value.ValueKind == JsonValueKind.String ? file.Value.GetString() : null;
                if (file.Name.Contains('\\') || file.Name.Split('/').Any(part => part is "" or "." or "..") ||
                    digestValue?.Length != 64 || !payload.fileHashes.TryAdd(file.Name, digestValue))
                    throw new InvalidDataException("Invalid runtime file entry: " + file.Name);
                Inside(directory, file.Name);
            }
            return payload;
        }

        if (!resources.TryGetValue("RimUnity.Payload.zip", out var archive))
            throw new InvalidDataException("Missing runtime payload: " + path);
        var bytes = ReadResource(archive);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        using var streamInZip = (zip.GetEntry("runtime.json") ?? throw new InvalidDataException("Missing runtime.json: " + path)).Open();
        using var json = JsonDocument.Parse(streamInZip);
        var legacy = ReadManifest(path, Convert.ToHexString(SHA256.HashData(bytes)), json.RootElement);
        legacy.Bytes = bytes;
        return legacy;
    }

    private static RuntimePayload ReadManifest(string path, string hash, JsonElement manifest)
    {
        //将载荷清单格式问题统一为候选数据错误，避免缺字段异常越过候选回退边界。
        if (manifest.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("runtime.json must be an object: " + path);
        if (!manifest.TryGetProperty("version", out var versionField) || versionField.ValueKind != JsonValueKind.String ||
            !System.Version.TryParse(versionField.GetString(), out var version))
            throw new InvalidDataException("Missing or invalid runtime version: " + path);
        if (!manifest.TryGetProperty("protocol", out var protocolField) || protocolField.ValueKind != JsonValueKind.Number ||
            !protocolField.TryGetInt32(out int protocol))
            throw new InvalidDataException("Missing or invalid runtime protocol: " + path);
        var builtAtUtc = DateTimeOffset.MinValue;
        if (manifest.TryGetProperty("builtAtUtc", out var builtAt) &&
            (builtAt.ValueKind != JsonValueKind.String || !BuildMetadata.TryTime(builtAt.GetString(), out builtAtUtc)))
        {
            builtAtUtc = DateTimeOffset.MinValue;
            Log.Warning("[RimUnity] Invalid builtAtUtc; treating as unknown: " + path);
        }
        return new RuntimePayload { BuiltAtUtc = builtAtUtc, Path = path, Hash = hash,
            Version = version, Protocol = protocol };
    }

    //在 CLR 装载和原生挂载之前校验完整的资源契约，不执行候选代码。
    internal string Prepare(string cache)
    {
        if (directory != null)
        {
            ValidateDirectory();
            return VerifyAssemblies(directory);
        }

        using (var zip = new ZipArchive(new MemoryStream(Bytes)))
        {
            var paths = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in zip.Entries)
            {
                Inside(cache, entry.FullName);
                if (!paths.Add(entry.FullName.Replace('\\', '/')))
                    throw new InvalidDataException("Duplicate payload entry: " + entry.FullName);
            }
            foreach (string required in new[] { "Assemblies/RimUnity.Core.dll", "Assemblies/RimUnity.dll",
                "Assemblies/RimUnity.Spine.dll", "Defs/RimUnityShaders.xml" })
                if (zip.GetEntry(required) is not { Length: > 0 })
                    throw new InvalidDataException("Missing runtime resource: " + required);
            if (!zip.Entries.Any(e => e.FullName.StartsWith("Shaders/RimUnity/", StringComparison.Ordinal) && e.Length > 0))
                throw new InvalidDataException("Missing runtime shaders");
        }
        return VerifyAssemblies(Extract(cache));
    }

    private void ValidateDirectory()
    {
        var remaining = new HashSet<string>(fileHashes.Keys, StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            string relative = System.IO.Path.GetRelativePath(directory, file).Replace('\\', '/');
            if (relative == "runtime.json") continue;
            if (!remaining.Remove(relative))
                throw new InvalidDataException("Unexpected runtime file: " + file);
            using var stream = File.OpenRead(file);
            if (fileHashes[relative] != Convert.ToHexString(SHA256.HashData(stream)))
                throw new InvalidDataException("Runtime file digest mismatch: " + file);
        }
        if (remaining.Count != 0)
            throw new InvalidDataException("Missing runtime file: " + remaining.First());
        if (!File.Exists(Inside(directory, "Defs/RimUnityShaders.xml")) ||
            !fileHashes.Keys.Any(name => name.StartsWith("Shaders/RimUnity/", StringComparison.Ordinal)))
            throw new InvalidDataException("Missing runtime shader resources: " + directory);
    }

    private static string VerifyAssemblies(string root)
    {
        foreach (string name in new[] { "RimUnity.Core", "RimUnity", "RimUnity.Spine" })
            if (System.Reflection.AssemblyName.GetAssemblyName(System.IO.Path.Combine(root, "Assemblies", name + ".dll")).Name != name)
                throw new InvalidDataException("Runtime assembly identity mismatch: " + name);
        return root;
    }

    //哈希目录只容纳一份完整资源；缓存损坏必须明确报错。
    internal string Extract(string cache)
    {
        string target = System.IO.Path.GetFullPath(System.IO.Path.Combine(cache, Hash));
        using var zip = new ZipArchive(new MemoryStream(Bytes));
        if (Directory.Exists(target))
        {
            foreach (var entry in zip.Entries)
            {
                using var expected = entry.Open();
                using var actual = File.OpenRead(Inside(target, entry.FullName));
                if (!SHA256.HashData(expected).SequenceEqual(SHA256.HashData(actual)))
                    throw new InvalidDataException("内置缓存损坏 / Corrupt embedded cache: " + target);
            }
            return target;
        }
        string stage = target + "." + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stage);
        try
        {
            foreach (var entry in zip.Entries)
            {
                string file = Inside(stage, entry.FullName);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
                entry.ExtractToFile(file);
            }
            Directory.Move(stage, target);
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
        return target;
    }

    //限制归档路径在本次缓存目录内。
    private static string Inside(string root, string relative)
    {
        string path = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, relative));
        if (!path.StartsWith(System.IO.Path.GetFullPath(root) + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid embedded resource path: " + relative);
        return path;
    }
}
