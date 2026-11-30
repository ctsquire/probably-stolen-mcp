[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputPath,
    [string]$SubscribedDirectory
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$bridge = Join-Path $repo 'bridge'
$info = Get-Content (Join-Path $bridge 'build-info.json') -Raw | ConvertFrom-Json
$sourceHash = & (Join-Path $repo 'game-bridge/source-hash.ps1')
if ($info.sourceSha256 -ne $sourceHash) { throw 'Rebuild bridge/ from the current source with build.ps1 -Bundle.' }
$files = [ordered]@{ 'ProbablyStolenMcpBridge.dll' = $info.dllSha256; 'manifest.xml' = $info.manifestSha256 }
foreach ($file in $files.Keys) {
    if ((Get-FileHash -LiteralPath (Join-Path $bridge $file)).Hash -ne $files[$file]) {
        throw "The bundled $file does not match its build fingerprint."
    }
    if ($SubscribedDirectory -and (Get-FileHash -LiteralPath (Join-Path $SubscribedDirectory $file)).Hash -ne $files[$file]) {
        throw "The Steam subscription's $file differs from this release."
    }
}
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
New-Item -ItemType Directory -Path (Split-Path -Parent $output) -Force | Out-Null
Compress-Archive -LiteralPath @((Join-Path $bridge 'ProbablyStolenMcpBridge.dll'), (Join-Path $bridge 'manifest.xml'), (Join-Path $bridge 'build-info.json')) -DestinationPath $output -Force
Write-Output $output
