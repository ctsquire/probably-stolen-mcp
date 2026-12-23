import type { BridgeReply } from './bridge-client.ts';

type ActionHint = { tool: string; reason: string; action?: string };

// These commands return current shop state on success. Inventory moves can return
// the state from before the move, so wait for a fresh status before giving guidance.
const liveTools = new Set([
  'get_live_shop', 'get_shop_report', 'start_new_game', 'load_save_slot', 'run_end_action',
  'shop_day_action', 'end_day', 'dialogue_action', 'barter_action', 'afterhours_action',
  'call_next_customer', 'dismiss_current_customer', 'use_item', 'use_item_on_item', 'tester_action',
  'select_customer_offer', 'claim_action', 'complete_trade', 'bargain',
  'deliver_gun_order', 'pay_rent', 'buy_property', 'appraise_item', 'inspection_action',
  'report_current_customer', 'shotgun_action',
]);

const isObject = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null;
const rows = (value: unknown): Record<string, unknown>[] => (Array.isArray(value) ? value.filter(isObject) : []);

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
    if (shop.canContinuePlaying === true) hints.push({ tool: 'run_end_action', action: 'continue', reason: 'Carry on playing this run.' });
    if (shop.canReturnToMenu === true) hints.push({ tool: 'run_end_action', action: 'return_to_menu', reason: 'Leave the ending screen for the main menu.' });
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
    const hints: ActionHint[] = [];
    if (shop.canBuyProperty === true) {
      hints.push({ tool: 'buy_property', reason: 'The Landlord is offering the buyout; pass propertyPrice as expectedPrice to buy the shop.' });
    }
    if (shop.canPayRentNow === true) {
      hints.push({ tool: 'pay_rent', reason: 'Pay the quoted rentAmount with the current dialogueToken.' });
    }
    if (shop.canAdvanceDialogue === true) {
      hints.push({ tool: 'dialogue_action', action: 'advance', reason: 'Pass the current dialogueToken to advance the line.' });
    } else if (rows(shop.dialogueChoices).some(choice => choice.enabled === true && choice.priceEffect !== 'unknown')) {
      const movesCredits = rows(shop.dialogueChoices).some(choice => choice.enabled === true &&
        (choice.priceEffect === 'pay' || choice.priceEffect === 'receive'));
      hints.push({
        tool: 'dialogue_action',
        action: 'choose',
        reason: movesCredits
          ? 'Use the current dialogueToken and an enabled choiceId with a known credit effect. If that choice has a price, pass it as expectedPrice.'
          : 'Use the current dialogueToken and an enabled choiceId with a known credit effect that fits the request.',
      });
    }
    return hints;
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
    hints.push({ tool: 'barter_action', action: 'accept', reason: 'Accept the displayed exchange with the current customerToken and barterToken.' });
  } else if (shop.barterAcceptable !== true && (shop.canCycleBarter === true || shop.barterItems)) {
    hints.push({
      tool: 'list_live_inventory',
      reason: 'Find items matching barterText or barterWants, move them to the Back counter with move_item, then refresh with get_live_shop.',
    });
  }
  return hints;
}

/** An item-reward order reports gunOrderReward 0 because it pays in goods, not because it is worthless. */
function gunOrderReason(shop: BridgeReply): string {
  const parts = shop.gunOrderRewardKind === 'items'
    ? ['The gun meets the order. It pays in goods, not credits: gunOrderReward is 0, and gunOrderRewardAllowance is how many credits\' worth of goods you may take afterwards with take_gun_reward. Pass gunOrderReward (0) as expectedPrice and gunOrderTradeToken as tradeToken.']
    : ['The gun meets the order; pass gunOrderReward as expectedPrice and gunOrderTradeToken as tradeToken.'];
  if (shop.gunOrderFactionDeal === true) parts.push('The faction discount is accepted, so the credit amounts are already discounted.');
  return parts.join(' ');
}

function tradeHints(shop: BridgeReply): ActionHint[] {
  const hints: ActionHint[] = [];
  const offers = rows(shop.customerOffers);
  // Reward goods of a gun order are only taken with take_gun_reward, even if an older bridge marks them selectable.
  if (offers.some(offer => offer.canSelect === true && offer.selected !== true && !(typeof offer.rewardValue === 'number' && offer.rewardValue > 0))) {
    hints.push({ tool: 'select_customer_offer', reason: 'Choose a selectable offerId and pass the current customerToken and offerToken.' });
  }
  if (offers.some(offer => offer.inspectable === true)) {
    hints.push({ tool: 'inspection_action', action: 'inspect', reason: 'Look closely at an inspectable offer before trading for it.' });
  }
  if (shop.canWeighItem === true) {
    hints.push({ tool: 'claim_action', action: 'weigh', reason: 'Record the weight of the item on the scale in the notebook.' });
  }
  if (shop.customerIntent === 'APPRAISAL_SERVICE' && offers.length > 0) {
    hints.push({ tool: 'appraise_item', reason: 'Quote a value for the item the customer brought.' });
  }
  if (shop.canDeliverGunOrder === true) {
    hints.push({ tool: 'deliver_gun_order', reason: gunOrderReason(shop) });
  }
  if (shop.gunRewardPickOpen === true && typeof shop.gunRewardLeft === 'number' && shop.gunRewardLeft > 0) {
    hints.push({
      tool: 'take_gun_reward',
      reason: 'The order is delivered and pays in goods: take customerOffers worth up to gunRewardLeft credits (sum their rewardValue) before dismissing the customer, or the rest is lost.',
    });
  }
  if (shop.canBuyInformation === true) {
    hints.push({ tool: 'complete_trade', action: 'information', reason: 'Pay infoPrice to hear what the information dealer knows.' });
  }
  if (shop.canAcceptWholesale === true) {
    hints.push({ tool: 'complete_trade', action: 'wholesale', reason: 'Buy the whole offer using wholesalePrice and wholesaleTradeToken.' });
  }
  if (shop.canBuyAll === true) {
    hints.push({ tool: 'complete_trade', action: 'buy_all', reason: 'Buy every offered item together; pass buyAllValue and buyAllTradeToken.' });
  }
  if (shop.canSellAll === true) {
    hints.push({ tool: 'complete_trade', action: 'sell_all', reason: 'Sell everything on the scale the customer wants; pass sellAllValue and sellAllTradeToken.' });
  }
  if (shop.bargainAvailable === true && rows(shop.bargainOptions).some(option => option.canOffer === true)) {
    hints.push({ tool: 'bargain', reason: 'Compare successChance and leaveChance in bargainOptions before adjusting the price.' });
  }
  if (shop.canBuy === true) {
    hints.push({ tool: 'complete_trade', action: 'buy', reason: 'Buy the negotiated item with the current customerToken with negotiatedPrice and negotiatedTradeToken.' });
  }
  if (shop.canSell === true) {
    hints.push({ tool: 'complete_trade', action: 'sell', reason: 'Sell the negotiated item with the current customerToken with negotiatedPrice and negotiatedTradeToken.' });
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
