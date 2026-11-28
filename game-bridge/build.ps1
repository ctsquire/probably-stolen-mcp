param(
    [Parameter(Mandatory)]
    [string] $GameDirectory,
    [string] $OutputPath = (Join-Path $PSScriptRoot 'bin\ProbablyStolenMcpBridge.dll'),
    # Also copy the DLL and manifest into the game's Mods folder. The game must be closed.
    [switch] $Install,
    # Extra compiler symbols, for example BRIDGE_FAULT_TEST for the error-reply test command.
    [string[]] $Define = @()
)

$ErrorActionPreference = 'Stop'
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

if ($Install) {
    if (Get-Process -Name 'Probably Stolen' -ErrorAction SilentlyContinue) {
        throw 'Close Probably Stolen before installing the bridge; the game keeps the DLL open.'
    }
    $modFolder = Join-Path $game 'Mods\ProbablyStolenMcpBridge'
    New-Item -ItemType Directory -Force -Path $modFolder | Out-Null
    Copy-Item -LiteralPath $OutputPath -Destination (Join-Path $modFolder 'ProbablyStolenMcpBridge.dll') -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'manifest.xml') -Destination (Join-Path $modFolder 'manifest.xml') -Force
    Write-Host "Installed the bridge into $modFolder"
}
