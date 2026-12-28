import assert from 'node:assert/strict';
import { setTimeout as delay } from 'node:timers/promises';
import { fileURLToPath } from 'node:url';
import { Client } from '@modelcontextprotocol/sdk/client/index.js';
import { StdioClientTransport } from '@modelcontextprotocol/sdk/client/stdio.js';
import { z } from 'zod';

const reply = z.looseObject({ ok: z.boolean(), message: z.string().optional() });
const listing = z.object({
  inventorySnapshot: z.string(),
  inventoryItems: z.array(z.object({
    itemId: z.number(), containerId: z.number(), identifier: z.string(), name: z.string(),
    details: z.string().optional(), canMove: z.boolean().optional(),
  })).default([]),
  inventoryContainers: z.array(z.object({ containerId: z.number(), acceptsItems: z.boolean().optional() })),
});

assert.equal(process.platform, 'win32', 'Run this smoke test with the Windows game.');
const client = new Client({ name: 'probably-stolen-live-faucet', version: '1.0.0' });

async function call(name: string, args: Record<string, unknown> = {}, expectSuccess = true) {
  const result = await client.callTool({ name, arguments: args });
  const data = reply.parse(result.structuredContent);
  assert.equal(data.ok, expectSuccess, `${name}: ${data.message ?? 'unexpected result'}`);
  assert.equal(result.isError === true, !expectSuccess, name);
  return data;
}

async function waitFor(field: 'shopSession' | 'atMainMenu') {
  const deadline = Date.now() + 45_000;
  while (Date.now() < deadline) {
    const status = await call('get_live_shop');
    if (status[field] && !status.gameLoading) return status;
    await delay(150);
  }
  assert.fail(`Timed out waiting for ${field}.`);
}

await client.connect(new StdioClientTransport({
  command: process.execPath,
  args: [fileURLToPath(new URL('../dist/main.js', import.meta.url))],
  env: Object.fromEntries(Object.entries(process.env).filter((entry): entry is [string, string] =>
    entry[0].startsWith('PROBABLY_STOLEN_') && entry[1] !== undefined)),
}));
try {
  const menu = await call('get_live_shop');
  assert.ok(menu.atMainMenu && !menu.gameLoading, 'Leave the game at the main menu before running this test.');
  assert.ok((await call('get_new_game_options')).perksAllowed, 'This test needs starting perks unlocked.');
  await call('start_new_game', { scenarioId: 'water_merchant', perkIds: ['working_pipes'], skipIntro: true });
  const shop = await waitFor('shopSession');
  const shopSession = z.string().parse(shop.shopSession);
  if (shop.reportOpen) {
    await call('get_shop_report');
    await call('shop_day_action', { shopSession, action: 'close_report' });
  }

  const search = listing.parse(await call('list_live_inventory', { query: 'faucet' }));
  const faucet = search.inventoryItems.find(item => item.identifier === 'faucet');
  assert.ok(faucet, 'Working Pipes should make the faucet searchable.');
  assert.ok(!faucet.canMove);
  const slot = search.inventoryContainers.find(grid => grid.containerId === faucet.containerId);
  assert.ok(slot && !slot.acceptsItems);

  const before = listing.parse(await call('list_live_inventory', { limit: 100 }));
  assert.equal(before.inventorySnapshot, search.inventorySnapshot);
  const bottle = before.inventoryItems.find(item => item.identifier === 'small_bottled_water')
    ?? before.inventoryItems.find(item => item.identifier === 'bottled_water');
  assert.ok(bottle, 'The Water Merchant should start with an empty bottle.');
  const snapshot = { shopSession, inventorySnapshot: before.inventorySnapshot };
  await call('move_item', { ...snapshot, itemId: faucet.itemId, destinationId: bottle.containerId }, false);
  await call('move_item', { ...snapshot, itemId: bottle.itemId, destinationId: faucet.containerId }, false);

  const fill = { ...snapshot, itemId: bottle.itemId, targetItemId: faucet.itemId };
  const after = listing.parse((await call('use_item_on_item', fill)).inventory);
  assert.notEqual(after.inventorySnapshot, before.inventorySnapshot);
  const filled = after.inventoryItems.find(item => item.identifier === bottle.identifier);
  const tap = after.inventoryItems.find(item => item.identifier === 'faucet');
  assert.ok(filled && tap);
  assert.ok(filled.name !== bottle.name || filled.details !== bottle.details, 'Filling the bottle had no visible effect.');

  const stale = await call('use_item_on_item', fill, false);
  assert.match(stale.message ?? '', /inventory again/i);
  const full = await call('use_item_on_item', {
    shopSession, inventorySnapshot: after.inventorySnapshot, itemId: filled.itemId, targetItemId: tap.itemId,
  }, false);
  assert.match(full.message ?? '', /full/i);
  console.log(`Filled ${bottle.name} at the faucet. The bridge refused both moves, a stale snapshot and a full bottle.`);
  await call('exit_to_main_menu', { shopSession });
  await waitFor('atMainMenu');
} finally {
  await client.close();
}
