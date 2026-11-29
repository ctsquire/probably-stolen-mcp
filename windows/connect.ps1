# Connect a native Windows MCP client to the server distributed with the Workshop release.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Codex', 'ClaudeCode', 'Other')][string]$Client,
    [string]$BundlePath
)
$ErrorActionPreference = 'Stop'
$installRoot = [IO.Directory]::CreateDirectory((Join-Path $env:LOCALAPPDATA 'ProbablyStolenMCP')).FullName
$stage = Join-Path $installRoot ([guid]::NewGuid().ToString())
[void][IO.Directory]::CreateDirectory($stage)
$asset = $null
try {
    if (!$BundlePath) {
        $release = Invoke-RestMethod 'https://api.github.com/repos/ctsquire/probably-stolen-mcp/releases/latest'
        $asset = $release.assets | Where-Object name -eq 'probably-stolen-win-x64.mcpb'
        if (!$asset -or $asset.digest -notmatch '^sha256:[a-fA-F0-9]{64}$') {
            throw 'The latest release does not have a Windows MCP bundle with a SHA-256 digest.'
        }
        $BundlePath = Join-Path $stage 'download.mcpb'
        Invoke-WebRequest -UseBasicParsing $asset.browser_download_url -OutFile $BundlePath
    }
    $digest = (Get-FileHash -LiteralPath $BundlePath -Algorithm SHA256).Hash
    if ($asset -and "sha256:$digest" -ne $asset.digest) { throw 'The downloaded bundle failed its SHA-256 check.' }
    $installed = Join-Path $installRoot $digest.Substring(0, 16)
    if (!(Test-Path -LiteralPath $installed)) {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $unpacked = Join-Path $stage 'unpacked'
        [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $BundlePath).Path, $unpacked)
        if (!(Test-Path "$unpacked/node.exe") -or !(Test-Path "$unpacked/dist/main.js")) {
            throw 'The archive is missing the Windows runtime or server.'
        }
        try { [IO.Directory]::Move($unpacked, $installed) }
        catch [IO.IOException] { if (![IO.Directory]::Exists($installed)) { throw } }
    }
} finally {
    if ((Split-Path $stage -Parent) -eq $installRoot -and (Split-Path $stage -Leaf) -as [guid]) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}

$runtime = Join-Path $installed 'node.exe'
$entry = Join-Path $installed 'dist\main.js'
if ($Client -eq 'Other') {
    @{ command = $runtime; args = @($entry) } | ConvertTo-Json
    return
}
if ($Client -eq 'Codex') {
    $cli = (Get-Command codex -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
    if (!$cli) {
        $app = Get-AppxPackage -Name OpenAI.Codex | Select-Object -First 1
        if ($app) { $cli = Join-Path $app.InstallLocation 'app\resources\codex.exe' }
    }
    if (!$cli -or !(Test-Path -LiteralPath $cli)) { throw 'Could not find Codex. Use -Client Other for the local MCP settings.' }
    $servers = & $cli mcp list --json
    if ($LASTEXITCODE -ne 0) { throw 'Could not read the Codex MCP settings.' }
    $existing = ($servers | Out-String | ConvertFrom-Json) | Where-Object name -eq 'probably-stolen'
    if ($existing) {
        if ($existing.transport.command -eq $runtime -and @($existing.transport.args).Count -eq 1 -and $existing.transport.args[0] -eq $entry) {
            Write-Output 'This bundle is already registered in Codex.'
            return
        }
        throw 'A different probably-stolen entry exists. Inspect it with codex mcp get probably-stolen before switching versions.'
    }
    & $cli mcp add probably-stolen -- $runtime $entry
} else {
    $cli = (Get-Command claude -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
    if (!$cli) { $cli = Join-Path $env:USERPROFILE '.local\bin\claude.exe' }
    if (!(Test-Path -LiteralPath $cli)) { throw 'Could not find Claude Code. Use -Client Other for the local MCP settings.' }
    & $cli mcp add --scope user --transport stdio probably-stolen -- $runtime $entry
    if ($LASTEXITCODE -ne 0) {
        $details = & $cli mcp get probably-stolen
        if ($LASTEXITCODE -eq 0 -and ($details.Trim() -contains "Command: $runtime") -and ($details.Trim() -contains "Args: $entry")) {
            Write-Output 'This bundle is already registered in Claude Code.'
            return
        }
        throw 'Could not add the Claude Code server. Inspect any existing entry with claude mcp get probably-stolen before switching versions.'
    }
}
if ($LASTEXITCODE -ne 0) { throw "Could not register probably-stolen in $Client. Check existing entries with the client's mcp get command." }
Write-Output 'Start a new chat and ask it to call get_live_shop with the game at the main menu.'
