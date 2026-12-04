# Connect a Windows AI app to the Workshop bridge

Subscribe to [Workshop item 3848134342](https://steamcommunity.com/sharedfiles/filedetails/?id=3848134342), enable the bridge under **Mods**, approve file access and restart through Steam. Leave the game at the main menu. Steam supplies the in-game mod. The Windows x64 release supplies the AI app's local MCP server.

## Claude Desktop

Open the [Windows x64 extension for v0.15.0](https://github.com/ctsquire/probably-stolen-mcp/releases/download/v0.15.0/probably-stolen-win-x64.mcpb) with Claude Desktop and choose **Install**. The extension includes its own runtime. You can also drag the file into **Settings → Extensions**. Open a new chat and ask “Use get_live_shop. Am I at the main menu?”

## Codex and Claude Code

When a player asks to connect, run the following in native Windows PowerShell on the same PC as the game. Set `$client` to `Codex` or `ClaudeCode` for the app receiving the request. The script uses the app's installed CLI, downloads the packaged runtime and registers the local server for the current user.

```powershell
$client = 'Codex'
$release = 'v0.15.0'
$script = Join-Path $env:TEMP "probably-stolen-connect-$([guid]::NewGuid()).ps1"
Invoke-WebRequest -UseBasicParsing "https://github.com/ctsquire/probably-stolen-mcp/releases/download/$release/connect.ps1" -OutFile $script -ErrorAction Stop
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $script -Client $client
```

If the app's CLI is outside PATH, add its installation directory to this shell's PATH first. If the client has no CLI, run the same command with `-Client Other`. Register the returned absolute `command` and `args` in the app's local stdio MCP settings under `probably-stolen`. To update an existing Workshop-managed Codex or Claude Code connection, use the connector from the new release and add `-Upgrade`. The connector updates the registered command and preserves environment overrides, including `PROBABLY_STOLEN_READ_ONLY`. Inspect a manually configured entry before replacing it.

## Verify the connection

Call `get_live_shop` and look for `atMainMenu: true`. If the new tool is missing, restart the AI app or start a new chat and ask again. If the tool reports a bridge timeout, check that Steam finished downloading the item and that the bridge is enabled, then restart the game through Steam. A successful MCP registration alone only confirms the client setup.

If you previously installed the bridge with npm or from source, the game gives that local copy priority over the Workshop subscription. Close the game, move `Mods/ProbablyStolenMcpBridge` outside the game's `Mods` directory as a backup, then launch through Steam. In **Mods**, enable the Workshop bridge, approve file access if prompted, and restart. For v0.15.0, a successful main-menu check returns `bridgeVersion: 27` and `atMainMenu: true`.
