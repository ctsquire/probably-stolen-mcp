# Connect a native Windows MCP client to the server distributed with the Workshop release.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Codex', 'ClaudeCode', 'Other')][string]$Client,
    [string]$BundlePath,
    [ValidatePattern('^v[0-9]+\.[0-9]+\.[0-9]+$')][string]$Version,
    [switch]$Upgrade
)
$ErrorActionPreference = 'Stop'
$releaseTag = '@RELEASE_TAG@' # Set when CI copies this script to a release.
if (!$Version -and $releaseTag -match '^v[0-9]+\.[0-9]+\.[0-9]+$') { $Version = $releaseTag }
$installRoot = [IO.Directory]::CreateDirectory((Join-Path $env:LOCALAPPDATA 'ProbablyStolenMCP')).FullName
$stage = Join-Path $installRoot ([guid]::NewGuid().ToString())
[void][IO.Directory]::CreateDirectory($stage)
$asset = $null
try {
    if (!$BundlePath) {
        if (!$Version) { throw 'Pass -Version with the Workshop release tag or -BundlePath with a local bundle.' }
        $release = Invoke-RestMethod "https://api.github.com/repos/ctsquire/probably-stolen-mcp/releases/tags/$Version"
        $asset = $release.assets | Where-Object name -eq 'probably-stolen-win-x64.mcpb'
        if (!$asset -or $asset.digest -notmatch '^sha256:[a-fA-F0-9]{64}$') {
            throw "Release $Version does not have a Windows MCP bundle with a SHA-256 digest."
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

function Test-WorkshopRegistration($command, $arguments) {
    if (!$command -or @($arguments).Count -ne 1 -or (Split-Path $command -Leaf) -ne 'node.exe') { return $false }
    $folder = Split-Path $command -Parent
    return (Split-Path $folder -Parent) -eq $installRoot -and (Split-Path $folder -Leaf) -match '^[a-f0-9]{16}$' -and
        $arguments[0] -eq (Join-Path $folder 'dist\main.js')
}

function Save-UpdatedConfig($path, $previous, $contents) {
    $tempConfig = "$path.$([guid]::NewGuid().ToString('N')).tmp"
    $backup = "$tempConfig.bak"
    try {
        [IO.File]::WriteAllText($tempConfig, $contents, [Text.UTF8Encoding]::new($false))
        if ([IO.File]::ReadAllText($path) -cne $previous) { throw 'The client settings changed. Run the connector again.' }
        [IO.File]::Replace($tempConfig, $path, $backup)
    } finally {
        if (Test-Path -LiteralPath $tempConfig) { Remove-Item -LiteralPath $tempConfig -Force }
        if (Test-Path -LiteralPath $backup) { Remove-Item -LiteralPath $backup -Force }
    }
}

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
        if (!$Upgrade -or !(Test-WorkshopRegistration $existing.transport.command $existing.transport.args)) {
            throw 'A different probably-stolen entry exists. For a Workshop-managed entry rerun with -Upgrade. Inspect other entries with codex mcp get probably-stolen.'
        }
        $configDir = if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $env:USERPROFILE '.codex' }
        $configPath = Join-Path $configDir 'config.toml'
        $config = [IO.File]::ReadAllText($configPath)
        # Match only the server table and leave its nested environment and tools tables intact.
        $section = [regex]::Match($config, '(?ms)^\[mcp_servers\.probably-stolen\][^\r\n]*\r?\n(?<settings>.*?)(?=^\[|\z)')
        $settings = $section.Groups['settings']
        $commandLine = [regex]::new('(?m)^[ \t]*command[ \t]*=[^\r\n]*')
        $argsLine = [regex]::new('(?m)^[ \t]*args[ \t]*=[ \t]*\[[^\r\n]*\][^\r\n]*')
        if (!$section.Success -or $commandLine.Matches($settings.Value).Count -ne 1 -or $argsLine.Matches($settings.Value).Count -ne 1) {
            throw 'The Codex config uses a layout this connector cannot migrate. Inspect it with codex mcp get probably-stolen.'
        }
        $updated = $commandLine.Replace($settings.Value, [System.Text.RegularExpressions.MatchEvaluator]{ param($m) 'command = ' + (ConvertTo-Json -InputObject $runtime -Compress) })
        $updated = $argsLine.Replace($updated, [System.Text.RegularExpressions.MatchEvaluator]{ param($m) 'args = ' + (ConvertTo-Json -InputObject @($entry) -Compress) })
        Save-UpdatedConfig $configPath $config ($config.Substring(0, $settings.Index) + $updated + $config.Substring($settings.Index + $settings.Length))
        Write-Output 'Updated the Workshop server entry in Codex. Start a new chat and call get_live_shop.'
        return
    }
    & $cli mcp add probably-stolen -- $runtime $entry
} else {
    $cli = (Get-Command claude -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
    if (!$cli) { $cli = Join-Path $env:USERPROFILE '.local\bin\claude.exe' }
    if (!(Test-Path -LiteralPath $cli)) { throw 'Could not find Claude Code. Use -Client Other for the local MCP settings.' }
    $configRoot = if ($env:CLAUDE_CONFIG_DIR) { $env:CLAUDE_CONFIG_DIR } else { $env:USERPROFILE }
    $configPath = Join-Path $configRoot '.claude.json'
    if (Test-Path -LiteralPath $configPath -PathType Leaf) {
        $config = [IO.File]::ReadAllText($configPath)
        $settings = ConvertFrom-Json $config
        $existing = $settings.mcpServers.'probably-stolen'
        if ($existing) {
            if ($existing.command -eq $runtime -and @($existing.args).Count -eq 1 -and $existing.args[0] -eq $entry) {
                Write-Output 'This bundle is already registered in Claude Code.'
                return
            }
            if (!$Upgrade -or !(Test-WorkshopRegistration $existing.command $existing.args)) {
                throw 'A different probably-stolen entry exists. For a Workshop-managed entry rerun with -Upgrade. Inspect other entries with claude mcp get probably-stolen.'
            }
            $existing.command = $runtime
            $existing.args = @($entry)
            Save-UpdatedConfig $configPath $config (ConvertTo-Json $settings -Depth 100)
            Write-Output 'Updated the Workshop server entry in Claude Code. Start a new chat and call get_live_shop.'
            return
        }
    }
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
