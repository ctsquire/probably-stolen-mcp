import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtemp, readFile, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { Client } from '@modelcontextprotocol/sdk/client/index.js';
import { StdioClientTransport } from '@modelcontextprotocol/sdk/client/stdio.js';
import { z } from 'zod';
import { guideUri } from '../src/guide.ts';
import { startFakeGame } from './helpers/fake-game.ts';

// Run against the actual release archive. The child gets no system Node or npm on PATH.
const bundle = process.argv[2];
if (!bundle) throw new Error('Pass the path to the Windows .mcpb release asset.');
const profile = await mkdtemp(join(tmpdir(), 'Workshop player '));
const game = await startFakeGame(() => ({ ok: true, atMainMenu: true }));
const client = new Client({ name: 'workshop-install-test', version: '1' });
const launchConfig = z.object({ command: z.string(), args: z.array(z.string()) });
try {
  const script = fileURLToPath(new URL('../windows/connect.ps1', import.meta.url));
  // Let Windows PowerShell load its own built-in modules when npm was launched from PowerShell 7.
  const env = Object.fromEntries(Object.entries(process.env).filter(([key]) => key.toUpperCase() !== 'PSMODULEPATH'));
  const setup = () => launchConfig.parse(JSON.parse(execFileSync('powershell.exe', [
    '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', script, '-Client', 'Other', '-BundlePath', resolve(bundle),
  ], { env: { ...env, LOCALAPPDATA: profile }, encoding: 'utf8' })));
  const launch = setup();
  assert.deepEqual(setup(), launch);
  const directory = dirname(launch.command);
  const manifest = z.object({ server: z.object({ mcp_config: launchConfig }) }).parse(
    JSON.parse(await readFile(join(directory, 'manifest.json'), 'utf8')));
  const expand = (value: string) => resolve(value.replace('${__dirname}', directory));
  assert.equal(expand(manifest.server.mcp_config.command), launch.command);
  assert.deepEqual(manifest.server.mcp_config.args.map(expand), launch.args);
  await client.connect(new StdioClientTransport({
    ...launch, cwd: profile, env: { PATH: '', PROBABLY_STOLEN_BRIDGE_DIR: game.directory },
  }));
  const result = await client.callTool({ name: 'get_live_shop', arguments: {} });
  assert.ok(!result.isError);
  z.object({ atMainMenu: z.literal(true) }).parse(result.structuredContent);
  const guide = await client.readResource({ uri: guideUri });
  assert.ok(guide.contents.length > 0);
  console.log('Packaged server connected over stdio and reported the simulated main menu.');
} finally {
  await client.close();
  await game.stop();
  await rm(profile, { recursive: true, force: true });
}
