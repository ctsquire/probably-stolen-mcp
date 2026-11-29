import assert from 'node:assert/strict';
import { writeFileSync } from 'node:fs';
import { readdir } from 'node:fs/promises';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { after, before, describe, it } from 'node:test';
import { Client } from '@modelcontextprotocol/sdk/client/index.js';
import { StdioClientTransport } from '@modelcontextprotocol/sdk/client/stdio.js';
import { InMemoryTransport } from '@modelcontextprotocol/sdk/inMemory.js';
import { z } from 'zod';
import { createBridgeClient } from '../src/bridge-client.ts';
import { gameTools } from '../src/game-tools.ts';
import { openInstall } from '../src/install.ts';
import { createServer } from '../src/server.ts';
import { minimumBridgeVersion } from '../src/version.ts';
import type { Wiki } from '../src/wiki.ts';
import { startFakeGame, type FakeGame } from './helpers/fake-game.ts';

const shopSession = 'a'.repeat(32);

const wiki: Wiki = {
  search: (query, limit) => Promise.resolve({ query, total: limit, results: [] }),
  page: title => Promise.resolve({ title, found: false, suggestedPages: [] }),
};

describe('MCP server', () => {
  let game: FakeGame;
  let client: Client;

  before(async () => {
    game = await startFakeGame(request => {
      if (request.command === 'status' || request.command === 'report') return { ok: true, shopSession, reportOpen: true };
      if (request.command === 'call_next') return { ok: false, message: 'The counter is busy.' };
      if (request.command === 'capture_screen') {
        const screenshotFile = `screenshot-${String(request.id)}.jpg`;
        writeFileSync(join(game.directory, screenshotFile), Buffer.from([0xff, 0xd8, 0xff, 0xd9]));
        return { ok: true, screenshotFile };
      }
      return { ok: true, command: request.command };
    });
    const server = createServer({
      install: openInstall({ findSteam: () => Promise.resolve(undefined) }),
      wiki,
      bridge: createBridgeClient({ directory: game.directory, pollMs: 5 }),
    });
    const [clientTransport, serverTransport] = InMemoryTransport.createLinkedPair();
    client = new Client({ name: 'server-test', version: '1.0.0' });
    await Promise.all([server.connect(serverTransport), client.connect(clientTransport)]);
  });

  after(async () => {
    await client.close();
    await game.stop();
  });

  it('advertises the reference and game tools', async () => {
    const { tools } = await client.listTools();
    const names = tools.map(({ name }) => name).sort();
    const expected = ['get_install_info', 'get_wiki_page', 'list_achievements', 'search_wiki', ...gameTools.map(({ name }) => name)].sort();
    assert.deepEqual(names, expected);
    assert.equal(tools.find(({ name }) => name === 'quit_game')?.annotations?.destructiveHint, true);
  });

  it('shows morning report and save-preservation guidance at discovery', async () => {
    const { tools } = await client.listTools();
    const day = tools.find(tool => tool.name === 'shop_day_action');
    const sleep = tools.find(tool => tool.name === 'end_day');
    for (const guidance of [client.getInstructions(), day?.description]) {
      assert.match(guidance ?? '', /every morning.*get_shop_report.*close_report/i);
    }
    for (const guidance of [client.getInstructions(), sleep?.description]) {
      assert.match(guidance ?? '', /overwrite.*save.*never.*sleep.*test or inspect/i);
    }
    assert.equal(sleep?.annotations?.destructiveHint, true);
    assert.notEqual(day?.annotations?.destructiveHint, true);
  });

  it('points to the report and then the dismissal action without calling the game on its own', async () => {
    const status = await client.callTool({ name: 'get_live_shop', arguments: {} });
    assert.deepEqual(status.structuredContent, {
      ok: true, bridgeVersion: minimumBridgeVersion, shopSession, reportOpen: true,
      actionHints: [{ tool: 'get_shop_report', reason: 'Read the open report, then close it with shop_day_action using close_report.' }],
    });
    const report = await client.callTool({ name: 'get_shop_report', arguments: {} });
    assert.deepEqual(report.structuredContent, {
      ok: true, bridgeVersion: minimumBridgeVersion, shopSession, reportOpen: true,
      actionHints: [{ tool: 'shop_day_action', action: 'close_report', reason: 'Dismiss the tablet after reading the report.' }],
    });
    assert.deepEqual(game.requests.slice(-2).map(request => request.command), ['status', 'report']);
  });

  it('sends a validated game command through the bridge', async () => {
    const result = await client.callTool({ name: 'shop_day_action', arguments: { shopSession, action: 'open_shop' } });
    assert.deepEqual(result.structuredContent, { ok: true, command: 'open_shop', bridgeVersion: minimumBridgeVersion });
    assert.equal(result.isError, undefined);
    assert.equal(game.requests.at(-1)?.shopSession, shopSession);
  });

  it('returns a screenshot from the game as an image and deletes the file', async () => {
    const result = await client.callTool({ name: 'capture_screen', arguments: {} });
    const content = z.array(z.object({ type: z.string(), data: z.string(), mimeType: z.string() })).parse(result.content);
    const [image] = content;
    assert.ok(image);
    assert.equal(image.type, 'image');
    assert.equal(image.mimeType, 'image/jpeg');
    assert.equal(image.data, Buffer.from([0xff, 0xd8, 0xff, 0xd9]).toString('base64'));
    assert.deepEqual((await readdir(game.directory)).filter(file => file.startsWith('screenshot-')), []);
  });

  it('marks refusals from the game as errors', async () => {
    const result = await client.callTool({ name: 'call_next_customer', arguments: { shopSession } });
    assert.equal(result.isError, true);
    assert.deepEqual(result.structuredContent, { ok: false, message: 'The counter is busy.', bridgeVersion: minimumBridgeVersion });
  });

  it('refuses inconsistent arguments without contacting the game', async () => {
    const requestCount = game.requests.length;
    const result = await client.callTool({ name: 'phone_action', arguments: { shopSession, action: 'dial' } });
    assert.equal(result.isError, true);
    assert.equal(game.requests.length, requestCount);
  });

  it('rejects invalid tokens at the schema', async () => {
    const result = await client.callTool({ name: 'call_next_customer', arguments: { shopSession: 'nope' } });
    assert.equal(result.isError, true);
  });

  it('serves the reference tools', async () => {
    const search = await client.callTool({ name: 'search_wiki', arguments: { query: 'water' } });
    assert.deepEqual(search.structuredContent, { query: 'water', total: 5, results: [] });

    const info = await client.callTool({ name: 'get_install_info', arguments: {} });
    assert.equal(z.object({ configured: z.boolean() }).parse(info.structuredContent).configured, false);
  });
});

describe('server entry point', () => {
  it('starts over stdio', async () => {
    const transport = new StdioClientTransport({
      command: process.execPath,
      args: [fileURLToPath(new URL('../src/main.ts', import.meta.url))],
      stderr: 'ignore',
    });
    const client = new Client({ name: 'entry-test', version: '1.0.0' });
    try {
      await client.connect(transport);
      assert.equal(client.getServerVersion()?.name, 'probably-stolen');
    } finally {
      await client.close();
    }
  });
});
