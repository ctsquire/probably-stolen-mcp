import type { BridgeReply } from './bridge-client.ts';

type ActionHint = { tool: string; reason: string; action?: string };

// These commands return current shop state on success. Inventory moves can return
// the state from before the move, so wait for a fresh status before giving guidance.
const liveTools = new Set([
  'get_live_shop', 'get_shop_report', 'start_new_game', 'load_save_slot', 'continue_playing',
  'shop_day_action', 'dialogue_action', 'barter_action', 'afterhours_action',
  'call_next_customer', 'dismiss_current_customer', 'use_item', 'use_item_on_item', 'tester_action',
  'select_customer_offer', 'weigh_on_scale', 'complete_trade',
]);

const outingRoutes = [
  ['canVisitDumpingGround', 'visit_dumping_ground', 'Go scavenging at the Dumping Ground.'],
  ['canVisitCommissary', 'visit_commissary', 'Visit the Commissary to shop or redeem stamps.'],
  ['canVisitDoctor', 'visit_dr_jackson', 'Visit Dr. Jackson to trade.'],
] as const;

/** Offer a short list for the current interaction. The client still chooses what to do. */
export function actionHints(tool: string, shop: BridgeReply): ActionHint[] {
  if (!shop.ok || !liveTools.has(tool)) return [];
  if (shop.gameLoading === true) {
    return [{ tool: 'get_live_shop', reason: 'Poll until the shop is loaded.' }];
  }
  if (shop.outingInTransit === true) {
    return [{ tool: 'get_live_shop', reason: 'Poll until the outing transition finishes.' }];
  }
  if (shop.runEnded === true) {
    const hints: ActionHint[] = [];
    if (shop.canContinuePlaying === true) hints.push({ tool: 'continue_playing', reason: 'Carry on playing this run.' });
    if (shop.canReturnToMenu === true) hints.push({ tool: 'return_to_main_menu', reason: 'Leave the ending screen for the main menu.' });
    return hints;
  }
  if (shop.atMainMenu === true) {
    return [
      { tool: 'list_save_slots', reason: 'Find the slot number before loading a saved game.' },
      { tool: 'get_new_game_options', reason: 'Read the available scenarios, difficulties, and perks before starting a new game.' },
    ];
  }
  if (shop.reportOpen === true) {
    return tool === 'get_shop_report'
      ? [{ tool: 'shop_day_action', action: 'close_report', reason: 'Dismiss the tablet after reading the report.' }]
      : [{ tool: 'get_shop_report', reason: 'Read the open report, then close it with shop_day_action using close_report.' }];
  }

  if (shop.dialogueToken) {
    if (shop.canAdvanceDialogue === true) {
      return [{ tool: 'dialogue_action', action: 'advance', reason: 'Pass the current dialogueToken to advance the line.' }];
    }
    const choices: unknown[] = Array.isArray(shop.dialogueChoices) ? shop.dialogueChoices : [];
    if (choices.some(choice => typeof choice === 'object' && choice !== null && 'enabled' in choice && choice.enabled === true)) {
      return [{ tool: 'dialogue_action', action: 'choose', reason: 'Use the current dialogueToken and an enabled choiceId that fits the request.' }];
    }
    return [];
  }
  if (shop.testerOpen) return testerHints(shop);
  if (shop.barterActive === true) return barterHints(shop);
  if (shop.outingLocation === 'dr_jackson') return [...tradeHints(shop), ...outingHints(shop)];
  if (shop.outingLocation || shop.shopState === 'CLOSED') return outingHints(shop);
  if (shop.hasCustomer === true) return tradeHints(shop);
  if (shop.canOpenShop === true) {
    return [{ tool: 'shop_day_action', action: 'open_shop', reason: 'Open for business after reading the morning report.' }];
  }
  if (shop.canCallNext === true) return [{ tool: 'call_next_customer', reason: 'The counter is ready for the next customer.' }];
  if (shop.canCloseShop === true) {
    return [{ tool: 'shop_day_action', action: 'close_shop', reason: 'Close the shop when finished serving for the day.' }];
  }
  return [];
}

function testerHints(shop: BridgeReply): ActionHint[] {
  const hints: ActionHint[] = [];
  if (shop.canTesterConfront === true) {
    hints.push({ tool: 'tester_action', action: 'confront', reason: 'Raise the result in testerText with the customer.' });
  }
  if (shop.canTesterMatch === true) {
    hints.push({ tool: 'tester_action', action: 'match', reason: 'Set the owned item’s label to the result in testerText.' });
  }
  hints.push({ tool: 'tester_action', action: 'close', reason: 'Dismiss the testing panel when finished.' });
  return hints;
}

function barterHints(shop: BridgeReply): ActionHint[] {
  const hints: ActionHint[] = [];
  if (shop.canCycleBarter === true) {
    hints.push(
      { tool: 'barter_action', action: 'next', reason: 'View the next offer set with the current customerToken.' },
      { tool: 'barter_action', action: 'previous', reason: 'View the previous offer set with the current customerToken.' },
    );
  }
  if (shop.canAcceptBarter === true) {
    hints.push({ tool: 'barter_action', action: 'accept', reason: 'Accept the displayed exchange with the current customerToken.' });
  } else if (shop.barterAcceptable !== true && (shop.canCycleBarter === true || shop.barterItems)) {
    hints.push({
      tool: 'list_live_inventory',
      reason: 'Find items matching barterText or barterWants, move them to the Back counter with move_item, then refresh with get_live_shop.',
    });
  }
  return hints;
}

function tradeHints(shop: BridgeReply): ActionHint[] {
  const hints: ActionHint[] = [];
  const offers: unknown[] = Array.isArray(shop.customerOffers) ? shop.customerOffers : [];
  if (offers.some(offer => typeof offer === 'object' && offer !== null && 'canSelect' in offer &&
    offer.canSelect === true && (!('selected' in offer) || offer.selected !== true))) {
    hints.push({ tool: 'select_customer_offer', reason: 'Choose a selectable offerId and pass the current customerToken and offerToken.' });
  }
  if (shop.canWeighItem === true) {
    hints.push({ tool: 'weigh_on_scale', reason: 'Record the weight of the item on the scale in the notebook.' });
  }
  if (shop.canBuy === true) {
    hints.push({ tool: 'complete_trade', reason: 'To buy, use direction buy with the current customerToken and negotiatedPrice as expectedPrice.' });
  }
  if (shop.canSell === true) {
    hints.push({ tool: 'complete_trade', reason: 'To sell, use direction sell with the current customerToken and negotiatedPrice as expectedPrice.' });
  }
  return hints;
}

function outingHints(shop: BridgeReply): ActionHint[] {
  const hints: ActionHint[] = [];
  if (!shop.outingLocation) {
    for (const [flag, action, reason] of outingRoutes) {
      if (shop[flag] === true) hints.push({ tool: 'afterhours_action', action, reason });
    }
    return hints;
  }
  if (shop.canSearchDumpingGround === true) {
    hints.push({ tool: 'afterhours_action', action: 'search_dumping_ground', reason: 'Make one search, then check the ground for loot.' });
  }
  if (shop.canReturnToShop === true) {
    if (shop.outingLocation === 'commissary') {
      hints.push({ tool: 'commissary_action', action: 'list', reason: 'Read the current stock and token prices before buying.' });
    }
    if (shop.outingLocation !== 'dr_jackson' && typeof shop.groundStacks === 'number' && shop.groundStacks > 0) {
      hints.push({ tool: 'list_live_inventory', reason: 'Check the ground and pack items with move_item before returning to the shop.' });
    } else {
      hints.push({ tool: 'afterhours_action', action: 'return_to_shop', reason: 'Head back when finished with the outing.' });
    }
  }
  return hints;
}
