import { execFile } from 'node:child_process';
import { copyFile, cp, mkdir, mkdtemp, open, readFile, rename, rm, stat } from 'node:fs/promises';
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
    // Unknown. The install still refuses cleanly if the game turns out to hold the DLL open.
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

/** The bridge version an installed manifest declares (`<ModVersion>0.N.0</ModVersion>`), if any. */
export async function installedBridgeVersion(modFolder: string): Promise<number | undefined> {
  let manifest: string;
  try {
    manifest = await readFile(join(modFolder, 'manifest.xml'), 'utf8');
  } catch (error) {
    if (errorCode(error) === 'ENOENT' || errorCode(error) === 'ENOTDIR') return undefined;
    throw error;
  }
  const version = /<ModVersion>\s*0\.(\d+)\.\d+\s*<\/ModVersion>/.exec(manifest)?.[1];
  return version === undefined ? undefined : Number(version);
}

export type BridgeInstallOptions = {
  gameDirectory: string;
  /** Folder holding the prebuilt bridge files and their version file. */
  bundleDirectory: string;
  isGameRunning?: () => Promise<boolean>;
  /** Replace an installed bridge even when it is newer than the bundled one. */
  force?: boolean;
};

export type BridgeInstallResult = { modFolder: string; bridgeVersion: number };

/** Errors Windows gives when another process (the game) holds a file open. */
const inUseErrors = new Set(['EPERM', 'EBUSY', 'EACCES']);

/**
 * Copies the prebuilt bridge into the game's Mods folder. Refuses while the game runs, because the
 * game keeps the DLL open, refuses a bundle older than this server needs, and refuses to replace a
 * newer installed bridge unless forced.
 */
export async function installBridge({
  gameDirectory, bundleDirectory, isGameRunning: running = isGameRunning, force = false,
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

  const mods = join(gameDirectory, 'Mods');
  await mkdir(mods, { recursive: true });
  const modFolder = join(mods, modFolderName);
  const lockPath = join(gameDirectory, '.probably-stolen-mcp-install.lock');
  const lock = await open(lockPath, 'wx').catch((error: unknown) => {
    if (errorCode(error) !== 'EEXIST') throw error;
    throw new Error(`Another bridge installation owns ${lockPath}. If that installer exited, remove its stale lock before retrying.`, { cause: error });
  });
  try {
    const installed = await installedBridgeVersion(modFolder);
    if (!force && installed !== undefined && installed > bridgeVersion) {
      throw new Error(`The game already has bridge version ${String(installed)}, newer than this package's ${String(bridgeVersion)}. ` +
        'Run `npx -y probably-stolen-mcp@latest install`, or add --force to install the older bridge anyway.');
    }
    await replaceBridge(gameDirectory, modFolder, bundleDirectory, running);
  } finally {
    await lock.close();
    await rm(lockPath, { force: true });
  }
  return { modFolder, bridgeVersion };
}

async function replaceBridge(gameDirectory: string, modFolder: string, bundleDirectory: string, running: () => Promise<boolean>): Promise<void> {
  const staging = await mkdtemp(join(gameDirectory, '.probably-stolen-mcp-install-'));
  const prepared = join(staging, 'new');
  const backup = join(staging, 'previous');
  const recovery = { keepBackup: false };
  try {
    const previouslyInstalled = await exists(modFolder);
    if (previouslyInstalled) await cp(modFolder, prepared, { recursive: true, verbatimSymlinks: true });
    else await mkdir(prepared);
    for (const file of bridgeFiles) {
      const target = join(prepared, file);
      await rm(target, { force: true });
      await copyFile(join(bundleDirectory, file), target);
    }
    if (await running()) throw new Error('Close Probably Stolen before installing the prepared bridge.');
    if (previouslyInstalled) await rename(modFolder, backup);
    try {
      await rename(prepared, modFolder);
    } catch (error) {
      if (previouslyInstalled) {
        try { await rename(backup, modFolder); }
        catch (rollbackError) {
          recovery.keepBackup = true;
          throw new Error(`The previous bridge is intact at "${backup}". Restore that folder to "${modFolder}" before launching the game.`, { cause: rollbackError });
        }
      }
      throw error;
    }
  } catch (error) {
    if (inUseErrors.has(errorCode(error) ?? '')) {
      throw new Error(`Could not replace the bridge in "${modFolder}" because a file there is in use. Close Probably Stolen and run install again.`, { cause: error });
    }
    throw error;
  } finally {
    if (!recovery.keepBackup) await rm(staging, { recursive: true, force: true }).catch(() => undefined);
  }
}
