# Probably Stolen MCP

Let Claude and other AI assistants play [Probably Stolen – Cyberpunk Shopkeeper Sim](https://store.steampowered.com/app/4348910/) with you: run the shop, serve and haggle with customers, manage stock, scavenge after hours, and look things up on the wiki.

> This is an unofficial fan project. It is not affiliated with, endorsed by, or supported by Questing Goose Studio. You need your own copy of Probably Stolen. The bridge is a mod loaded through the game's own Mods menu; it only uses the game's own actions and does not edit saves.

## What you can ask

- "Open the shop and serve customers until closing. Don't sell anything below what we paid."
- "What does this customer want? Is their price fair?"
- "Scavenge the Dumping Ground tonight and bring back anything worth selling."
- "How much do I need to buy the shop, and how close am I?"
- "What's the best way to make money early on?" (answered from the wiki)

The game saves when you sleep, as it normally does. Claude is told never to sleep in a save you only asked it to look at.

## Windows quick start

1. [Subscribe to the bridge on Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3848134342). In the game's **Mods** menu, enable **Probably Stolen MCP Bridge**, approve file access, and restart the game through Steam. Stay at the main menu.
2. **Claude Desktop** users can [download the Windows x64 extension](https://github.com/ctsquire/probably-stolen-mcp/releases/latest/download/probably-stolen-win-x64.mcpb), open it with Claude Desktop and click **Install**. The extension includes Node.js and registers the local server for you.

   **Codex or Claude Code** users can paste this instruction into the AI app on their Windows PC.

   > Connect this app to Probably Stolen using the Windows Workshop setup at https://github.com/ctsquire/probably-stolen-mcp/blob/main/docs/connect-windows.md. Use the setup command for this app, then call get_live_shop and tell me whether I'm at the main menu.

3. If the app asks for a fresh chat, open one and ask **“Use get_live_shop. Am I at the main menu?”** A connected game at the menu reports `atMainMenu: true`.

The Workshop connection includes the Windows x64 runtime. [Other local MCP clients and setup troubleshooting](docs/connect-windows.md).

### Manual installation with npm

You need [Node.js](https://nodejs.org/) 22.18 or newer and the Steam version of Probably Stolen.

1. Close the game, then install the bridge mod. This finds the game through Steam and copies the mod into its `Mods` folder:

   ```powershell
   npx -y probably-stolen-mcp install
   ```

2. Start the game. Under **Mods**, enable **Probably Stolen MCP Bridge**, then restart the game through Steam (the game's [mod activation flow](https://github.com/dragonpan2/probably-stolen-modding#run-the-game-and-activate-the-mod)).
3. Add the server to Claude Code:

   ```powershell
   claude mcp add probably-stolen -- cmd /c npx -y probably-stolen-mcp
   ```

   For a manual Claude Desktop setup, see [below](#connect-to-claude-desktop).
4. Start a new chat and ask Claude to check the game. At the main menu it should report `atMainMenu: true`.

To update, close the game and run `npx -y probably-stolen-mcp@latest install` again. The server itself updates the next time your client starts it.

| If you see | What to check |
| --- | --- |
| The client can't start the server | Run `node --version` (22.18 or newer). In Claude Code, run `claude mcp list` and start a new chat. Claude Desktop keeps its own server list, which its Code tab also uses: open **Settings → Developer** to see the server's log. |
| `Cannot find module` in the server's log | The client's entry runs a file that was moved or deleted. Replace the entry with the one [below](#connect-to-claude-desktop). |
| `'probably-stolen-mcp' is not recognized` | `npx` was run inside a checkout of this repository, where it looks for a local copy. Run it from another folder, or run `npm run build` and `node dist/main.js`. |
| `install` cannot find the game | Set `PROBABLY_STOLEN_GAME_DIR` to the folder containing `Probably Stolen.exe` (in Steam: **Properties → Installed Files → Browse**) and run it again. |
| `install` says to close the game | The game keeps the mod open while it runs. Quit it and run `install` again. |
| `npm` or `npx` "cannot be loaded because running scripts is disabled" | Use `npx.cmd` instead of `npx` in PowerShell. |
| The bridge did not start or respond | With the game running, check that the mod is enabled under **Mods** and restart the game after enabling it. |
| The bridge version is too old | Close the game, run `npx -y probably-stolen-mcp@latest install`, and restart. |

## Connect to Claude Desktop

Windows Workshop subscribers can install the extension in the [Windows quick start](#windows-quick-start). If you installed the bridge manually with npm, add the server to `claude_desktop_config.json` (**Settings → Developer → Edit Config** in Claude Desktop) and restart Claude:

```json
{
  "mcpServers": {
    "probably-stolen": {
      "command": "npx",
      "args": ["-y", "probably-stolen-mcp"]
    }
  }
}
```

Any other MCP client that launches local servers over stdio can run `npx -y probably-stolen-mcp` the same way. Set `PROBABLY_STOLEN_GAME_DIR` if the game is not in a Steam library, `STEAM_DIR` if Steam is in an unusual folder, and `PROBABLY_STOLEN_BRIDGE_DIR` if the game's `ModData` folder is elsewhere (for example [under Proton](#linux-and-steam-deck-proton)). The wiki and achievement tools work without the game.

## Look without touching your save

To let Claude read the game without being able to change anything, start the server with `PROBABLY_STOLEN_READ_ONLY=1`. Only tools that read the game are offered: shop status, the report, inventory, saves, screenshots, the wiki and achievements. Actions such as trading, moving items, or sleeping (which saves) are not available at all.

```powershell
claude mcp add probably-stolen-readonly -e PROBABLY_STOLEN_READ_ONLY=1 -- cmd /c npx -y probably-stolen-mcp
```

In Claude Desktop, add `"env": { "PROBABLY_STOLEN_READ_ONLY": "1" }` to the server entry.

## Linux and Steam Deck (Proton)

The game runs under Proton and loads the bridge like on Windows. The server runs natively with Node.js. This setup has had less testing than Windows, so please [report](https://github.com/ctsquire/probably-stolen-mcp/issues) anything that doesn't work.

1. Close the game and run `npx -y probably-stolen-mcp install`. It finds the game in your Steam libraries (`~/.steam/steam` or `~/.local/share/Steam`). On Linux it cannot check whether the game is running, so make sure it is closed.
2. Enable the mod in the game's **Mods** menu and restart the game, as above.
3. The game writes its mod data inside the Proton prefix, so point the server there:

   ```sh
   export PROBABLY_STOLEN_BRIDGE_DIR="$HOME/.steam/steam/steamapps/compatdata/4348910/pfx/drive_c/users/steamuser/AppData/LocalLow/Questing Goose Studio/Probably Stolen/ModData/probably_stolen_mcp_bridge"
   claude mcp add probably-stolen -e PROBABLY_STOLEN_BRIDGE_DIR="$PROBABLY_STOLEN_BRIDGE_DIR" -- npx -y probably-stolen-mcp
   ```

   If the game is in a different Steam library, replace `$HOME/.steam/steam` with that library's folder. The folder appears once the game has run with the mod enabled.

## More

- [Tools and live controls](docs/tools.md): every tool, and how live actions, hints and replies work.
- [Playing through the tools](docs/gameplay.md): scavenging, gun orders, bargaining, rent day, and the other systems step by step.
- [Development](docs/development.md): building the bridge, tests, and publishing a release.
- [Changelog](CHANGELOG.md): what changed in each release.

Bug reports and ideas are welcome in [Issues](https://github.com/ctsquire/probably-stolen-mcp/issues). To contribute code, see [CONTRIBUTING.md](CONTRIBUTING.md).

## License

MIT. See [LICENSE](LICENSE). The license covers this project's own code only. Probably Stolen, its name, code, and assets belong to Questing Goose Studio and their respective owners. This project ships no game files, game assemblies, or decompiled game code, and contributions must not add any. The npm package includes the bridge DLL compiled from this project's own source in `game-bridge/`; it references the game's assemblies when loaded but does not contain them.
