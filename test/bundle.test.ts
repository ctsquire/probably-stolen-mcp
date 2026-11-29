import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readdir, readFile } from 'node:fs/promises';
import { describe, it } from 'node:test';
import { minimumBridgeVersion } from '../src/version.ts';

const source = new URL('../game-bridge/', import.meta.url);
const bundle = new URL('../bridge/', import.meta.url);

/** Same fingerprint as game-bridge/source-hash.ps1: *.cs and manifest.xml in ordinal order, CRLF read as LF. */
async function sourceHash(): Promise<string> {
  const names = (await readdir(source)).filter(name => name.endsWith('.cs') || name === 'manifest.xml')
    .sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
  const hash = createHash('sha256');
  for (const name of names) {
    const text = (await readFile(new URL(name, source))).toString('latin1').replaceAll('\r\n', '\n');
    hash.update(Buffer.from(`${name}\n${text}\n`, 'latin1'));
  }
  return hash.digest('hex');
}

const lf = (text: string): string => text.replaceAll('\r\n', '\n');

describe('committed bridge bundle', () => {
  it('was built from the current bridge source', async () => {
    const recorded = (await readFile(new URL('bridge-source.sha256', bundle), 'utf8')).trim();
    assert.equal(recorded, await sourceHash(),
      'The bridge source changed since bridge/ was bundled. Run npm run bundle-bridge on Windows with the game installed, test it in the game, and commit bridge/.');
  });

  it('matches the source bridge version and manifest, and meets the server minimum', async () => {
    const csharp = await readFile(new URL('ProbablyStolenMcpBridge.cs', source), 'utf8');
    const declared = Number(/BridgeVersion\s*=\s*(\d+)/.exec(csharp)?.[1]);
    const bundled = Number((await readFile(new URL('bridge-version.txt', bundle), 'utf8')).trim());
    assert.equal(bundled, declared);
    assert.ok(bundled >= minimumBridgeVersion, `bundled bridge ${String(bundled)} is older than the server needs (${String(minimumBridgeVersion)})`);
    assert.equal(lf(await readFile(new URL('manifest.xml', bundle), 'utf8')), lf(await readFile(new URL('manifest.xml', source), 'utf8')));
  });

  it('holds a .NET assembly', async () => {
    const dll = await readFile(new URL('ProbablyStolenMcpBridge.dll', bundle));
    assert.ok(dll.length > 10_000);
    assert.equal(dll.subarray(0, 2).toString('latin1'), 'MZ');
  });

  it('holds the DLL that build.ps1 -Bundle recorded', async () => {
    const dll = await readFile(new URL('ProbablyStolenMcpBridge.dll', bundle));
    const recorded = (await readFile(new URL('bridge-dll.sha256', bundle), 'utf8')).trim();
    assert.equal(createHash('sha256').update(dll).digest('hex'), recorded,
      'bridge/ProbablyStolenMcpBridge.dll is not the DLL build.ps1 -Bundle produced. Rebuild it with npm run bundle-bridge.');
  });
});
