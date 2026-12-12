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
import { guideUri } from '../src/guide.ts';
import { createServer, readOnlyFromEnvironment } from '../src/server.ts';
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
  let listings = 0;

  before(async () => {
    game = await startFakeGame(request => {
      if (request.command === 'status' || request.command === 'report') return { ok: true, shopSession, reportOpen: true };
      if (request.command === 'call_next') return { ok: false, message: 'The counter is busy.' };
      if (request.command === 'inventory') {
        listings += 1;
        return { ok: true, inventorySnapshot: String(listings).repeat(32).slice(0, 32), query: request.query, limit: request.limit };
      }
      if (request.command === 'move_item' && request.itemId === 99) return { ok: false, message: 'Read the live inventory again.' };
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

  it('returns the refreshed inventory, with the last listing filter, after a successful item move', async () => {
    const inventorySnapshot = 'c'.repeat(32);
    await client.callTool({ name: 'list_live_inventory', arguments: { query: 'water', limit: 10 } });
    const moved = await client.callTool({
      name: 'move_item', arguments: { shopSession, inventorySnapshot, itemId: 3, destinationId: 4 },
    });
    const inventory = z.object({ ok: z.literal(true), inventorySnapshot: z.string(), query: z.literal('water'), limit: z.literal(10) });
    const reply = z.object({ ok: z.literal(true), command: z.literal('move_item'), inventory }).parse(moved.structuredContent);
    assert.notEqual(reply.inventory.inventorySnapshot, inventorySnapshot);
    assert.deepEqual(game.requests.slice(-3).map(request => request.command), ['bridge_info', 'move_item', 'inventory']);
  });

  it('does not list the inventory again after a refused item move', async () => {
    const before = listings;
    const refused = await client.callTool({
      name: 'move_item', arguments: { shopSession, inventorySnapshot: 'c'.repeat(32), itemId: 99, destinationId: 4 },
    });
    assert.equal(refused.isError, true);
    assert.equal(listings, before);
    assert.equal(z.object({ inventory: z.unknown().optional() }).parse(refused.structuredContent).inventory, undefined);
  });

  it('serves the gameplay guide as resources and points to it in the instructions', async () => {
    const { resources } = await client.listResources();
    const uris = resources.map(({ uri }) => uri);
    assert.ok(uris.includes(guideUri));
    assert.ok(uris.includes(`${guideUri}/bargain`), uris.join(', '));
    assert.match(client.getInstructions() ?? '', new RegExp(guideUri));

    const section = await client.readResource({ uri: `${guideUri}/bargain` });
    const [content] = z.array(z.object({ text: z.string(), mimeType: z.string() })).parse(section.contents);
    assert.ok(content);
    assert.match(content.text, /^## Bargain/);
    assert.match(content.text, /successChance/);
  });

  it('serves the reference tools', async () => {
    const search = await client.callTool({ name: 'search_wiki', arguments: { query: 'water' } });
    assert.deepEqual(search.structuredContent, { query: 'water', total: 5, results: [] });

    const info = await client.callTool({ name: 'get_install_info', arguments: {} });
    assert.equal(z.object({ configured: z.boolean() }).parse(info.structuredContent).configured, false);
  });
});

describe('dialogue price check on the running game version', () => {
  const dialogueToken = 'd'.repeat(32);
  const membersWarning = 'This game version lacks BargainUIManager.markupApplied, which the bridge reads.';
  const pricesWarning = 'The game is version 1.0.2.1, but the bridge\'s dialogue prices were checked on game 1.0.1 (version 1.0.1.5); ' +
    'dialogue choices it cannot price without that check report priceEffect unknown, and dialogue_action refuses them.';

  async function liveShop(status: Record<string, unknown>): Promise<Record<string, unknown>> {
    const game = await startFakeGame(() => ({ ok: true, shopSession, dialogueToken, ...status }));
    const server = createServer({
      install: openInstall({ findSteam: () => Promise.resolve(undefined) }),
      wiki,
      bridge: createBridgeClient({ directory: game.directory, pollMs: 5 }),
    });
    const [clientTransport, serverTransport] = InMemoryTransport.createLinkedPair();
    const client = new Client({ name: 'dialogue-price-test', version: '1.0.0' });
    try {
      await Promise.all([server.connect(serverTransport), client.connect(clientTransport)]);
      const result = await client.callTool({ name: 'get_live_shop', arguments: {} });
      return z.record(z.string(), z.unknown()).parse(result.structuredContent);
    } finally {
      await client.close();
      await game.stop();
    }
  }

  const loanSharkChoices = [
    { choiceId: 1, label: 'Pay this week', actionName: '', enabled: true, price: 0, priceEffect: 'unknown' },
    { choiceId: 2, label: 'Pay off the mortgage', actionName: '', enabled: true, price: 0, priceEffect: 'unknown' },
  ];

  it('reports an unverified game version and both warnings, and offers no priced choice', async () => {
    const shop = await liveShop({
      gameVersion: '1.0.2.1', dialoguePricesVerified: false, bridgeWarnings: `${membersWarning} ${pricesWarning}`,
      dialogueChoices: loanSharkChoices,
    });
    assert.equal(shop.gameVersion, '1.0.2.1');
    assert.equal('dialoguePricesVerified' in shop, false, 'false is left out like every other false flag');
    assert.equal(shop.bridgeWarnings, `${membersWarning} ${pricesWarning}`);
    assert.deepEqual(shop.dialogueChoices, [
      { choiceId: 1, label: 'Pay this week', enabled: true, priceEffect: 'unknown' },
      { choiceId: 2, label: 'Pay off the mortgage', enabled: true, priceEffect: 'unknown' },
    ]);
    assert.equal(shop.actionHints, undefined, 'no dialogue_action hint for choices with an unknown credit effect');
  });

  it('still offers the rent payment on an unverified game version', async () => {
    const shop = await liveShop({
      gameVersion: '1.0.2.1', dialoguePricesVerified: false, bridgeWarnings: pricesWarning, canPayRentNow: true, rentAmount: 400,
      dialogueChoices: [{ choiceId: 1, label: 'Pay rent', actionName: 'pay rent choice', enabled: true, price: 400, priceEffect: 'pay' }],
    });
    assert.equal(shop.rentAmount, 400);
    const hints = z.array(z.object({ tool: z.string() })).parse(shop.actionHints);
    assert.ok(hints.some(hint => hint.tool === 'pay_rent'));
    assert.ok(hints.some(hint => hint.tool === 'dialogue_action'));
  });

  it('reports a verified game version without a warning', async () => {
    const shop = await liveShop({ gameVersion: '1.0.1.5', dialoguePricesVerified: true, bridgeWarnings: '' });
    assert.equal(shop.gameVersion, '1.0.1.5');
    assert.equal(shop.dialoguePricesVerified, true);
    assert.equal('bridgeWarnings' in shop, false);
  });

  it('tells clients where to read the game version and the price check', () => {
    const shopTool = gameTools.find(tool => tool.name === 'get_live_shop');
    const dialogueTool = gameTools.find(tool => tool.name === 'dialogue_action');
    assert.match(shopTool?.description ?? '', /gameVersion.*dialoguePricesVerified/);
    assert.match(dialogueTool?.description ?? '', /priceEffect unknown.*dialoguePricesVerified is false/);
  });
});

describe('read-only mode', () => {
  it('reads the environment switch', () => {
    for (const value of [undefined, '', '0', 'false', 'No']) assert.equal(readOnlyFromEnvironment(value), false, String(value));
    for (const value of ['1', 'true', 'yes']) assert.equal(readOnlyFromEnvironment(value), true, value);
  });

  it('offers only tools that cannot change the game', async () => {
    const game = await startFakeGame(() => ({ ok: true }));
    const server = createServer({
      install: openInstall({ findSteam: () => Promise.resolve(undefined) }),
      wiki,
      bridge: createBridgeClient({ directory: game.directory, pollMs: 5 }),
      readOnly: true,
    });
    const [clientTransport, serverTransport] = InMemoryTransport.createLinkedPair();
    const client = new Client({ name: 'read-only-test', version: '1.0.0' });
    try {
      await Promise.all([server.connect(serverTransport), client.connect(clientTransport)]);
      const { tools } = await client.listTools();
      const names = tools.map(({ name }) => name);
      assert.ok(names.includes('get_live_shop'));
      assert.ok(names.includes('list_live_inventory'));
      for (const name of ['end_day', 'move_item', 'complete_trade', 'load_save_slot', 'quit_game']) assert.ok(!names.includes(name), name);
      assert.ok(tools.every(tool => tool.annotations?.readOnlyHint === true));
      assert.match(client.getInstructions() ?? '', /read-only mode/);
      assert.doesNotMatch(client.getInstructions() ?? '', /end_day/);
    } finally {
      await client.close();
      await game.stop();
    }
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
