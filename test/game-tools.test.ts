import assert from 'node:assert/strict';
import { readdir, readFile } from 'node:fs/promises';
import { describe, it } from 'node:test';
import { z } from 'zod';
import { gameTools, type GameTool } from '../src/game-tools.ts';

const shopSession = 'a'.repeat(32);
const customerToken = 'b'.repeat(32);
const tradeToken = 'a'.repeat(32);
const inventorySnapshot = 'c'.repeat(32);
const dialogueToken = 'd'.repeat(32);
const offerToken = 'e'.repeat(32);
const barterToken = 'f'.repeat(32);
const customer = { shopSession, customerToken };

function tool(name: string): GameTool {
  const found = gameTools.find(candidate => candidate.name === name);
  assert.ok(found, `${name} must be defined`);
  return found;
}

/** Applies schema defaults the way the MCP SDK does before a tool handler runs. */
function plan(name: string, args: Record<string, unknown>): ReturnType<GameTool['plan']> {
  const definition = tool(name);
  return definition.plan(z.object(definition.inputSchema).parse(args));
}

type Case = [tool: string, args: Record<string, unknown>, command: string, payload?: Record<string, unknown>];

const cases: Case[] = [
  ['get_live_shop', {}, 'status'],
  ['get_shop_report', {}, 'report'],
  ['list_live_inventory', { query: 'ras' }, 'inventory', { query: 'ras', limit: 35, offset: 0 }],
  ['move_item', { shopSession, inventorySnapshot, itemId: 1, destinationId: 3 }, 'move_item'],
  ['move_item', { shopSession, inventorySnapshot, itemId: 1, destinationId: 3, quantity: 2 }, 'move_item'],
  ['use_item_on_item', { shopSession, inventorySnapshot, itemId: 9, targetItemId: 16 }, 'use_item_on_item'],
  ['use_item_on_item', { ...customer, inventorySnapshot, itemId: 9, offerToken, offerId: 1 }, 'use_item_on_item'],
  ['fit_gun_mod', { shopSession, inventorySnapshot, itemId: 20, targetItemId: 19 }, 'fit_gun_mod'],
  ['deliver_gun_order', { ...customer, expectedPrice: 180, tradeToken }, 'deliver_gun_order'],
  // An item-reward order (game 1.0.1) quotes gunOrderReward 0, which must still reach the bridge.
  ['deliver_gun_order', { ...customer, expectedPrice: 0, tradeToken }, 'deliver_gun_order'],
  ['take_gun_reward', { ...customer, offerToken, offerIds: [2, 5], expectedPrice: 140 }, 'take_gun_reward'],
  ['scratch_ticket', { shopSession, inventorySnapshot, itemId: 7 }, 'scratch_ticket', { shopSession, inventorySnapshot, itemId: 7, redeem: true }],
  ['scratch_ticket', { shopSession, inventorySnapshot, itemId: 7, redeem: false }, 'scratch_ticket'],
  ['call_next_customer', { shopSession }, 'call_next'],
  ['dismiss_current_customer', customer, 'dismiss'],
  ['shop_day_action', { shopSession, action: 'close_report' }, 'close_report', { shopSession }],
  ['end_day', { shopSession }, 'sleep'],
  ['complete_trade', { ...customer, action: 'sell', expectedPrice: 42, tradeToken }, 'sell_negotiated', { ...customer, expectedPrice: 42, tradeToken }],
  ['complete_trade', { ...customer, action: 'buy', expectedPrice: 7, tradeToken }, 'buy_negotiated', { ...customer, expectedPrice: 7, tradeToken }],
  ['complete_trade', { ...customer, action: 'sell_all', expectedPrice: 64, tradeToken }, 'sell_all', { ...customer, expectedPrice: 64, tradeToken }],
  ['complete_trade', { ...customer, action: 'buy_all', expectedPrice: 200, tradeToken }, 'buy_all', { ...customer, expectedPrice: 200, tradeToken }],
  ['select_customer_offer',{ ...customer, offerToken, offerId: 2 }, 'select_customer_offer'],
  ['bargain', { ...customer, type: 'markup', percent: 25 }, 'bargain', { ...customer, bargainType: 'markup', bargainPercent: 25 }],
  ['bargain', { ...customer, type: 'blackmail' }, 'bargain', { ...customer, bargainType: 'blackmail' }],
  ['complete_trade', { ...customer, action: 'wholesale', expectedPrice: 340, tradeToken }, 'accept_wholesale', { ...customer, expectedPrice: 340, tradeToken }],
  ['barter_action', { ...customer, action: 'next' }, 'next_barter_set', customer],
  ['barter_action', { ...customer, action: 'previous' }, 'previous_barter_set', customer],
  ['barter_action', { ...customer, action: 'accept', barterToken }, 'accept_barter', { ...customer, barterToken }],
  ['complete_trade', { ...customer, action: 'information', expectedPrice: 60 }, 'buy_information', { ...customer, expectedPrice: 60 }],
  ['commissary_action', { shopSession, action: 'list' }, 'list_commissary', { shopSession }],
  ['commissary_action', { shopSession, action: 'buy', itemId: 'nutrifruit', expectedPrice: 12 }, 'buy_commissary', { shopSession, commissaryItemId: 'nutrifruit', expectedPrice: 12 }],
  ['commissary_action', { shopSession, action: 'redeem_food_stamps' }, 'redeem_food_stamps', { shopSession }],
  ['commissary_action', { shopSession, action: 'redeem_lottery' }, 'redeem_lottery', { shopSession }],
  ['run_end_action', { shopSession, action: 'continue' }, 'continue_playing', { shopSession }],
  ['exit_to_main_menu', { shopSession }, 'exit_to_menu'],
  ['claim_action', { shopSession, action: 'weigh' }, 'weigh_item', { shopSession }],
  ['capture_screen', {}, 'capture_screen'],
  ['magnifier_action', { shopSession, action: 'enter' }, 'magnifier_enter', { shopSession }],
  ['magnifier_action', { shopSession, action: 'zoom' }, 'magnifier_zoom', { shopSession }],
  ['magnifier_action', { shopSession, action: 'exit' }, 'magnifier_exit', { shopSession }],
  ['use_item', { shopSession, inventorySnapshot, itemId: 6 }, 'use_item'],
  ['tester_action', { shopSession, action: 'confront' }, 'tester_confront', { shopSession }],
  ['tester_action', { shopSession, action: 'match' }, 'tester_match', { shopSession }],
  ['tester_action', { shopSession, action: 'close' }, 'tester_close', { shopSession }],
  ['label_item', { shopSession, inventorySnapshot, itemId: 3, action: 'list' }, 'label_item', { shopSession, inventorySnapshot, itemId: 3 }],
  ['label_item', { shopSession, inventorySnapshot, itemId: 3, action: 'set', category: 'CATEGORY_WATER_PURITY', condition: 'pureWater' }, 'label_item', { shopSession, inventorySnapshot, itemId: 3, labelCategory: 'CATEGORY_WATER_PURITY', labelCondition: 'pureWater' }],
  ['label_item', { shopSession, inventorySnapshot, itemId: 3, action: 'rename', name: ' Spare tank ' }, 'rename_item', { shopSession, inventorySnapshot, itemId: 3, newName: 'Spare tank' }],
  ['fill_request', { shopSession, requestId: 'mother_galaxy_blend', expectedPrice: 450 }, 'fill_request'],
  ['set_nightly_service', { shopSession, serviceId: 'INSURANCE_SERVICE', enabled: false }, 'set_service'],
  ['claim_action', { shopSession, action: 'expose', itemId: 812, featureId: 2, tool: 'notebook' }, 'expose_feature', { shopSession, featureItemId: 812, featureId: 2, exposeTool: 'notebook' }],
  ['inspection_action', { ...customer, offerToken, offerId: 1, action: 'inspect' }, 'inspect_item', { ...customer, offerToken, offerId: 1 }],
  ['inspection_action', { shopSession, inventorySnapshot, itemId: 4, action: 'inspect' }, 'inspect_item', { shopSession, inventorySnapshot, itemId: 4 }],
  ['inspection_action', { shopSession, action: 'confront', optionId: 3 }, 'confront_item', { shopSession, choiceId: 3 }],
  ['inspection_action', { shopSession, action: 'close' }, 'close_inspection', { shopSession }],
  ['appraise_item', { ...customer, offerToken, offerId: 1, estimate: 450 }, 'appraise_item'],
  ['dialogue_action', { shopSession, dialogueToken, action: 'advance' }, 'advance_dialogue', { shopSession, dialogueToken }],
  ['dialogue_action', { shopSession, dialogueToken, action: 'choose', choiceId: 2 }, 'choose_dialogue', { shopSession, dialogueToken, choiceId: 2 }],
  ['dialogue_action', { shopSession, dialogueToken, action: 'choose', choiceId: 2, expectedPrice: 150 }, 'choose_dialogue', { shopSession, dialogueToken, choiceId: 2, expectedPrice: 150 }],
  ['pay_rent', { shopSession, dialogueToken, expectedPrice: 230 }, 'pay_rent'],
  ['phone_action', { shopSession, action: 'list' }, 'list_phone_contacts', { shopSession }],
  ['phone_action', { shopSession, action: 'dial', number: 8376 }, 'dial_phone', { shopSession, phoneNumber: 8376 }],
  ['phone_action', { shopSession, action: 'hang_up' }, 'hang_up_phone', { shopSession }],
  ['wild_network_action', { shopSession, action: 'list' }, 'list_wild_upgrades', { shopSession }],
  ['wild_network_action', { shopSession, action: 'buy', upgradeId: 'example', expectedPrice: 100 }, 'buy_wild_upgrade', { shopSession, upgradeId: 'example', expectedPrice: 100 }],
  ['wild_network_action', { shopSession, action: 'close' }, 'close_wild_network', { shopSession }],
  ['run_end_action', { shopSession, action: 'return_to_menu' }, 'return_to_menu', { shopSession }],
  ['buy_property', { shopSession, expectedPrice: 1000 }, 'buy_property'],
  ['list_save_slots', {}, 'list_saves'],
  ['load_save_slot', { slot: 8 }, 'load_slot'],
  ['load_save_slot', { slot: 140 }, 'load_slot'],
  ['get_new_game_options', {}, 'new_game_options'],
  ['start_new_game', {}, 'new_game', { scenarioId: 'apprentice', difficultyId: 'normal', skipIntro: false, endless: false, perkIds: [] }],
  ['start_new_game', { scenarioId: 'fence', difficultyId: 'hard', skipIntro: true, endless: true, perkIds: ['saving', 'bad_lease'] }, 'new_game'],
  ['quit_game', { shopSession }, 'quit_game'],
  ['quit_game', {}, 'quit_game'],
  ['select_outing_backpack', { shopSession, inventorySnapshot, itemId: 1 }, 'select_outing_backpack'],
  ['afterhours_action', { shopSession, action: 'visit_commissary' }, 'visit_commissary', { shopSession }],
  ['afterhours_action', { shopSession, action: 'return_to_shop', leaveGroundCount: 2 }, 'return_to_shop', { shopSession, leaveGroundCount: 2 }],
  ['fish_tank_action', { shopSession, inventorySnapshot, itemId: 1, action: 'open' }, 'open_fish_tank', { shopSession, inventorySnapshot, itemId: 1 }],
  ['machine_action', { shopSession, inventorySnapshot, itemId: 6, action: 'open' }, 'open_machine', { shopSession, inventorySnapshot, itemId: 6 }],
  ['machine_action', { shopSession, inventorySnapshot, itemId: 6, action: 'inspect' }, 'inspect_machine', { shopSession, inventorySnapshot, itemId: 6 }],
  ['dismantle_machine', { shopSession, inventorySnapshot, itemId: 2, targetItemId: 6 }, 'dismantle_machine', { shopSession, inventorySnapshot, itemId: 2, targetItemId: 6, acceptLoss: false }],
  ['dismantle_machine', { shopSession, inventorySnapshot, itemId: 2, targetItemId: 6, acceptLoss: true }, 'dismantle_machine'],
  ['set_game_status', { shopSession, text: '  Checking the tanks.  ' }, 'set_game_status', { shopSession, statusText: 'Checking the tanks.', statusSeconds: 25 }],
  ['report_current_customer', customer, 'report_customer'],
  ['report_current_customer', { ...customer, reason: 'stolen_goods' }, 'report_customer', { ...customer, reportReason: 'stolen_goods' }],
  ['shotgun_action', { ...customer, action: 'equip' }, 'equip_shotgun', customer],
  ['shotgun_action', { ...customer, action: 'fire' }, 'fire_shotgun', customer],
  ['shotgun_action', { shopSession, action: 'holster' }, 'holster_shotgun', { shopSession }],
];

describe('game tools', () => {
  for (const [name, args, command, payload = args] of cases) {
    it(`maps ${name} ${JSON.stringify(args)} to ${command}`, () => {
      assert.deepEqual(plan(name, args), { command, payload });
    });
  }

  it('covers every tool in the mapping table', () => {
    const tested = new Set(cases.map(([name]) => name));
    assert.deepEqual(gameTools.map(({ name }) => name).filter(name => !tested.has(name)), []);
  });

  it('has unique tool names', () => {
    const names = gameTools.map(({ name }) => name);
    assert.equal(new Set(names).size, names.length);
  });

  it('refuses inconsistent arguments before reaching the game', () => {
    const refusals: [string, Record<string, unknown>][] = [
      ['shotgun_action', { shopSession, action: 'fire' }],
      ['barter_action', { ...customer, action: 'accept' }],
      ['barter_action', { ...customer, action: 'next', barterToken }],
      ['afterhours_action', { shopSession, action: 'search_dumping_ground', leaveGroundCount: 2 }],
      ['dialogue_action', { shopSession, dialogueToken, action: 'choose' }],
      ['dialogue_action', { shopSession, dialogueToken, action: 'advance', choiceId: 1 }],
      ['dialogue_action', { shopSession, dialogueToken, action: 'advance', expectedPrice: 10 }],
      ['phone_action', { shopSession, action: 'dial' }],
      ['phone_action', { shopSession, action: 'list', number: 1 }],
      ['wild_network_action', { shopSession, action: 'buy', upgradeId: 'example' }],
      ['wild_network_action', { shopSession, action: 'list', expectedPrice: 5 }],
      ['use_item_on_item', { shopSession, inventorySnapshot, itemId: 4, targetItemId: 4 }],
      ['use_item_on_item', { ...customer, inventorySnapshot, itemId: 4, offerId: 1 }],
      ['use_item_on_item', { ...customer, inventorySnapshot, itemId: 4, targetItemId: 8, offerToken, offerId: 1 }],
      ['start_new_game', { perkIds: ['saving', 'saving'] }],
      ['start_new_game', { difficultyId: 'custom' }],
      ['start_new_game', { difficultyId: ' Custom ' }],
      ['bargain', { ...customer, type: 'discount' }],
      ['bargain', { ...customer, type: 'threaten', percent: 10 }],
      ['commissary_action', { shopSession, action: 'buy', itemId: 'nutrifruit' }],
      ['commissary_action', { shopSession, action: 'list', expectedPrice: 3 }],
      ['label_item', { shopSession, inventorySnapshot, itemId: 3, action: 'set', category: 'CATEGORY_WATER_PURITY' }],
      ['label_item', { shopSession, inventorySnapshot, itemId: 3, action: 'list', condition: 'pureWater' }],
      ['label_item', { shopSession, inventorySnapshot, itemId: 3, action: 'rename' }],
      ['label_item', { shopSession, inventorySnapshot, itemId: 3, action: 'rename', name: 'x', category: 'CATEGORY_WATER_PURITY' }],
      ['label_item', { shopSession, inventorySnapshot, itemId: 3, action: 'list', name: 'x' }],
      ['claim_action', { shopSession, action: 'weigh', featureId: 2 }],
      ['claim_action', { shopSession, action: 'expose', itemId: 812, featureId: 2 }],
      ['inspection_action', { shopSession, action: 'inspect' }],
      ['inspection_action', { ...customer, offerToken, offerId: 1, inventorySnapshot, itemId: 2, action: 'inspect' }],
      ['inspection_action', { shopSession, action: 'confront' }],
      ['inspection_action', { shopSession, action: 'close', optionId: 1 }],
      ['inspection_action', { shopSession, inventorySnapshot, itemId: 2, action: 'close' }],
    ];
    for (const [name, args] of refusals) {
      const result = plan(name, args);
      assert.ok('error' in result, `${name} ${JSON.stringify(args)} should be refused`);
    }
  });

  it('rejects malformed tokens, IDs and prices', () => {
    assert.throws(() => tool('call_next_customer').plan({ shopSession: 'not-a-token' }));
    assert.throws(() => tool('move_item').plan({ shopSession, inventorySnapshot, itemId: 0, destinationId: 1 }));
    assert.throws(() => tool('pay_rent').plan({ shopSession, dialogueToken, expectedPrice: -1 }));
    assert.throws(() => tool('fill_request').plan({ shopSession, requestId: 'mother_galaxy_blend' }));
    assert.throws(() => tool('load_save_slot').plan({ slot: 1.5 }));
    assert.throws(() => tool('load_save_slot').plan({ slot: -1 }));
    assert.throws(() => tool('start_new_game').plan({ scenarioId: '' }));
    assert.throws(() => tool('bargain').plan({ ...customer, type: 'markup', percent: 30 }));
    assert.throws(() => tool('bargain').plan({ ...customer, type: 'haggle', percent: 10 }));
  });

  it('only sends commands the C# bridge handles', async () => {
    const directory = new URL('../game-bridge/', import.meta.url);
    const sources = await Promise.all((await readdir(directory))
      .filter(file => file.endsWith('.cs'))
      .map(file => readFile(new URL(file, directory), 'utf8')));
    const csharp = sources.join('\n');

    for (const [name, , command] of cases) {
      assert.ok(csharp.includes(`"${command}"`), `${name} sends ${command}, which the bridge does not handle`);
    }
  });

  it('rejects an empty reward pick and dismantling through machine_action', () => {
    const parse = (name: string, args: Record<string, unknown>): boolean => z.object(tool(name).inputSchema).safeParse(args).success;
    assert.equal(parse('take_gun_reward', { ...customer, offerToken, offerIds: [], expectedPrice: 0 }), false);
    assert.equal(parse('machine_action', { shopSession, inventorySnapshot, itemId: 6, action: 'dismantle' }), false);
  });

  it('marks read-only and destructive tools for clients', () => {
    assert.equal(tool('get_live_shop').annotations.readOnlyHint, true);
    assert.equal(tool('list_live_inventory').annotations.readOnlyHint, true);
    assert.equal(tool('get_shop_report').annotations.readOnlyHint, true);
    assert.equal(tool('list_save_slots').annotations.readOnlyHint, true);
    assert.equal(tool('get_new_game_options').annotations.readOnlyHint, true);
    assert.throws(() => tool('shop_day_action').plan({ shopSession, action: 'sleep' }));
    for (const name of ['end_day', 'quit_game', 'dismiss_current_customer', 'shotgun_action', 'report_current_customer', 'use_item_on_item', 'scratch_ticket', 'bargain', 'buy_property', 'complete_trade', 'commissary_action', 'wild_network_action', 'take_gun_reward', 'dismantle_machine']) {
      assert.equal(tool(name).annotations.destructiveHint, true, name);
    }
  });
});
