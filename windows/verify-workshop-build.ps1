# Run with PowerShell 7 on the Windows machine that has the Steam game installed.
# The legacy .NET Framework compiler assigns a timestamp and a new module GUID on every build.
# Compare all bytes after normalizing those values, including the GUID in its generated type name.
#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$GameDirectory)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$info = Get-Content -Raw -LiteralPath (Join-Path $repo 'bridge/build-info.json') | ConvertFrom-Json
$game = (Resolve-Path -LiteralPath $GameDirectory).Path
$steamApps = Split-Path -Parent (Split-Path -Parent $game)
$steamManifest = Get-Content -Raw -LiteralPath (Join-Path $steamApps 'appmanifest_4348910.acf')
$steamBuild = [regex]::Match($steamManifest, '"buildid"\s+"(\d+)"').Groups[1].Value
$compiler = Get-Item -LiteralPath (Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe')
if (!$steamBuild -or $steamBuild -ne $info.steamBuild -or $compiler.VersionInfo.FileVersion -ne $info.compiler) {
    throw "Rebuild verification needs Steam build $($info.steamBuild) and compiler $($info.compiler)."
}

function Get-NormalizedAssembly([string]$path) {
    $bytes = [IO.File]::ReadAllBytes($path)
    $stream = [IO.MemoryStream]::new($bytes)
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
    try {
        $metadata = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        $handle = $metadata.GetModuleDefinition().Mvid
        $mvid = $metadata.GetGuid($handle)
        $guidHeap = [System.Reflection.Metadata.Ecma335.MetadataReaderExtensions]::GetHeapMetadataOffset(
            $metadata, [System.Reflection.Metadata.Ecma335.HeapIndex]::Guid)
        $index = [System.Reflection.Metadata.Ecma335.MetadataTokens]::GetHeapOffset($handle)
        [Array]::Clear($bytes, $pe.PEHeaders.CoffHeaderStartOffset + 4, 4)
        [Array]::Clear($bytes, $pe.PEHeaders.MetadataStartOffset + $guidHeap + 16 * ($index - 1), 16)
        # Latin-1 preserves every byte when replacing the compiler's generated type name.
        $image = [Text.Encoding]::Latin1.GetString($bytes)
        $image.Replace(
            ('<PrivateImplementationDetails>' + $mvid.ToString('B').ToUpperInvariant()),
            ('<PrivateImplementationDetails>' + [guid]::Empty.ToString('B')))
    } finally { $pe.Dispose(); $stream.Dispose() }
}

$directory = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString()))).FullName
$name = 'ProbablyStolenMcpBridge.dll'
$rebuilt = Join-Path $directory $name
try {
    & (Join-Path $repo 'game-bridge/build.ps1') -GameDirectory $game -OutputPath $rebuilt
    $bundled = Join-Path $repo "bridge/$name"
    if ((Get-FileHash $bundled).Hash -ne $info.dllSha256) { throw 'The bundled DLL differs from the release fingerprint.' }
    if (![string]::Equals((Get-NormalizedAssembly $rebuilt), (Get-NormalizedAssembly $bundled), [StringComparison]::Ordinal)) {
        throw 'The rebuilt DLL differs from the bundled DLL after compiler metadata normalization.'
    }
    Write-Output "Verified $name against Steam build $steamBuild and compiler $($info.compiler)."
} finally { [IO.File]::Delete($rebuilt); [IO.Directory]::Delete($directory) }
