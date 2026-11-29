import assert from 'node:assert/strict';
import { mkdir, mkdtemp, readFile, readdir, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { after, before, describe, it } from 'node:test';
import { bundledBridgeVersion, installBridge } from '../src/bridge-install.ts';
import { claudeCodeCommand, install, usage } from '../src/cli.ts';
import { minimumBridgeVersion } from '../src/version.ts';

const notRunning = (): Promise<boolean> => Promise.resolve(false);

describe('bridge install', () => {
  let root: string;
  let game: string;
  let bundle: string;

  before(async () => {
    root = await mkdtemp(join(tmpdir(), 'probably-stolen-bridge-'));
    game = join(root, 'Probably Stolen');
    bundle = join(root, 'bridge');
    await mkdir(game, { recursive: true });
    await writeFile(join(game, 'Probably Stolen.exe'), '');
    await mkdir(bundle);
    await writeFile(join(bundle, 'ProbablyStolenMcpBridge.dll'), 'dll bytes');
    await writeFile(join(bundle, 'manifest.xml'), '<Manifest />');
    await writeFile(join(bundle, 'bridge-version.txt'), String(minimumBridgeVersion));
  });
  after(async () => { await rm(root, { recursive: true, force: true }); });

  it('copies the bundled bridge into the Mods folder and reports its version', async () => {
    const result = await installBridge({ gameDirectory: game, bundleDirectory: bundle, isGameRunning: notRunning });
    assert.deepEqual(result, { modFolder: join(game, 'Mods', 'ProbablyStolenMcpBridge'), bridgeVersion: minimumBridgeVersion });
    assert.deepEqual((await readdir(result.modFolder)).sort(), ['ProbablyStolenMcpBridge.dll', 'manifest.xml']);
    assert.equal(await readFile(join(result.modFolder, 'ProbablyStolenMcpBridge.dll'), 'utf8'), 'dll bytes');
  });

  it('replaces an older install', async () => {
    await writeFile(join(bundle, 'ProbablyStolenMcpBridge.dll'), 'new dll');
    const { modFolder } = await installBridge({ gameDirectory: game, bundleDirectory: bundle, isGameRunning: notRunning });
    assert.equal(await readFile(join(modFolder, 'ProbablyStolenMcpBridge.dll'), 'utf8'), 'new dll');
  });

  it('refuses while the game runs, for a folder without the game, and for a missing or old bundle', async () => {
    await assert.rejects(installBridge({ gameDirectory: game, bundleDirectory: bundle, isGameRunning: () => Promise.resolve(true) }), /Close Probably Stolen/);
    await assert.rejects(installBridge({ gameDirectory: root, bundleDirectory: bundle, isGameRunning: notRunning }), /does not contain Probably Stolen\.exe/);
    await assert.rejects(installBridge({ gameDirectory: game, bundleDirectory: join(root, 'none'), isGameRunning: notRunning }), /no prebuilt bridge/);

    const old = join(root, 'old-bundle');
    await mkdir(old);
    for (const file of ['ProbablyStolenMcpBridge.dll', 'manifest.xml']) await writeFile(join(old, file), '');
    await writeFile(join(old, 'bridge-version.txt'), String(minimumBridgeVersion - 1));
    assert.equal(await bundledBridgeVersion(old), minimumBridgeVersion - 1);
    await assert.rejects(installBridge({ gameDirectory: game, bundleDirectory: old, isGameRunning: notRunning }), /needs/);
  });

  it('prints the next steps, including the client command for the platform', async () => {
    const lines: string[] = [];
    // install() checks the real process list, so only run it where the game cannot be running.
    if (process.platform !== 'win32') {
      await install(line => lines.push(line), { gameDirectory: game, bundleDirectory: bundle });
      assert.match(lines.join('\n'), /enable "Probably Stolen MCP Bridge"/);
      assert.match(lines.join('\n'), /claude mcp add probably-stolen -- npx -y probably-stolen-mcp/);
    }
    assert.equal(claudeCodeCommand('win32'), 'claude mcp add probably-stolen -- cmd /c npx -y probably-stolen-mcp');
    assert.equal(claudeCodeCommand('linux'), 'claude mcp add probably-stolen -- npx -y probably-stolen-mcp');
    assert.match(usage, /probably-stolen-mcp install/);
  });
});
