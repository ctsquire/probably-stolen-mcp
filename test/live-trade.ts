import assert from 'node:assert/strict';
import { setTimeout as delay } from 'node:timers/promises';
import { fileURLToPath } from 'node:url';
import { Client } from '@modelcontextprotocol/sdk/client/index.js';
import { StdioClientTransport } from '@modelcontextprotocol/sdk/client/stdio.js';
import { z } from 'zod';

const replySchema = z.looseObject({ ok: z.boolean(), message: z.string().optional() });
const shopSchema = replySchema.extend({
  atMainMenu: z.boolean().optional(),
  gameLoading: z.boolean().optional(),
  shopSession: z.string().optional(),
  shopState: z.string().optional(),
  day: z.number().optional(),
  reportOpen: z.boolean().optional(),
  canOpenShop: z.boolean().optional(),
  canCloseShop: z.boolean().optional(),
  canSleep: z.boolean().optional(),
  canCallNext: z.boolean().optional(),
  canDismiss: z.boolean().optional(),
  canBuy: z.boolean().optional(),
  customerIntent: z.string().optional(),
  customerToken: z.string().optional(),
  offerToken: z.string().optional(),
  credits: z.number().optional(),
  negotiatedItem: z.string().optional(),
  negotiatedPrice: z.number().optional(),
  negotiatedTradeToken: z.string().optional(),
  customerOffers: z.array(z.object({
    offerId: z.number(), canSelect: z.boolean().optional(), selected: z.boolean().optional(),
    price: z.number(), quantity: z.number(), name: z.string(),
  })).default([]),
  canAdvanceDialogue: z.boolean().optional(),
  dialogueToken: z.string().optional(),
  dialogueChoices: z.array(z.object({
    choiceId: z.number(), enabled: z.boolean().optional(), price: z.number().optional(), priceEffect: z.string().optional(),
  })).default([]),
});
const inventorySchema = replySchema.extend({
  inventoryItems: z.array(z.object({ name: z.string(), quantity: z.number() })).default([]),
});
type Shop = z.infer<typeof shopSchema>;
const listingSchema = replySchema.extend({
  inventorySnapshot: z.string(),
  inventoryItems: z.array(z.object({ itemId: z.number(), containerId: z.number(), name: z.string(), quantity: z.number(), canMove: z.boolean().optional() })).default([]),
  inventoryContainers: z.array(z.object({ containerId: z.number(), name: z.string(), acceptsItems: z.boolean().optional() })).default([]),
});
const moveSchema = replySchema.extend({ movedQuantity: z.number().optional(), inventory: listingSchema });

assert.equal(process.platform, 'win32', 'Run this smoke test with the Windows game.');
const client = new Client({ name: 'probably-stolen-live-trade', version: '1.0.0' });

async function call(name: string, args: Record<string, unknown> = {}, expectSuccess = true) {
  const result = await client.callTool({ name, arguments: args });
  const data = replySchema.safeParse(result.structuredContent);
  assert.ok(data.success, `${name}: ${JSON.stringify(result.content)}`);
  assert.equal(data.data.ok, expectSuccess, `${name}: ${data.data.message ?? 'unexpected result'}`);
  assert.equal(result.isError === true, !expectSuccess, name);
  return data.data;
}

async function status() {
  return shopSchema.parse(await call('get_live_shop'));
}

async function waitFor(description: string, ready: (shop: Shop) => boolean, timeoutMs = 15_000) {
  const deadline = Date.now() + timeoutMs;
  let shop = await status();
  while (!ready(shop)) {
    assert.ok(Date.now() < deadline, `Timed out waiting for ${description}. Last shop: ${shop.shopState ?? shop.message ?? 'unknown'}`);
    await delay(100);
    shop = await status();
  }
  return shop;
}

async function findOffer(shopSession: string) {
  const maxDay = 5;
  const deadline = Date.now() + 120_000;
  let previousCustomer: string | undefined;
  let customerArrivedAt = 0;
  while (Date.now() < deadline) {
    const shop = await status();
    assert.equal(shop.shopSession, shopSession, 'The disposable shop changed.');
    const offer = shop.customerOffers.find(item => (item.canSelect === true || item.selected === true) && item.price > 0 && item.price <= (shop.credits ?? 0));
    if (offer && shop.customerToken && shop.offerToken) return { shop, offer };
    if (shop.customerToken && shop.customerToken !== previousCustomer) {
      console.log(`Day ${String(shop.day)} customer: ${shop.customerIntent ?? 'arriving'}`);
      previousCustomer = shop.customerToken;
      customerArrivedAt = Date.now();
    }
    if (shop.reportOpen) {
      await call('get_shop_report');
      await call('shop_day_action', { shopSession, action: 'close_report' });
    } else if (shop.canOpenShop) {
      await call('shop_day_action', { shopSession, action: 'open_shop' });
    } else if (shop.canAdvanceDialogue && shop.dialogueToken) {
      await call('dialogue_action', { shopSession, dialogueToken: shop.dialogueToken, action: 'advance' });
    } else if (shop.dialogueToken && shop.dialogueChoices.some(choice => choice.enabled)) {
      const choice = shop.dialogueChoices.find(entry => entry.enabled && entry.priceEffect !== 'unknown');
      assert.ok(choice);
      const priced = choice.priceEffect === 'pay' || choice.priceEffect === 'receive';
      await call('dialogue_action', {
        shopSession, dialogueToken: shop.dialogueToken, action: 'choose', choiceId: choice.choiceId,
        ...(priced ? { expectedPrice: choice.price } : {}),
      });
    } else if (shop.canDismiss && shop.customerToken) {
      // The customer can be dismissible before their items reach the counter.
      if (shop.customerIntent?.startsWith('SELL') && shop.customerOffers.length === 0 && Date.now() - customerArrivedAt < 5_000) {
        await delay(100);
        continue;
      }
      await call('dismiss_current_customer', { shopSession, customerToken: shop.customerToken });
      await waitFor('the customer to leave', next => next.customerToken !== shop.customerToken);
    } else if (shop.canCallNext) {
      await call('call_next_customer', { shopSession });
      await waitFor('the next customer', next => !!next.customerToken);
    } else if (shop.canCloseShop) {
      await call('shop_day_action', { shopSession, action: 'close_shop' });
    } else if (shop.canSleep) {
      const day = shop.day;
      assert.ok(day !== undefined && day < maxDay, 'No affordable seller appeared in the first five days.');
      await call('end_day', { shopSession });
      await waitFor('the next morning', next => (next.day ?? 0) > day && next.shopSession === shopSession);
    } else {
      await delay(100);
    }
  }
  throw new Error('No affordable seller offer appeared in the disposable shop.');
}

async function inventoryQuantity(name: string) {
  const inventory = inventorySchema.parse(await call('list_live_inventory', { query: name, limit: 100 }));
  return inventory.inventoryItems.filter(item => item.name === name).reduce((total, item) => total + item.quantity, 0);
}

await client.connect(new StdioClientTransport({
  command: process.execPath,
  args: [fileURLToPath(new URL('../dist/main.js', import.meta.url))],
  env: Object.fromEntries(
    Object.entries(process.env).filter((entry): entry is [string, string] =>
      entry[0].startsWith('PROBABLY_STOLEN_') && entry[1] !== undefined),
  ),
}));
try {
  const menu = await status();
  assert.ok(menu.atMainMenu && !menu.gameLoading, 'Leave the game at the main menu before running this test.');
  await call('start_new_game', { skipIntro: true });
  const { shopSession } = await waitFor('the fresh shop to load', shop => !!shop.shopSession && !shop.gameLoading, 45_000);
  assert.ok(shopSession);
  const { shop, offer } = await findOffer(shopSession);
  const { customerToken, offerToken } = shop;
  if (!offer.selected) await call('select_customer_offer', { shopSession, customerToken, offerToken, offerId: offer.offerId });
  const quote = await waitFor('a buyable quote', current => current.canBuy === true && current.negotiatedItem === offer.name);
  assert.equal(quote.customerToken, customerToken);
  assert.equal(typeof quote.negotiatedPrice, 'number');
  assert.equal(typeof quote.credits, 'number');
  const { negotiatedPrice: price, credits } = quote;
  assert.ok(price !== undefined && price > 0 && credits !== undefined);
  const before = await inventoryQuantity(offer.name);
  const tradeToken = z.string().parse(quote.negotiatedTradeToken);
  const trade = { shopSession, customerToken, tradeToken, action: 'buy', expectedPrice: price };

  const staleQuote = await call('complete_trade', { ...trade, expectedPrice: price - 1 }, false);
  assert.match(staleQuote.message ?? '', /customer, item, or price changed/i);
  assert.equal((await status()).credits, credits, 'The refused price changed the balance.');
  assert.equal(await inventoryQuantity(offer.name), before, 'The refused price changed the inventory.');

  await call('complete_trade', trade);
  const purchased = await waitFor('the purchase to debit credits', current => current.credits === credits - price);
  const after = await inventoryQuantity(offer.name);
  assert.equal(after - before, offer.quantity, 'Purchased units did not reach the owned inventory.');
  console.log(`Purchased ${String(offer.quantity)} × ${offer.name} for ${String(price)} credits; balance and inventory verified.`);

  if (purchased.customerToken === customerToken) {
    const dismiss = await waitFor('the buyer to be dismissible', current => current.customerToken !== customerToken || current.canDismiss === true);
    if (dismiss.customerToken === customerToken) await call('dismiss_current_customer', { shopSession, customerToken });
  }
  await waitFor('the customer token to expire', current => current.customerToken !== customerToken);
  const staleCustomer = await call('complete_trade', trade, false);
  assert.match(staleCustomer.message ?? '', /customer, item, or price changed/i);
  assert.equal((await status()).credits, credits - price);
  assert.equal(await inventoryQuantity(offer.name), after);
  console.log('Stale prices and departed customers were refused without changing credits or inventory.');

  // A successful move returns the refreshed inventory, and its IDs work for the next move.
  const listing = listingSchema.parse(await call('list_live_inventory', { query: offer.name, limit: 100 }));
  const row = listing.inventoryItems.find(item => item.name === offer.name && item.canMove === true);
  assert.ok(row, `No movable ${offer.name} in the inventory.`);
  const home = listing.inventoryContainers.find(container => container.containerId === row.containerId);
  assert.ok(home);
  const targets = listing.inventoryContainers.filter(container => container.acceptsItems === true &&
    container.containerId !== row.containerId && /^(Shop inventory|Display case)$/.test(container.name));
  let moved: z.infer<typeof moveSchema> | undefined;
  for (const target of targets) {
    const result = await client.callTool({ name: 'move_item', arguments: {
      shopSession, inventorySnapshot: listing.inventorySnapshot, itemId: row.itemId, destinationId: target.containerId, quantity: 1,
    } });
    if (result.isError === true) continue;
    moved = moveSchema.parse(result.structuredContent);
    console.log(`Moved 1 × ${offer.name} from ${home.name} to ${target.name}.`);
    break;
  }
  assert.ok(moved, `${offer.name} could not be moved to ${targets.map(target => target.name).join(' or ') || 'another root container'}.`);
  assert.equal(moved.movedQuantity, 1);
  assert.notEqual(moved.inventory.inventorySnapshot, listing.inventorySnapshot, 'The move reply did not carry a fresh inventory snapshot.');
  const movedRow = moved.inventory.inventoryItems.find(item => item.name === offer.name && item.containerId !== row.containerId && item.canMove === true);
  const homeAgain = moved.inventory.inventoryContainers.find(container => container.name === home.name);
  assert.ok(movedRow && homeAgain, 'The refreshed inventory does not show the moved item and its original container.');
  const back = moveSchema.parse((await client.callTool({ name: 'move_item', arguments: {
    shopSession, inventorySnapshot: moved.inventory.inventorySnapshot, itemId: movedRow.itemId, destinationId: homeAgain.containerId, quantity: 1,
  } })).structuredContent);
  assert.equal(back.ok, true, `Moving back with the refreshed IDs failed: ${back.message ?? ''}`);
  assert.equal(await inventoryQuantity(offer.name), after, 'Moving the item changed how many units are owned.');
  console.log('The move reply carried a fresh inventory, and its IDs moved the item back.');

  const { resources } = await client.listResources();
  assert.ok(resources.some(resource => resource.uri === 'probably-stolen://guide/gameplay/bargain'), 'The gameplay guide resources are missing.');
  console.log(`The packaged server serves ${String(resources.length)} gameplay guide resources.`);

  assert.equal((await status()).shopSession, shopSession);
  await call('exit_to_main_menu', { shopSession });
  await waitFor('the main menu', current => current.atMainMenu === true);
} finally {
  await client.close();
}
