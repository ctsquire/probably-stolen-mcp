import assert from 'node:assert/strict';
import { readdir, readFile } from 'node:fs/promises';
import { describe, it } from 'node:test';
import { actionHints } from '../src/action-hints.ts';
import { gameTools } from '../src/game-tools.ts';
import type { BridgeReply } from '../src/bridge-client.ts';

function commands(fields: Record<string, unknown>, tool = 'get_live_shop'): string[] {
  const reply: BridgeReply = { ok: true, ...fields };
  const hints = actionHints(tool, reply);
  for (const hint of hints) assert.ok(gameTools.some(gameTool => gameTool.name === hint.tool), hint.tool);
  return hints.map(hint => hint.action ? `${hint.tool} ${hint.action}` : hint.tool);
}

describe('live action hints', () => {
  it('guides loading and closable reports before showing shop actions', () => {
    assert.deepEqual(commands({ gameLoading: true, atMainMenu: true }), ['get_live_shop']);
    assert.deepEqual(commands({ atMainMenu: true }), ['list_save_slots', 'get_new_game_options']);
    assert.deepEqual(commands({ reportOpen: true, canOpenShop: true }), ['get_shop_report']);
    assert.deepEqual(commands({ reportOpen: true }, 'get_shop_report'), ['shop_day_action close_report']);
    assert.deepEqual(commands({ canOpenShop: true }, 'shop_day_action'), ['shop_day_action open_shop']);
    assert.deepEqual(commands({ canCallNext: true }), ['call_next_customer']);
  });

  it('distinguishes advancing dialogue, choosing a response, and a disabled choice', () => {
    assert.deepEqual(commands({ dialogueToken: 'line', canAdvanceDialogue: true }), ['dialogue_action advance']);
    assert.deepEqual(commands({ dialogueToken: 'line', dialogueChoices: [{ choiceId: 1, enabled: true }] }), ['dialogue_action choose']);
    assert.deepEqual(commands({ dialogueToken: 'line', dialogueChoices: [{ choiceId: 1 }], barterActive: true, canCycleBarter: true }), []);
  });

  it('surfaces enabled tester actions as soon as the panel opens', () => {
    assert.deepEqual(commands({ testerOpen: 'water_scanner', canTesterConfront: true }, 'use_item_on_item'), [
      'tester_action confront', 'tester_action close',
    ]);
    assert.deepEqual(commands({ testerOpen: 'water_scanner', canTesterMatch: true }), ['tester_action match', 'tester_action close']);
    assert.deepEqual(commands({ testerOpen: 'plant_analyser' }), ['tester_action close']);
    assert.deepEqual(commands({ canTesterMatch: true }), []);
  });

  it('shows barter prerequisites and only offers acceptance when the game allows it', () => {
    const barter = { barterActive: true, canCycleBarter: true };
    assert.deepEqual(commands(barter), ['barter_action next', 'barter_action previous', 'list_live_inventory']);
    assert.deepEqual(commands({ ...barter, canAcceptBarter: true }), ['barter_action next', 'barter_action previous', 'barter_action accept']);
    assert.deepEqual(commands({ barterActive: true, barterAcceptable: true }), []);
    assert.deepEqual(commands({ barterActive: true, barterItems: 'A single offer' }), ['list_live_inventory']);
  });

  it('guides offer selection, weighing, and a trade at the current quoted price', () => {
    assert.deepEqual(commands({ hasCustomer: true, customerOffers: [{ canSelect: true }] }), ['select_customer_offer']);
    assert.deepEqual(commands({ hasCustomer: true, customerOffers: [{ canSelect: true, selected: true }], canWeighItem: true, canBuy: true },
      'select_customer_offer'), ['claim_action weigh', 'complete_trade buy']);
    assert.deepEqual(commands({ outingLocation: 'dr_jackson', canBuy: true, canReturnToShop: true }), [
      'complete_trade buy', 'afterhours_action return_to_shop',
    ]);
  });

  it('names the Landlord payments alongside the dialogue step', () => {
    const landlord = { dialogueToken: 'line', dialogueChoices: [{ choiceId: 1, enabled: true }] };
    assert.deepEqual(commands({ ...landlord, canBuyProperty: true, canPayRentNow: true }), [
      'buy_property', 'pay_rent', 'dialogue_action choose',
    ]);
    assert.deepEqual(commands({ ...landlord, canPayRentNow: true }, 'dialogue_action'), ['pay_rent', 'dialogue_action choose']);
  });

  it('points to every deal the counter currently allows', () => {
    assert.deepEqual(commands({ hasCustomer: true, canDeliverGunOrder: true }), ['deliver_gun_order']);
    assert.deepEqual(commands({ hasCustomer: true, canBuyInformation: true }, 'bargain'), ['complete_trade information']);
    assert.deepEqual(commands({ hasCustomer: true, canAcceptWholesale: true, canBuyAll: true, customerOffers: [{ canSelect: true }] }), [
      'select_customer_offer', 'complete_trade wholesale', 'complete_trade buy_all',
    ]);
    assert.deepEqual(commands({ hasCustomer: true, canSellAll: true, canSell: true }, 'complete_trade'), ['complete_trade sell_all', 'complete_trade sell']);
    assert.deepEqual(commands({ hasCustomer: true, bargainAvailable: true, bargainOptions: [{ canOffer: false }, { canOffer: true }] }), ['bargain']);
    assert.deepEqual(commands({ hasCustomer: true, bargainAvailable: true, bargainOptions: [{ canOffer: false }] }), []);
    assert.deepEqual(commands({ hasCustomer: true, customerIntent: 'APPRAISAL_SERVICE', customerOffers: [{ inspectable: true }] }), [
      'inspection_action inspect', 'appraise_item',
    ]);
  });

  it('explains how a gun order pays without treating an item reward of 0 credits as worthless', () => {
    const reason = (fields: Record<string, unknown>): string => {
      const hint = actionHints('get_live_shop', { ok: true, hasCustomer: true, canDeliverGunOrder: true, ...fields })
        .find(candidate => candidate.tool === 'deliver_gun_order');
      assert.ok(hint);
      return hint.reason;
    };
    const credits = reason({ gunOrderRewardKind: 'credits', gunOrderReward: 180 });
    assert.equal(credits, 'The gun meets the order; pass gunOrderReward as expectedPrice and gunOrderTradeToken as tradeToken.');
    assert.equal(reason({ gunOrderReward: 180 }), credits, 'a bridge without gunOrderRewardKind is read as a credit order');

    const items = reason({ gunOrderRewardKind: 'items', gunOrderReward: 0, gunOrderCreditValue: 240 });
    assert.match(items, /pays in goods, not credits/);
    assert.match(items, /gunOrderRewardAllowance/);
    assert.match(items, /take_gun_reward/);
    assert.match(items, /Pass gunOrderReward \(0\) as expectedPrice and gunOrderTradeToken as tradeToken/);
    assert.doesNotMatch(credits, /goods/);

    assert.match(reason({ gunOrderRewardKind: 'credits', gunOrderFactionDeal: true }), /faction discount is accepted/);
    assert.match(reason({ gunOrderRewardKind: 'items', gunOrderFactionDeal: true }), /goods.*faction discount/s);
    assert.doesNotMatch(reason({ gunOrderRewardKind: 'credits', gunOrderFactionDeal: false }), /faction/);
  });

  it('points to take_gun_reward while a goods reward is being picked', () => {
    const tools = (fields: Record<string, unknown>): string[] =>
      actionHints('get_live_shop', { ok: true, hasCustomer: true, ...fields }).map(hint => hint.tool);
    assert.ok(tools({ gunRewardPickOpen: true, gunRewardLeft: 120 }).includes('take_gun_reward'));
    assert.ok(!tools({ gunRewardPickOpen: false }).includes('take_gun_reward'));
    // Seen in game 1.0.1.5: once the whole allowance is taken the pick stays open but gunRewardLeft is left out (0).
    assert.ok(!tools({ gunRewardPickOpen: true }).includes('take_gun_reward'));
  });

  it('never offers select_customer_offer for gun-order reward goods', () => {
    const tools = (fields: Record<string, unknown>): string[] =>
      actionHints('get_live_shop', { ok: true, hasCustomer: true, ...fields }).map(hint => hint.tool);
    const goods = { offerId: 1, name: 'Scrap Metal', canSelect: true, price: 10, rewardValue: 10 };
    assert.ok(!tools({ customerOffers: [goods] }).includes('select_customer_offer'));
    assert.ok(tools({ customerOffers: [{ ...goods, rewardValue: 0 }] }).includes('select_customer_offer'));
  });

  it('waits for travel and explains what to do with outing ground items before returning', () => {
    assert.deepEqual(commands({ shopState: 'CLOSED', canVisitCommissary: true, canSleep: true }), ['afterhours_action visit_commissary']);
    assert.deepEqual(commands({ outingInTransit: true, outingLocation: 'commissary' }, 'afterhours_action'), ['get_live_shop']);
    assert.deepEqual(commands({ outingLocation: 'commissary', canReturnToShop: true }), ['commissary_action list', 'afterhours_action return_to_shop']);
    assert.deepEqual(commands({ outingLocation: 'dumping_ground', canSearchDumpingGround: true, canReturnToShop: true, groundStacks: 2 }), [
      'afterhours_action search_dumping_ground', 'list_live_inventory',
    ]);
    assert.deepEqual(commands({ outingLocation: 'dr_jackson', canReturnToShop: true, groundStacks: 2 }), ['afterhours_action return_to_shop']);
    assert.deepEqual(commands({ outingLocation: 'commissary', groundStacks: 2 }), []);
  });

  it('shows only ending controls at a run end and skips stale or failed action replies', () => {
    const ending = { runEnded: true, canReturnToMenu: true, canCallNext: true };
    assert.deepEqual(commands(ending), ['run_end_action return_to_menu']);
    assert.deepEqual(commands({ ...ending, canContinuePlaying: true }), ['run_end_action continue', 'run_end_action return_to_menu']);
    assert.deepEqual(commands({ ok: false, reportOpen: true }), []);
    assert.deepEqual(commands({ barterActive: true, canAcceptBarter: true }, 'move_item'), []);
  });
});

describe('action hint contract with the C# bridge', () => {
  it('only reads reply fields the bridge declares', async () => {
    const hintSource = await readFile(new URL('../src/action-hints.ts', import.meta.url), 'utf8');
    const directory = new URL('../game-bridge/', import.meta.url);
    const csharp = (await Promise.all((await readdir(directory))
      .filter(file => file.endsWith('.cs'))
      .map(file => readFile(new URL(file, directory), 'utf8')))).join('\n');

    const fields = new Set([
      ...[...hintSource.matchAll(/\b(?:shop|offer|option|choice)\.(\w+)/g)].map(match => match[1] ?? ''),
      ...[...hintSource.matchAll(/\['(\w+)', '/g)].map(match => match[1] ?? ''),
    ]);
    fields.delete('ok');
    assert.ok(fields.size > 30, `found only ${String(fields.size)} fields; the extraction pattern is out of date`);
    for (const field of fields) {
      assert.match(csharp, new RegExp(`public\\s+[\\w<>\\[\\],\\s]+?\\b${field}\\s*(;|=)`), `action-hints reads ${field}, which no bridge reply class declares`);
    }
  });
});
