import { execFile } from 'node:child_process';
import { copyFile, mkdir, readFile, rename, stat } from 'node:fs/promises';
import { join } from 'node:path';
import { promisify } from 'node:util';
import { errorCode } from './errors.ts';
import { gameExecutable } from './steam.ts';
import { minimumBridgeVersion } from './version.ts';

/** Files of the prebuilt bridge, shipped in the package's `bridge` folder. */
export const bridgeFiles = ['ProbablyStolenMcpBridge.dll', 'manifest.xml'] as const;
/** Written next to the bundled DLL by `build.ps1 -Bundle`: the bridge version it was built from. */
export const bundleVersionFile = 'bridge-version.txt';
export const modFolderName = 'ProbablyStolenMcpBridge';

const run = promisify(execFile);

/** Whether Probably Stolen is running. Only Windows can tell; elsewhere this reports false. */
export async function isGameRunning(): Promise<boolean> {
  if (process.platform !== 'win32') return false;
  try {
    const { stdout } = await run('tasklist', ['/FI', `IMAGENAME eq ${gameExecutable}`, '/NH', '/FO', 'CSV'], { windowsHide: true });
    return stdout.toLowerCase().includes(`"${gameExecutable.toLowerCase()}"`);
  } catch {
    return false;
  }
}

async function exists(path: string): Promise<boolean> {
  try {
    await stat(path);
    return true;
  } catch (error) {
    if (errorCode(error) === 'ENOENT' || errorCode(error) === 'ENOTDIR') return false;
    throw error;
  }
}

/** The bridge version a bundle folder holds, or undefined when the folder has no complete bundle. */
export async function bundledBridgeVersion(bundleDirectory: string): Promise<number | undefined> {
  for (const file of [...bridgeFiles, bundleVersionFile]) {
    if (!await exists(join(bundleDirectory, file))) return undefined;
  }
  const version = Number.parseInt((await readFile(join(bundleDirectory, bundleVersionFile), 'utf8')).trim(), 10);
  return Number.isInteger(version) ? version : undefined;
}

export type BridgeInstallOptions = {
  gameDirectory: string;
  /** Folder holding the prebuilt bridge files and their version file. */
  bundleDirectory: string;
  isGameRunning?: () => Promise<boolean>;
};

export type BridgeInstallResult = { modFolder: string; bridgeVersion: number };

/**
 * Copies the prebuilt bridge into the game's Mods folder. Refuses while the game runs, because the
 * game keeps the DLL open, and refuses a bundle older than this server needs.
 */
export async function installBridge({
  gameDirectory, bundleDirectory, isGameRunning: running = isGameRunning,
}: BridgeInstallOptions): Promise<BridgeInstallResult> {
  if (!await exists(join(gameDirectory, gameExecutable))) {
    throw new Error(`"${gameDirectory}" does not contain ${gameExecutable}.`);
  }
  const bridgeVersion = await bundledBridgeVersion(bundleDirectory);
  if (bridgeVersion === undefined) {
    throw new Error('This copy has no prebuilt bridge. Install the published package (npx probably-stolen-mcp install), or build the bridge from source with game-bridge\\build.ps1 -Install.');
  }
  if (bridgeVersion < minimumBridgeVersion) {
    throw new Error(`The bundled bridge is version ${String(bridgeVersion)}, but this server needs ${String(minimumBridgeVersion)}. Rebuild the bundle with game-bridge\\build.ps1 -Bundle.`);
  }
  if (await running()) throw new Error('Close Probably Stolen first: the game keeps the bridge DLL open while it runs.');

  const modFolder = join(gameDirectory, 'Mods', modFolderName);
  await mkdir(modFolder, { recursive: true });
  for (const file of bridgeFiles) {
    // Copy beside the target, then rename, so an interrupted install never leaves half a DLL.
    const target = join(modFolder, file);
    await copyFile(join(bundleDirectory, file), `${target}.tmp`);
    await rename(`${target}.tmp`, target);
  }
  return { modFolder, bridgeVersion };
}
