import assert from 'node:assert/strict';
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
      'select_customer_offer'), ['weigh_on_scale', 'complete_trade']);
    assert.deepEqual(commands({ outingLocation: 'dr_jackson', canBuy: true, canReturnToShop: true }), [
      'complete_trade', 'afterhours_action return_to_shop',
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
    assert.deepEqual(commands({ hasCustomer: true, canBuyInformation: true }, 'bargain'), ['buy_information']);
    assert.deepEqual(commands({ hasCustomer: true, canAcceptWholesale: true, canBuyAll: true, customerOffers: [{ canSelect: true }] }), [
      'select_customer_offer', 'accept_wholesale', 'trade_all buy',
    ]);
    assert.deepEqual(commands({ hasCustomer: true, canSellAll: true, canSell: true }, 'trade_all'), ['trade_all sell', 'complete_trade']);
    assert.deepEqual(commands({ hasCustomer: true, bargainAvailable: true, bargainOptions: [{ canOffer: false }, { canOffer: true }] }), ['bargain']);
    assert.deepEqual(commands({ hasCustomer: true, bargainAvailable: true, bargainOptions: [{ canOffer: false }] }), []);
    assert.deepEqual(commands({ hasCustomer: true, customerIntent: 'APPRAISAL_SERVICE', customerOffers: [{ inspectable: true }] }), [
      'inspection_action inspect', 'appraise_item',
    ]);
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
    assert.deepEqual(commands(ending), ['return_to_main_menu']);
    assert.deepEqual(commands({ ...ending, canContinuePlaying: true }), ['continue_playing', 'return_to_main_menu']);
    assert.deepEqual(commands({ ok: false, reportOpen: true }), []);
    assert.deepEqual(commands({ barterActive: true, canAcceptBarter: true }, 'move_item'), []);
  });
});
