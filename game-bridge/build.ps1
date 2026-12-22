param(
    # Folder containing Probably Stolen.exe. Found through Steam when omitted.
    [string] $GameDirectory,
    [string] $OutputPath = (Join-Path $PSScriptRoot 'bin\ProbablyStolenMcpBridge.dll'),
    # Also copy the DLL and manifest into the game's Mods folder. The game must be closed.
    [switch] $Install,
    # Also copy the DLL, manifest, bridge version and source and DLL fingerprints into the repository's
    # bridge folder, which is committed and which the npm package ships for `npx probably-stolen-mcp install`.
    [switch] $Bundle,
    # Extra compiler symbols, for example BRIDGE_FAULT_TEST for the error-reply test command.
    [string[]] $Define = @()
)

$ErrorActionPreference = 'Stop'

function Find-SteamGame {
    $steam = $env:STEAM_DIR
    if (-not $steam) {
        $key = Get-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -Name SteamPath -ErrorAction SilentlyContinue
        if ($key) { $steam = $key.SteamPath }
    }
    if (-not $steam) { return $null }
    $libraries = @($steam)
    $vdf = Join-Path $steam 'steamapps\libraryfolders.vdf'
    if (Test-Path -LiteralPath $vdf) {
        foreach ($match in [regex]::Matches((Get-Content -LiteralPath $vdf -Raw), '"path"\s+"((?:[^"\\]|\\.)*)"')) {
            $libraries += ($match.Groups[1].Value -replace '\\(.)', '$1')
        }
    }
    foreach ($library in $libraries) {
        $candidate = Join-Path $library 'steamapps\common\Probably Stolen'
        if (Test-Path -LiteralPath (Join-Path $candidate 'Probably Stolen.exe') -PathType Leaf) { return $candidate }
    }
    return $null
}

if (-not $GameDirectory) {
    $GameDirectory = Find-SteamGame
    if (-not $GameDirectory) { throw 'Could not find Probably Stolen through Steam. Pass -GameDirectory with the folder containing Probably Stolen.exe.' }
    Write-Host "Using the game at $GameDirectory"
}
$game = (Resolve-Path -LiteralPath $GameDirectory).Path
$managed = Join-Path $game 'Probably Stolen_Data\Managed'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The 64-bit .NET Framework C# compiler is required.'
}

$references = @(
    'Assembly-CSharp.dll',
    'Assembly-CSharp-firstpass.dll',
    'UnityEngine.CoreModule.dll',
    'UnityEngine.UI.dll',
    'UnityEngine.UIModule.dll',
    'UnityEngine.TextRenderingModule.dll',
    'Unity.TextMeshPro.dll',
    'UnityEngine.dll',
    'UnityEngine.JSONSerializeModule.dll',
    'UnityEngine.ScreenCaptureModule.dll',
    'UnityEngine.ImageConversionModule.dll',
    'Newtonsoft.Json.dll',
    'netstandard.dll'
) | ForEach-Object {
    $assembly = Join-Path $managed $_
    if (!(Test-Path -LiteralPath $assembly -PathType Leaf)) {
        throw "Missing managed game assembly: $assembly"
    }
    '/reference:' + $assembly
}

New-Item -ItemType Directory -Force -Path (Split-Path -Parent $OutputPath) | Out-Null
$sources = Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | Sort-Object Name | Select-Object -ExpandProperty FullName
$defines = if ($Define.Count -gt 0) { @('/define:' + ($Define -join ';')) } else { @() }
& $compiler /nologo /target:library /nowarn:0649 $defines ('/out:' + $OutputPath) $references $sources
if ($LASTEXITCODE -ne 0) { throw "Bridge compilation failed with exit code $LASTEXITCODE." }
Write-Host "Built $OutputPath"

$manifest = Join-Path $PSScriptRoot 'manifest.xml'

if ($Bundle) {
    if ($Define.Count -gt 0) { throw 'Do not bundle a build made with test symbols (-Define).' }
    $source = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'ProbablyStolenMcpBridge.cs') -Raw
    $version = [regex]::Match($source, 'BridgeVersion\s*=\s*(\d+)').Groups[1].Value
    if (-not $version) { throw 'Could not read BridgeVersion from ProbablyStolenMcpBridge.cs.' }
    if ((Get-Content -LiteralPath $manifest -Raw) -notmatch "<ModVersion>0\.$version\.0</ModVersion>") {
        throw "manifest.xml must have ModVersion 0.$version.0 to match BridgeVersion $version."
    }
    $bundleFolder = Join-Path (Split-Path -Parent $PSScriptRoot) 'bridge'
    New-Item -ItemType Directory -Force -Path $bundleFolder | Out-Null
    Copy-Item -LiteralPath $OutputPath -Destination (Join-Path $bundleFolder 'ProbablyStolenMcpBridge.dll') -Force
    Copy-Item -LiteralPath $manifest -Destination (Join-Path $bundleFolder 'manifest.xml') -Force
    [IO.File]::WriteAllText((Join-Path $bundleFolder 'bridge-version.txt'), $version)
    $sourceHash = & (Join-Path $PSScriptRoot 'source-hash.ps1')
    [IO.File]::WriteAllText((Join-Path $bundleFolder 'bridge-source.sha256'), $sourceHash)
    # The DLL's own fingerprint, checked by the bundle test; CI also refuses a DLL change without a bridge source change.
    $dllHash = (Get-FileHash -LiteralPath (Join-Path $bundleFolder 'ProbablyStolenMcpBridge.dll') -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText((Join-Path $bundleFolder 'bridge-dll.sha256'), $dllHash)
    $steamApps = Split-Path -Parent (Split-Path -Parent $game)
    $appManifest = Join-Path $steamApps 'appmanifest_4348910.acf'
    $steamBuild = if (Test-Path -LiteralPath $appManifest -PathType Leaf) {
        [regex]::Match((Get-Content -LiteralPath $appManifest -Raw), '"buildid"\s+"(\d+)"').Groups[1].Value
    }
    $buildInfo = [ordered]@{
        steamBuild = $steamBuild
        compiler = (Get-Item -LiteralPath $compiler).VersionInfo.FileVersion
        sourceSha256 = $sourceHash
        dllSha256 = $dllHash
        manifestSha256 = (Get-FileHash -LiteralPath $manifest).Hash.ToLowerInvariant()
    }
    [IO.File]::WriteAllText((Join-Path $bundleFolder 'build-info.json'), (($buildInfo | ConvertTo-Json) + "`n").Replace("`r`n", "`n"))
    Write-Host "Bundled bridge version $version into $bundleFolder. Commit the bridge folder with your change."
}

if ($Install) {
    if (Get-Process -Name 'Probably Stolen' -ErrorAction SilentlyContinue) {
        throw 'Close Probably Stolen before installing the bridge; the game keeps the DLL open.'
    }
    $modFolder = Join-Path $game 'Mods\ProbablyStolenMcpBridge'
    New-Item -ItemType Directory -Force -Path $modFolder | Out-Null
    Copy-Item -LiteralPath $OutputPath -Destination (Join-Path $modFolder 'ProbablyStolenMcpBridge.dll') -Force
    Copy-Item -LiteralPath $manifest -Destination (Join-Path $modFolder 'manifest.xml') -Force
    Write-Host "Installed the bridge into $modFolder"
}
