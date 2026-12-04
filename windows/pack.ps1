# Run with PowerShell 7 from a Windows x64 checkout after npm run build.
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$outputDir = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$node = (Get-Command node.exe).Source
if ((& $node -p 'process.platform + "-" + process.arch') -ne 'win32-x64') {
    throw 'Packaging requires an x64 Windows Node.js runtime.'
}
$version = (Get-Content "$repo/package.json" -Raw | ConvertFrom-Json).version
$tempRoot = [IO.Path]::GetTempPath()
$stage = [IO.Path]::Combine($tempRoot, "ps-mcp-pack-$([guid]::NewGuid())")
[void][IO.Directory]::CreateDirectory($stage)
try {
    Copy-Item "$repo/package.json", "$repo/package-lock.json", "$repo/LICENSE" -Destination $stage
    Copy-Item "$repo/dist" -Destination $stage -Recurse
    [void][IO.Directory]::CreateDirectory("$stage/docs")
    Copy-Item "$repo/docs/gameplay.md" -Destination "$stage/docs"
    & npm.cmd ci --prefix $stage --omit=dev --ignore-scripts --no-bin-links --no-audit --no-fund
    if ($LASTEXITCODE -ne 0) { throw 'Could not stage production dependencies.' }
    Remove-Item -LiteralPath "$stage/package-lock.json"

    Copy-Item $node -Destination "$stage/node.exe"
    $nodeVersion = & $node --version
    Invoke-WebRequest "https://raw.githubusercontent.com/nodejs/node/$nodeVersion/LICENSE" -OutFile "$stage/NODE-LICENSE"
    $manifest = @{
        manifest_version = '0.3'
        name = 'probably-stolen-mcp'
        display_name = 'Probably Stolen'
        version = $version
        description = 'Play Probably Stolen with Claude on Windows x64. Enable the Steam Workshop bridge, approve file access and restart the game through Steam. This extension includes the runtime. At the main menu, ask Claude to call get_live_shop.'
        author = @{ name = 'probably-stolen-mcp' }
        license = 'MIT'
        tools_generated = $true
        compatibility = @{ platforms = @('win32') }
        server = @{
            type = 'binary'
            entry_point = 'node.exe'
            mcp_config = @{ command = '${__dirname}/node.exe'; args = @('${__dirname}/dist/main.js') }
        }
    }
    $manifest | ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8NoBOM "$stage/manifest.json"
    $archive = Join-Path $outputDir 'probably-stolen-win-x64.mcpb'
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $archive)
    Write-Output $archive
} finally {
    if ((Split-Path $stage -Parent) -eq $tempRoot.TrimEnd('\', '/') -and (Split-Path $stage -Leaf) -like 'ps-mcp-pack-*') {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
