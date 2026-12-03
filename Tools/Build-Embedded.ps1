param([Parameter(Mandatory)][string]$GameRoot, [Parameter(Mandatory)][string]$HarmonyPath, [string]$RuntimeDirectory = '', [string]$OutputDirectory = '', [string]$BuiltAtUtc = '')
$ErrorActionPreference = 'Stop'
$buildArgs = @('embedded', '--game', $GameRoot, '--harmony', $HarmonyPath)
if ($RuntimeDirectory) { $buildArgs += @('--runtime', $RuntimeDirectory) }
if ($OutputDirectory) { $buildArgs += @('--output', $OutputDirectory) }
if ($BuiltAtUtc) { $buildArgs += @('--built-at', $BuiltAtUtc) }
& dotnet run --project (Join-Path $PSScriptRoot 'Build/RimUnity.Build.csproj') --configuration Release -- @buildArgs
if ($LASTEXITCODE -ne 0) { throw '内置运行时编译失败。' }
