param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$ModDirectory
)
$ErrorActionPreference = 'Stop'
if (Get-Process RimWorld,RimWorldWin64 -ErrorAction SilentlyContinue) { throw '请先退出 RimWorld，再更新内置运行时。' }

$mod = Get-Item -LiteralPath $ModDirectory
if ($mod.LinkType) { $mod = $mod.ResolveLinkTarget($true) }
$versionRoot = [IO.Path]::GetFullPath((Join-Path $mod.FullName '1.7'))
if (!(Test-Path -LiteralPath (Join-Path $mod.FullName 'About/About.xml') -PathType Leaf)) {
    throw "模组目录缺少 About/About.xml：$($mod.FullName)"
}

$sourceAssembly = Join-Path $Source 'RimUnity.Embedded.dll'
$sourceRuntime = Join-Path $Source 'RimUnityRuntime'

$destination = Join-Path $versionRoot 'RU'
$assemblies = Join-Path $destination 'Assemblies'
$runtime = Join-Path $destination 'RimUnityRuntime'
$bootstrap = Join-Path $assemblies 'RimUnity.Embedded.dll'
$stage = Join-Path $versionRoot ".rimunity-publish-$([Guid]::NewGuid().ToString('N'))"
$stagedRuntime = Join-Path $stage 'RimUnityRuntime'
$previous = Join-Path $stage 'previous'
$stagedBootstrap = Join-Path $stage 'RimUnity.Embedded.dll'
$keepBackup = $false

# 更新已存在的目录时逐个替换文件。Windows 上的目录监视器可能阻止移动整个运行时目录。
function Sync-RuntimeFiles([string]$from, [string]$to) {
    $entries = @(Get-ChildItem -LiteralPath $to -Recurse -Force)
    if ($entries.Where({ $_.LinkType }).Count) { throw "拒绝写入带链接的运行时目录：$to" }
    $remaining = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $entries) {
        if (!$entry.PSIsContainer) { [void]$remaining.Add($entry.FullName) }
    }
    $temporaryFile = Join-Path $stage 'next-file'
    foreach ($file in Get-ChildItem -LiteralPath $from -Recurse -Force -File) {
        $relative = [IO.Path]::GetRelativePath($from, $file.FullName)
        $target = Join-Path $to $relative
        if ($remaining.Remove($target) -and (Get-FileHash -LiteralPath $target).Hash -eq (Get-FileHash -LiteralPath $file.FullName).Hash) { continue }
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
        [IO.File]::Copy($file.FullName, $temporaryFile, $true)
        [IO.File]::Move($temporaryFile, $target, $true)
    }
    foreach ($path in $remaining) { [IO.File]::Delete($path) }
}

foreach ($path in @($versionRoot, $destination, $assemblies, $runtime)) {
    if ((Get-Item -LiteralPath $path -ErrorAction SilentlyContinue).LinkType) { throw "拒绝写入链接目录：$path" }
}
[IO.Directory]::CreateDirectory($versionRoot) | Out-Null
$publishLock = [IO.FileStream]::new((Join-Path $versionRoot '.rimunity-publish.lock'), [IO.FileMode]::OpenOrCreate,
    [IO.FileAccess]::ReadWrite, [IO.FileShare]::None, 4096, [IO.FileOptions]::DeleteOnClose)
try {
    [IO.Directory]::CreateDirectory($stage) | Out-Null
    Copy-Item -LiteralPath $sourceRuntime -Destination $stagedRuntime -Recurse
    Copy-Item -LiteralPath $sourceAssembly -Destination $stagedBootstrap
    $manifestPath = Join-Path $stagedRuntime 'runtime.json'
    $manifestHash = (Get-FileHash -LiteralPath $manifestPath).Hash
    $stream = [IO.File]::OpenRead($stagedBootstrap)
    try {
        $pe = [Reflection.PortableExecutable.PEReader]::new($stream)
        try {
            $metadata = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
            $directory = $pe.PEHeaders.CorHeader.ResourcesDirectory
            $block = $pe.GetSectionData($directory.RelativeVirtualAddress)
            $expectedHash = foreach ($handle in $metadata.ManifestResources) {
                $resource = $metadata.GetManifestResource($handle)
                if ($resource.Implementation.IsNil -and $metadata.GetString($resource.Name) -eq 'RimUnity.Payload.sha256') {
                    $reader = $block.GetReader([int]$resource.Offset, [int]($directory.Size - $resource.Offset))
                    [Text.Encoding]::ASCII.GetString($reader.ReadBytes($reader.ReadInt32()))
                }
            }
            if ($manifestHash -cne $expectedHash) { throw '内置引导器和运行时清单来自不同构建。' }
        } finally { $pe.Dispose() }
    } finally { $stream.Dispose() }
    $manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
    if ($manifest.coordinatorRevision -lt 2 -or !$manifest.files.Count) { throw '缺少目录式运行时清单。' }
    $actual = @(Get-ChildItem -LiteralPath $stagedRuntime -File -Recurse -Force)
    if ($actual.Count -ne ($manifest.files.Count + 1)) { throw '运行时目录文件数量与清单不一致。' }
    foreach ($file in $actual) {
        $relative = [IO.Path]::GetRelativePath($stagedRuntime, $file.FullName).Replace('\','/')
        if ($relative -eq 'runtime.json') { continue }
        if (!$manifest.files.Contains($relative) -or (Get-FileHash -LiteralPath $file.FullName).Hash -cne $manifest.files[$relative]) {
            throw "运行时文件与清单不一致：$relative"
        }
    }
    [IO.Directory]::CreateDirectory($assemblies) | Out-Null
    $update = Test-Path -LiteralPath $runtime
    if ($update) {
        if (@(Get-ChildItem -LiteralPath $runtime -Recurse -Force | Where-Object LinkType).Count) {
            throw "拒绝读取带链接的运行时目录：$runtime"
        }
        Copy-Item -LiteralPath $runtime -Destination $previous -Recurse -Force
    }
    try {
        if ($update) { Sync-RuntimeFiles $stagedRuntime $runtime }
        else { [IO.Directory]::Move($stagedRuntime, $runtime) }
        if (!(Test-Path -LiteralPath $bootstrap) -or (Get-FileHash -LiteralPath $bootstrap).Hash -ne (Get-FileHash -LiteralPath $stagedBootstrap).Hash) {
            [IO.File]::Move($stagedBootstrap, $bootstrap, $true)
        }
    } catch {
        if ($update) {
            $keepBackup = $true
            Sync-RuntimeFiles $previous $runtime
            $keepBackup = $false
        } elseif (Test-Path -LiteralPath $runtime) {
            [IO.Directory]::Move($runtime, $stagedRuntime)
        }
        throw
    }
} finally {
    try {
        # 若回滚失败，保留上一份运行时。
        if ((Test-Path -LiteralPath $stage) -and !$keepBackup) {
            if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($stage)) -ne $versionRoot) { throw "无效暂存目录：$stage" }
            Remove-Item -LiteralPath $stage -Recurse -Force
        }
    } finally { $publishLock.Dispose() }
}
Write-Output "已输出 RimUnity $($manifest.version) 内置运行时：$destination"
