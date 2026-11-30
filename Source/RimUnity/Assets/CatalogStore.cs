using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using RimUnity.Serialization;

namespace RimUnity.Assets;

internal interface ICatalogStore : IDisposable
{
    string TryGetFilePath(string relative);
    string Describe(string relative);
    bool Exists(string relative);
    Stream OpenRead(string relative);
    byte[] ReadAllBytes(string relative);

    static bool HasCatalog(string root) =>
        File.Exists(Path.Combine(root, ContentFiles.CATALOG_FILE_NAME)) || File.Exists(Path.Combine(root, ContentFiles.ARCHIVE_FILE_NAME));

    static ICatalogStore Open(string root)
    {
        string archive = Path.Combine(root, ContentFiles.ARCHIVE_FILE_NAME);
        string manifest = Path.Combine(root, ContentFiles.CATALOG_FILE_NAME);
        if (!File.Exists(archive))
        {
            if (!File.Exists(manifest)) throw new FileNotFoundException("资源目录缺少清单：" + manifest, manifest);
            return new DirectoryCatalogStore(root);
        }
        if (File.Exists(manifest)) throw new InvalidDataException("资源目录同时包含 catalog.json 与 catalog.zip：" + root);
        return new ZipCatalogStore(ContentFiles.Inside(root, ContentFiles.ARCHIVE_FILE_NAME));
    }
}

internal sealed class DirectoryCatalogStore(string root) : ICatalogStore
{
    public string TryGetFilePath(string relative) => ContentFiles.Inside(root, relative);
    public string Describe(string relative) => TryGetFilePath(relative);
    public bool Exists(string relative) => File.Exists(TryGetFilePath(relative));
    public Stream OpenRead(string relative) => File.OpenRead(TryGetFilePath(relative));
    public byte[] ReadAllBytes(string relative) => File.ReadAllBytes(TryGetFilePath(relative));
    public void Dispose() { }
}

internal sealed class ZipCatalogStore : ICatalogStore
{
    private readonly object _gate = new();
    private readonly ZipArchive _archive;
    private readonly string _archiveKey;
    private readonly Dictionary<string, ZipArchiveEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly string archivePath;
    private bool _disposed;

    internal ZipCatalogStore(string archivePath)
    {
        this.archivePath = archivePath;
        FileStream stream = new(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            _archiveKey = $"rimunity:v2:zip:{archivePath}|{stream.Length}|{File.GetLastWriteTimeUtc(archivePath).Ticks}";
            _archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
            foreach (ZipArchiveEntry entry in _archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)
                    && (entry.FullName.EndsWith("/", StringComparison.Ordinal) || entry.FullName.EndsWith("\\", StringComparison.Ordinal)))
                    continue;
                string normalized = ContentFiles.NormalizeRelativePath(entry.FullName);
                if (!_entries.TryAdd(normalized, entry))
                    throw new InvalidDataException($"资源归档包含重复条目：{entry.FullName}（{archivePath}）");
            }
        }
        catch
        {
            if (_archive != null) _archive.Dispose();
            else stream.Dispose();
            throw;
        }
    }

    public string TryGetFilePath(string relative) => null;
    public string Describe(string relative) => archivePath + "!" + relative;
    public bool Exists(string relative) => _entries.ContainsKey(relative);
    public Stream OpenRead(string relative) => new MemoryStream(ReadAllBytes(relative), writable: false);

    public byte[] ReadAllBytes(string relative)
    {
        if (!_entries.TryGetValue(relative, out ZipArchiveEntry entry))
            throw new FileNotFoundException($"资源归档缺少条目：{relative}", Describe(relative));
        if (entry.Length > int.MaxValue)
            throw new InvalidDataException($"资源归档条目过大：{Describe(relative)}");
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using Stream stream = entry.Open();
            byte[] buffer = new byte[(int)entry.Length];
            stream.ReadExactly(buffer);
            if (stream.ReadByte() != -1)
                throw new InvalidDataException($"资源归档条目长度超出声明：{Describe(relative)}");
            return buffer;
        }
    }

    internal string GetTextureCacheKey(string relative)
    {
        if (!_entries.TryGetValue(relative, out ZipArchiveEntry entry))
            throw new FileNotFoundException($"资源归档缺少条目：{relative}", Describe(relative));
        return $"{_archiveKey}|{relative}|{entry.Crc32:x8}|{entry.Length}";
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _archive.Dispose();
        }
    }
}
