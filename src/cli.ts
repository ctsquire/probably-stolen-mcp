import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { bundledBridgeVersion, installBridge } from './bridge-install.ts';
import { findGameDirectory } from './steam.ts';
import { minimumBridgeVersion, serverVersion } from './version.ts';

/** The package's `bridge` folder: next to `dist` when installed, next to `src` in a checkout. */
export const defaultBundleDirectory = fileURLToPath(new URL('../bridge/', import.meta.url));

export const usage = `probably-stolen-mcp ${serverVersion}

  probably-stolen-mcp            Start the MCP server over stdio (what an MCP client runs).
  probably-stolen-mcp install    Install the in-game bridge mod into your Probably Stolen folder.
                                 Add --force to replace a newer installed bridge.
  probably-stolen-mcp --help     Show this help.

The game folder is found through Steam. Set PROBABLY_STOLEN_GAME_DIR to use another folder.
Set PROBABLY_STOLEN_READ_ONLY=1 to offer only tools that read the game and cannot change a save.`;

/** The command that adds this server to Claude Code. Native Windows needs cmd /c to run npx. */
export function claudeCodeCommand(platform: NodeJS.Platform = process.platform): string {
  const npx = platform === 'win32' ? 'cmd /c npx' : 'npx';
  return `claude mcp add probably-stolen -- ${npx} -y probably-stolen-mcp`;
}

export async function install(
  log: (line: string) => void = console.log,
  options: { gameDirectory?: string | undefined; bundleDirectory?: string; force?: boolean } = {},
): Promise<void> {
  const configured = options.gameDirectory ?? process.env.PROBABLY_STOLEN_GAME_DIR;
  const gameDirectory = configured ? resolve(configured) : await findGameDirectory();
  if (!gameDirectory) {
    throw new Error('Could not find Probably Stolen in your Steam libraries. Set PROBABLY_STOLEN_GAME_DIR to the folder containing Probably Stolen.exe and run install again.');
  }
  const { modFolder, bridgeVersion } = await installBridge({
    gameDirectory, bundleDirectory: options.bundleDirectory ?? defaultBundleDirectory, force: options.force ?? false,
  });
  log(`Installed the Probably Stolen MCP bridge (version ${String(bridgeVersion)}) into:\n  ${modFolder}\n`);
  log('Next:');
  log('  1. Start Probably Stolen, open Mods, enable "Probably Stolen MCP Bridge", then restart the game.');
  log('  2. Add the server to your MCP client. For Claude Code:');
  log(`       ${claudeCodeCommand()}`);
  log('     For Claude Desktop, add this under "mcpServers" in claude_desktop_config.json:');
  log('       "probably-stolen": { "command": "npx", "args": ["-y", "probably-stolen-mcp"] }');
  log('  3. Ask Claude to call get_live_shop. At the main menu it reports atMainMenu: true.');
}

/** Fails a publish whose package would not carry a usable bridge. */
export async function verifyBundle(bundleDirectory: string = defaultBundleDirectory): Promise<void> {
  const version = await bundledBridgeVersion(bundleDirectory);
  if (version === undefined) throw new Error(`No prebuilt bridge in ${bundleDirectory}. Run npm run bundle-bridge first.`);
  if (version < minimumBridgeVersion) throw new Error(`The bundled bridge is version ${String(version)}; the server needs ${String(minimumBridgeVersion)}.`);
  console.log(`Bundled bridge version ${String(version)} is ready to publish.`);
}
