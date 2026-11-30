import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { describe, it } from 'node:test';
import { z } from 'zod';
import { compactReply, toolResult } from '../src/result.ts';
import { serverVersion } from '../src/version.ts';

describe('tool results', () => {
  it('returns data as compact text and structured content', () => {
    const data = { ok: true, day: 4 };
    assert.deepEqual(toolResult(data), {
      content: [{ type: 'text', text: '{"ok":true,"day":4}' }],
      structuredContent: data,
    });
  });

  it('drops empty, false and zero fields from game replies but keeps ok and other numbers', () => {
    const reply = {
      ok: false, credits: 0, customerBudget: -1, hasCustomer: false, customerName: '', offers: [],
      rows: [{ offerId: 1, selected: false, name: 'Puice', price: 0 }], nested: { a: '', b: 3 },
      bargainOptions: [{ type: 'markup', successChance: [0, 40, 0] }],
    };
    assert.deepEqual(compactReply(reply), {
      ok: false, customerBudget: -1, rows: [{ offerId: 1, name: 'Puice' }], nested: { b: 3 },
      bargainOptions: [{ type: 'markup', successChance: [0, 40, 0] }],
    });
  });

  it('preserves save slot zero and explicit flags in save rows', () => {
    const saveSlots = [{ slot: 0, credits: 0, fileExists: false }, { slot: 1, fileExists: true }];
    const result = toolResult(compactReply({ ok: true, saveSlots }));
    assert.deepEqual(result.structuredContent?.saveSlots, saveSlots);
    assert.match(result.content[0]?.type === 'text' ? result.content[0].text : '', /"slot":0/);
  });

  it('flags refused actions as errors', () => {
    assert.equal(toolResult({ ok: false, message: 'The shop is not ready to open.' }).isError, true);
    assert.equal(toolResult({ results: [] }).isError, undefined);
  });
});

describe('version', () => {
  it('matches package.json', async () => {
    const manifest = z.object({ version: z.string() }).parse(JSON.parse(await readFile(new URL('../package.json', import.meta.url), 'utf8')));
    assert.equal(serverVersion, manifest.version);
  });

  it('has a CHANGELOG entry', async () => {
    const changelog = await readFile(new URL('../CHANGELOG.md', import.meta.url), 'utf8');
    assert.match(changelog, new RegExp(`^## ${serverVersion.replaceAll('.', '\\.')}\\b`, 'm'), `add a "## ${serverVersion}" section to CHANGELOG.md`);
  });
});
