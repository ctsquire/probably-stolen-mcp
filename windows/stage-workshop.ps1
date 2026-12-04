[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputPath,
    [string]$SubscribedDirectory
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$bridge = Join-Path $repo 'bridge'
$info = Get-Content (Join-Path $bridge 'build-info.json') -Raw | ConvertFrom-Json
if ($info.steamBuild -notmatch '^\d+$' -or [string]::IsNullOrWhiteSpace($info.compiler)) {
    throw 'The release record must identify the installed Steam build and C# compiler.'
}
$sourceHash = & (Join-Path $repo 'game-bridge/source-hash.ps1')
if ($info.sourceSha256 -ne $sourceHash) { throw 'Rebuild bridge/ from the current source with build.ps1 -Bundle.' }
$preview = Join-Path $PSScriptRoot 'workshop-preview.jpg'
$files = [ordered]@{
    'ProbablyStolenMcpBridge.dll' = Join-Path $bridge 'ProbablyStolenMcpBridge.dll'
    'manifest.xml' = Join-Path $bridge 'manifest.xml'
    'preview.jpg' = $preview
}
$info | Add-Member -NotePropertyName previewSha256 -NotePropertyValue (Get-FileHash -LiteralPath $preview).Hash.ToLowerInvariant()
$hashes = @{ 'ProbablyStolenMcpBridge.dll' = $info.dllSha256; 'manifest.xml' = $info.manifestSha256; 'preview.jpg' = $info.previewSha256 }
foreach ($file in $files.Keys) {
    if ((Get-FileHash -LiteralPath $files[$file]).Hash -ne $hashes[$file]) {
        throw "The bundled $file does not match its build fingerprint."
    }
    if ($SubscribedDirectory -and (Get-FileHash -LiteralPath (Join-Path $SubscribedDirectory $file)).Hash -ne $hashes[$file]) {
        throw "The Steam subscription's $file differs from this release."
    }
}
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
New-Item -ItemType Directory -Path (Split-Path -Parent $output) -Force | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$tempZip = "$output.$([guid]::NewGuid()).tmp"
try {
    $archive = [IO.Compression.ZipFile]::Open($tempZip, 'Create')
    try {
        foreach ($file in $files.Keys) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $files[$file], "content/$file")
        }
        $writer = [IO.StreamWriter]::new($archive.CreateEntry('build-info.json').Open())
        try { $writer.WriteLine(($info | ConvertTo-Json)) } finally { $writer.Dispose() }
    } finally { $archive.Dispose() }
    if ([IO.File]::Exists($output)) { [IO.File]::Replace($tempZip, $output, [NullString]::Value) }
    else { [IO.File]::Move($tempZip, $output) }
} finally { [IO.File]::Delete($tempZip) }
Write-Output $output
