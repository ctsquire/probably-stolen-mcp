import { z } from 'zod';

const token = z.string().regex(/^[a-f0-9]{32}$/);
const rowId = z.int().min(1).max(100_000);
const price = z.int().min(0);

export type ToolAnnotations = {
  readOnlyHint: boolean;
  destructiveHint?: boolean;
  idempotentHint?: boolean;
  openWorldHint: boolean;
};

/** A bridge command to send, or the reason the arguments were refused before reaching the game. */
export type CommandPlan =
  | { command: string; payload: Record<string, unknown> }
  | { error: string };

export type GameTool = {
  name: string;
  title: string;
  description: string;
  inputSchema: z.ZodRawShape;
  annotations: ToolAnnotations;
  /** The reply names a screenshot (`screenshotFile`) in the bridge folder to return as an image. */
  returnsImage?: boolean;
  /**
   * A successful call changes item IDs, so the server lists the inventory again (with the filter of
   * the last list_live_inventory call) and returns it as `inventory`, saving the client a round trip.
   */
  refreshesInventory?: boolean;
  /** Validates raw tool arguments and maps them to a bridge command. Throws on invalid input. */
  plan: (input: unknown) => CommandPlan;
};

function defineTool<Shape extends z.ZodRawShape>(spec: Omit<GameTool, 'inputSchema' | 'plan'> & {
  inputSchema: Shape;
  plan: (input: z.infer<z.ZodObject<Shape>>) => CommandPlan;
}): GameTool {
  const schema = z.object(spec.inputSchema);
  return { ...spec, plan: input => spec.plan(schema.parse(input)) };
}

/** Drops undefined fields so the request only carries the arguments that were given. */
function compact(values: Record<string, unknown>): Record<string, unknown> {
  return Object.fromEntries(Object.entries(values).filter(([, value]) => value !== undefined));
}

const send = (command: string, payload: Record<string, unknown> = {}): CommandPlan => ({ command, payload: compact(payload) });

const readOnly: ToolAnnotations = { readOnlyHint: true, openWorldHint: false };
const action: ToolAnnotations = { readOnlyHint: false, destructiveHint: false, idempotentHint: false, openWorldHint: false };
const destructive: ToolAnnotations = { ...action, destructiveHint: true };

const customDifficultyMessage = 'The custom difficulty (House Rules) cannot be started with this tool, because its rules are set on the game\'s own settings screen. Ask the player to set up a Custom run in the game\'s menu, or choose another difficulty from get_new_game_options.';

export const gameTools: GameTool[] = [
  defineTool({
    name: 'get_live_shop',
    title: 'Read the live Probably Stolen shop',
    description: 'Read the running game directly through the in-game bridge. Returns current dialogue, choices, rent and mortgage status, what the customer buys (customerWants, customerRefuses, customerRestrictions, customerAttractedBy), customer offers with their price and tooltip details, the item being negotiated (negotiatedItemDetails, negotiatedItemFeatures with tablet claims and notebook discoveries, canWeighItem), the open close-up inspection, trades, bargaining options, wholesale, barter and information-dealer deals, custom gun orders (gunOrderRewardKind says whether one pays in credits or goods), security actions, after-hours status, the run ending (runEnded, endingId, endingReason, canContinuePlaying), the mortgage payoff (mortgagePayoffAmount, the loan shark\'s pay-it-all-off price), Night Eating (nightEatingActive and nightEatingChance, the percent chance tonight), and the running gameVersion with dialoguePricesVerified (true when the bridge\'s dialogue prices were checked on this game version; otherwise choices it prices by name report priceEffect unknown). While a game is starting, gameLoading is true. actionHints names relevant tools and actions for the current interaction when guidance is available.',
    inputSchema: {},
    annotations: readOnly,
    plan: () => send('status'),
  }),

  defineTool({
    name: 'get_shop_report',
    title: 'Read the shop report',
    description: 'Read what the morning report tablet shows: the Nightly Report (nightlyReport: what happened overnight, such as burglaries, unpaid services or missed customers, followed by the morning reminders), known events for the next two weeks with their days and price effects on item types (reportEvents), the Landlord\'s rent notice and the buyout price notice, total wealth, store attractiveness and the trash penalty, Commissary tokens, active starting perks, the nightly services charged when sleeping (nightlyServices, nightlyServicesCost), faction requests on the shop PC (requests), the wanted posters (wantedPosters), the clientele board (clientele: who the display case and the day will bring), and the Exchange trades available through the trash can (exchangeOffers). reportOpen says whether the tablet is on screen. Read this report every morning, then close the tablet with shop_day_action close_report.',
    inputSchema: {},
    annotations: readOnly,
    plan: () => send('report'),
  }),

  defineTool({
    name: 'list_live_inventory',
    title: 'List owned items and containers in the live game',
    description: 'At the shop, read inventory, the document holder (including labelers stored in the dossier), counters, display case, the unlocked faucet (fill water containers with use_item_on_item), the vending machine and water fountain (they sell their stock overnight), the trash can (the Exchange trades through it), and owned storage. At the Dumping Ground or the Commissary, read the ground (loot or purchases), pockets, and backpack storage. Search by item name, identifier, or container. details holds the game\'s hover tooltip (value, stolen or contraband status, condition, and stats such as a gun\'s), inspectable marks items with a close-up, and important marks items the game protects (Night Eating, repossession and random theft skip them; the player cannot mark items). While the Night Eating perk is active, nightEatingTarget marks items it can eat overnight. machinePart describes a ruined machine\'s part. To sell to a buying customer, move the item to the Back counter (the scale) and then use complete_trade. Use the returned shopSession, inventorySnapshot, itemId, and destination containerId with move_item.',
    inputSchema: {
      query: z.string().trim().min(1).max(160).optional(),
      limit: z.int().min(1).max(100).default(35),
      offset: z.int().min(0).max(100_000).default(0),
    },
    annotations: readOnly,
    plan: args => send('inventory', args),
  }),

  defineTool({
    name: 'move_item',
    title: 'Move an item between Probably Stolen containers',
    description: 'Transfer an owned item or part of its stack into a different listed container using normal game placement rules. Omit quantity for the whole stack. Use matching IDs from the latest list_live_inventory result. IDs change after every move: on success the reply\'s inventory field holds the refreshed listing (same filter as the last list_live_inventory) with the new IDs. After a refused or partial move, list the inventory again. Only call this tool when the user requests gameplay.',
    inputSchema: {
      shopSession: token,
      inventorySnapshot: token,
      itemId: rowId,
      destinationId: rowId,
      quantity: z.int().min(1).max(2_147_483_647).optional(),
    },
    annotations: action,
    refreshesInventory: true,
    plan: args => send('move_item', args),
  }),

  defineTool({
    name: 'use_item_on_item',
    title: 'Use one item on another',
    description: 'Use an owned item on an inventory item or a current customer offer, as if dropping it onto that item in the game. To fill a water container, pass its itemId and the unlocked faucet\'s item ID as targetItemId. You can also pour a Jug of Water into a RAS Water Tank, cut a fish with a Kitchen Knife (the first use kills, the second butchers), or fit Scrap Metal to a Recirculating Aquaculture System. Pass itemId from list_live_inventory. For an inventory target pass targetItemId from that snapshot. To test a customer\'s water or chemicals, pass customerToken, offerToken and offerId from get_live_shop. The game refuses combinations it does not allow. Item IDs change afterwards: on success the reply\'s inventory field lists the inventory again with the new IDs. Only call this tool when the user requests gameplay.',
    inputSchema: {
      shopSession: token,
      inventorySnapshot: token,
      itemId: rowId,
      targetItemId: rowId.optional(),
      customerToken: token.optional(),
      offerToken: token.optional(),
      offerId: rowId.optional(),
    },
    annotations: destructive,
    refreshesInventory: true,
    plan: args => {
      if (args.targetItemId !== undefined) {
        if (args.customerToken || args.offerToken || args.offerId) return { error: 'Choose either an inventory item or a customer offer as the target.' };
        if (args.itemId === args.targetItemId) return { error: 'Choose two different items.' };
      } else if (!args.customerToken || !args.offerToken || !args.offerId) {
        return { error: 'Pass targetItemId or the current customerToken, offerToken and offerId.' };
      }
      return send('use_item_on_item', args);
    },
  }),

  defineTool({
    name: 'fit_gun_mod',
    title: 'Fit a gun mod to a gun',
    description: 'Fit an owned gun mod (sight, laser, suppressor, magazine, springs, and so on) into the first free compatible slot of a gun, as if dragging it onto the gun\'s mod window. Works on your own guns and on a customer\'s gun left for a service order. Inventory rows show each gun\'s current stats and each mod\'s slot and stat changes in details. To take a mod off, move it to the shop inventory with move_item. Item IDs change afterwards: on success the reply\'s inventory field lists the inventory again with the new IDs. Only call this tool when the user requests gameplay.',
    inputSchema: {
      shopSession: token,
      inventorySnapshot: token,
      itemId: rowId,
      targetItemId: rowId,
    },
    annotations: action,
    refreshesInventory: true,
    plan: args => args.itemId === args.targetItemId
      ? { error: 'Choose a mod and a different gun.' }
      : send('fit_gun_mod', args),
  }),

  defineTool({
    name: 'deliver_gun_order',
    title: 'Deliver a custom gun order',
    description: 'For a customer with a custom gun order (gunOrderActive in get_live_shop), hand over the gun on the scale (back counter) or, for a service order, the customer\'s gun on the counter. gunOrderRequirements lists mandatory and bonus stat targets with the gun\'s current values. Deliver when canDeliverGunOrder is true, passing the current customerToken, gunOrderReward as expectedPrice and gunOrderTradeToken as tradeToken. The gun is gone afterwards, so check that gunOrderGun is the one the player means to give; the token stops matching if the gun, its mods or the reward changes. When gunOrderRewardKind is items, the order pays in goods instead of credits: gunOrderReward is 0 (pass 0), gunOrderCreditValue is what it would pay in credits and gunOrderRewardAllowance is how many credits\' worth of the customer\'s goods (listed in customerOffers with rewardValue) the player may take, so do not treat the order as worthless. After delivering, gunRewardPickOpen is true: pick the goods with take_gun_reward before dismissing the customer. gunOrderFaction names the faction of a faction order; gunOrderFactionDeal true means its discount is accepted and already in the credit amounts. Refresh afterwards: the customer may stay to buy ammo, a melee weapon, or munitions.',
    inputSchema: { shopSession: token, customerToken: token, expectedPrice: price, tradeToken: token },
    annotations: action,
    plan: args => send('deliver_gun_order', args),
  }),

  defineTool({
    name: 'take_gun_reward',
    title: 'Take goods as the reward for a delivered gun order',
    description: 'After delivering a gun order that pays in goods (gunRewardPickOpen in get_live_shop), take some of the customer\'s goods from customerOffers. Pass the current customerToken and offerToken, the offerIds to take, and as expectedPrice the sum of their rewardValue. The total must fit within gunRewardLeft. The bridge moves them onto the scale and presses the game\'s Take button, so the goods become yours and the reward left shrinks; you can call it again for more. Goods not taken are lost when the customer is dismissed. Only call this tool when the user requests gameplay.',
    inputSchema: { shopSession: token, customerToken: token, offerToken: token, offerIds: z.array(rowId).min(1).max(40), expectedPrice: price },
    annotations: destructive,
    plan: args => send('take_gun_reward', args),
  }),

  defineTool({
    name: 'scratch_ticket',
    title: 'Scratch a Scratcher Ticket',
    description: 'Scratch all three panels of an owned Scratcher Ticket, at the shop or at the Dumping Ground, using the game\'s own scratch logic (including the luck reroll when a fresh ticket is opened). A winning ticket is cashed in for its prize unless redeem is false. Pass itemId and inventorySnapshot from the latest list_live_inventory. The result says whether it won and how much. Item IDs change afterwards: on success the reply\'s inventory field lists the inventory again with the new IDs. Only call this tool when the user requests gameplay.',
    inputSchema: {
      shopSession: token,
      inventorySnapshot: token,
      itemId: rowId,
      redeem: z.boolean().default(true),
    },
    annotations: destructive,
    refreshesInventory: true,
    plan: args => send('scratch_ticket', args),
  }),

  defineTool({
    name: 'call_next_customer',
    title: 'Call the next Probably Stolen customer',
    description: 'Call the next customer in the active shop. First use get_live_shop and pass its shopSession only if canCallNext is true. Call only when the user requests gameplay.',
    inputSchema: { shopSession: token },
    annotations: action,
    plan: args => send('call_next', args),
  }),

  defineTool({
    name: 'dismiss_current_customer',
    title: 'Dismiss the current Probably Stolen customer',
    description: 'Dismiss the current customer without calling another. First use get_live_shop and pass its shopSession and customerToken only if canDismiss is true. Call only when the user requests gameplay.',
    inputSchema: { shopSession: token, customerToken: token },
    annotations: destructive,
    plan: args => send('dismiss', args),
  }),

  defineTool({
    name: 'report_current_customer',
    title: 'Use the in-game alarm on the current customer',
    description: 'Press the alarm for a customer when canReportCustomer is true. A report without a reason is evaluated by the game and can result in a fine. Optionally pass stolen_goods or contraband to require matching evidence on the counter before pressing the alarm. Read get_live_shop for offer evidence and both current tokens.',
    inputSchema: { shopSession: token, customerToken: token, reason: z.enum(['stolen_goods', 'contraband']).optional() },
    annotations: destructive,
    plan: ({ reason, ...args }) => send('report_customer', { ...args, reportReason: reason }),
  }),

  defineTool({
    name: 'shotgun_action',
    title: 'Equip, fire, or holster the in-game shop shotgun',
    description: 'Use the shop shotgun for suspected Augs. Read get_live_shop and equip with its current customer token when canEquipShotgun is true. Wait for canFireShotgun and use the same token to fire, or holster. The game determines whether the customer was an Aug and applies the outcome.',
    inputSchema: { shopSession: token, customerToken: token.optional(), action: z.enum(['equip', 'fire', 'holster']) },
    annotations: destructive,
    plan: ({ action: step, customerToken, shopSession }) => {
      if (step !== 'holster' && !customerToken) {
        return { error: 'Equip and fire require the current customer token from get_live_shop.' };
      }
      return send(`${step}_shotgun`, { shopSession, customerToken });
    },
  }),

  defineTool({
    name: 'shop_day_action',
    title: 'Operate the shop day',
    description: 'Read get_live_shop first. Every morning, read get_shop_report, then use close_report. Use open_shop to start business or close_shop to close an empty shop. To sleep and advance the day, use end_day, which overwrites the current save.',
    inputSchema: { shopSession: token, action: z.enum(['close_report', 'open_shop', 'close_shop']) },
    annotations: action,
    plan: ({ action: step, shopSession }) => send(step, { shopSession }),
  }),

  defineTool({
    name: 'end_day',
    title: 'Sleep and save',
    description: 'Sleep in the closed shop, pay tonight\'s nightly services, advance to the next morning, and save. Before sleeping, check canSleep, outingsLeft, and canVisitDumpingGround in get_live_shop. Sleeping overwrites the current save. The game destroys anything left on the front counter overnight, so the bridge first moves owned items worth anything into the shop inventory, and refuses only when one does not fit. Never sleep in a save you were asked only to test or inspect. Start a new game for tests that require sleeping. Only call this tool when the user requests gameplay.',
    inputSchema: { shopSession: token },
    annotations: destructive,
    plan: args => send('sleep', args),
  }),

  defineTool({
    name: 'select_outing_backpack',
    title: 'Choose a backpack for the next outing',
    description: 'While the shop is closed, select an owned backpack from the latest list_live_inventory result. The item must have canBeOutingBackpack set. The game equips it when you leave.',
    inputSchema: { shopSession: token, inventorySnapshot: token, itemId: rowId },
    annotations: action,
    refreshesInventory: true,
    plan: args => send('select_outing_backpack', args),
  }),

  defineTool({
    name: 'afterhours_action',
    title: 'Travel, scavenge, or return after closing',
    description: 'Read get_live_shop before acting. Visit the Dumping Ground, the Commissary, or Dr. Jackson if the game allows that route. At Dr. Jackson (atDrJackson), trade over the counters with the usual customer tools. Search at the Dumping Ground or return from an outing. Pack loot with list_live_inventory and move_item first. Pass the exact current groundStacks as leaveGroundCount if deliberately leaving loot behind. Refresh status to verify arrival.',
    inputSchema: {
      shopSession: token,
      action: z.enum(['visit_dumping_ground', 'visit_commissary', 'visit_dr_jackson', 'search_dumping_ground', 'return_to_shop']),
      leaveGroundCount: z.int().min(1).max(100_000).optional(),
    },
    annotations: destructive,
    plan: ({ action: step, leaveGroundCount, shopSession }) => {
      if (leaveGroundCount !== undefined && step !== 'return_to_shop') {
        return { error: 'leaveGroundCount only applies when returning to the shop.' };
      }
      return send(step, { shopSession, leaveGroundCount });
    },
  }),

  defineTool({
    name: 'commissary_action',
    title: 'Shop at the Commissary',
    description: 'At the Commissary (outingLocation commissary in get_live_shop): list its stock with prices in Commissary tokens, buy an item by itemId at its listed price, redeem the food stamps you own for tokens, or cash in winning lottery tickets for credits. Purchases land on the after-hours ground; pack them into a pocket or backpack with list_live_inventory and move_item before returning to the shop. Only call this tool when the user requests gameplay.',
    inputSchema: {
      shopSession: token,
      action: z.enum(['list', 'buy', 'redeem_food_stamps', 'redeem_lottery']),
      itemId: z.string().trim().min(1).max(80).optional(),
      expectedPrice: price.optional(),
    },
    annotations: destructive,
    plan: ({ action: step, itemId, expectedPrice, shopSession }) => {
      const extras = [itemId, expectedPrice].filter(value => value !== undefined).length;
      if (extras !== (step === 'buy' ? 2 : 0)) {
        return { error: 'Pass an item ID and a price only when buying a listed Commissary item.' };
      }
      const commands = { list: 'list_commissary', buy: 'buy_commissary', redeem_food_stamps: 'redeem_food_stamps', redeem_lottery: 'redeem_lottery' } as const;
      return send(commands[step], { shopSession, commissaryItemId: itemId, expectedPrice });
    },
  }),

  defineTool({
    name: 'fish_tank_action',
    title: 'Inspect, open, or close an aquaculture tank',
    description: 'Choose an owned Recirculating Aquaculture System from the latest list_live_inventory. Returns window visibility, live stock, water volume and required amount, waste percentage, power, and container IDs for the fish grid, water slot, and feed dispenser slot.',
    inputSchema: { shopSession: token, inventorySnapshot: token, itemId: rowId, action: z.enum(['inspect', 'open', 'close']) },
    annotations: { ...action, idempotentHint: true },
    plan: ({ action: step, ...args }) => send(`${step}_fish_tank`, args),
  }),

  defineTool({
    name: 'machine_action',
    title: 'Inspect, open, or close a machine',
    description: 'Choose an owned ruined machine, Recycler, Deconstructor or Ammo Reloading Press (game 1.0.1) from the latest list_live_inventory. Returns machineKind, machineWindowOpen and machineStatus: for a ruined machine whether a section is still sealed, what its contents are worth and what dismantling yields; for the others their nightly capacity, yield, press progress and power. A ruined machine only creates its outer parts the first time its window opens, so open it before working on it, then list the inventory again: its parts appear in its grids with machinePart describing each one. Work on parts with use_item_on_item (Screwdriver on screws, Wire Cutter on wires and so on), and load or empty any machine\'s grids with move_item. Machines work overnight.',
    inputSchema: { shopSession: token, inventorySnapshot: token, itemId: rowId, action: z.enum(['inspect', 'open', 'close']) },
    annotations: { ...action, idempotentHint: true },
    plan: ({ action: step, ...args }) => send(`${step}_machine`, args),
  }),

  defineTool({
    name: 'dismantle_machine',
    title: 'Dismantle a ruined machine for salvage',
    description: 'Destroy an owned ruined machine with a Plasma Cutter (or another tool the game accepts) for its salvage. Pass itemId for the tool and targetItemId for the machine from the latest list_live_inventory. Read machine_action inspect first: anything still inside is destroyed with the machine. When a section was never opened or the contents are worth 50 credits or more, the game would ask first, so the bridge refuses unless acceptLoss is true. Only call this tool when the user requests gameplay.',
    inputSchema: { shopSession: token, inventorySnapshot: token, itemId: rowId, targetItemId: rowId, acceptLoss: z.boolean().default(false) },
    annotations: destructive,
    plan: args => send('dismantle_machine', args),
  }),

  defineTool({
    name: 'set_game_status',
    title: 'Show a brief MCP status in the game',
    description: 'Display a short player-facing update about the current action, next step, or result in a small in-game box. The box does not intercept clicks and clears after the duration. Pass an empty text to clear immediately.',
    inputSchema: {
      shopSession: token,
      text: z.string().trim().max(180).default(''),
      seconds: z.int().min(5).max(120).default(25),
    },
    annotations: action,
    plan: ({ shopSession, text, seconds }) => send('set_game_status', { shopSession, statusText: text, statusSeconds: seconds }),
  }),

  defineTool({
    name: 'complete_trade',
    title: 'Complete a deal with the current customer at the quoted price',
    description: 'Pay or receive the exact price get_live_shop quotes, with the current customerToken. Refresh afterwards. Actions: ' +
      'buy or sell the negotiated item (canBuy or canSell; pass negotiatedPrice and negotiatedTradeToken). ' +
      'sell_all: sell everything on the scale that the customer will buy (canSellAll; pass sellAllValue and sellAllTradeToken). ' +
      'buy_all: buy every offered item (canBuyAll; pass buyAllValue and buyAllTradeToken). On a partial move, the reply lists what moved onto the scale. ' +
      'wholesale: buy the whole offer at the wholesale discount (canAcceptWholesale; pass wholesalePrice and wholesaleTradeToken). ' +
      'Pass the matching quote token as tradeToken and the price as expectedPrice. ' +
      'information: pay an information dealer (canBuyInformation; pass infoPrice), then advance the dialogue to hear it. ' +
      'Only call this tool when the user requests gameplay.',
    inputSchema: {
      shopSession: token,
      customerToken: token,
      action: z.enum(['buy', 'sell', 'buy_all', 'sell_all', 'wholesale', 'information']),
      expectedPrice: price,
      tradeToken: token.optional(),
    },
    annotations: destructive,
    plan: ({ action: deal, ...args }) => {
      if (deal !== 'information' && args.tradeToken === undefined) {
        return { error: 'Pass tradeToken from the matching quote in get_live_shop.' };
      }
      const commands = {
        buy: 'buy_negotiated', sell: 'sell_negotiated', buy_all: 'buy_all', sell_all: 'sell_all',
        wholesale: 'accept_wholesale', information: 'buy_information',
      } as const;
      return send(commands[deal], args);
    },
  }),

  defineTool({
    name: 'bargain',
    title: 'Bargain with the current customer',
    description: 'Use the negotiation panel\'s Bargain window. Read get_live_shop first: bargainAvailable and bargainBlockReason say whether bargaining is possible now, and bargainOptions lists each type the game offers with its percents, the game\'s successChance and leaveChance for each percent, and canOffer. When the customer buys from you: discount lowers your price (always accepted, raises their budget and your reputation gain) and markup raises it (may be refused, or the customer may walk out). When the customer sells to you: buying_markup pays more (always accepted) and buying_discount pays less (may be refused or walk out). blackmail and threaten take 20% but only work on a wanted customer or an Aug respectively and cost reputation otherwise. Pass percent (10, 25, 50, or 75) for the first four types only. Each type can be tried once per customer. Advance the reply with dialogue_action, then read the new negotiated price before trading. Only call this tool when the user requests gameplay.',
    inputSchema: {
      shopSession: token,
      customerToken: token,
      type: z.enum(['discount', 'markup', 'buying_markup', 'buying_discount', 'blackmail', 'threaten']),
      percent: z.union([z.literal(10), z.literal(25), z.literal(50), z.literal(75)]).optional(),
    },
    annotations: destructive,
    plan: ({ type, percent, ...args }) => {
      const fixed = type === 'blackmail' || type === 'threaten';
      if (fixed !== (percent === undefined)) {
        return { error: 'Pass a percent for discount, markup, buying_markup, and buying_discount only.' };
      }
      return send('bargain', { ...args, bargainType: type, bargainPercent: percent });
    },
  }),

  defineTool({
    name: 'barter_action',
    title: 'Show another barter offer or accept a barter',
    description: 'For a bartering customer (barterActive in get_live_shop): barterText and barterItems describe what they offer, barterWants lists explicit conditions, barterItemPlacedResponse gives the customer\'s assessment of the items on the Back counter even when barterWants is empty, and barterSet / barterSetCount show which of their offers is on the counter. Use next or previous when canCycleBarter is true to show another offer. To accept, move the wanted items from your inventory to the Back counter with move_item until barterAcceptable is true, then use accept when canAcceptBarter is true, passing the current barterToken (it changes whenever the offer or the items on either counter change). Refresh afterwards. Only call this tool when the user requests gameplay.',
    inputSchema: { shopSession: token, customerToken: token, action: z.enum(['next', 'previous', 'accept']), barterToken: token.optional() },
    annotations: action,
    plan: ({ action: step, barterToken, ...args }) => {
      if ((step === 'accept') !== (barterToken !== undefined)) {
        return { error: 'Pass the current barterToken from get_live_shop when accepting, and only then.' };
      }
      const commands = { next: 'next_barter_set', previous: 'previous_barter_set', accept: 'accept_barter' } as const;
      return send(commands[step], { ...args, barterToken });
    },
  }),

  defineTool({
    name: 'capture_screen',
    title: 'See the game screen',
    description: 'Return a screenshot of the running game as an image. Use it to look at what the game shows, for example the customer through the magnifying glass (magnifier_action) or anything a reply does not describe.',
    inputSchema: {},
    annotations: readOnly,
    returnsImage: true,
    plan: () => send('capture_screen'),
  }),

  defineTool({
    name: 'magnifier_action',
    title: 'Look at the customer through the magnifying glass',
    description: 'Enter the magnifying glass view of the current customer when canMagnify is true in get_live_shop, toggle its zoom, or exit. Use capture_screen to see the view. Only call this tool when the user requests gameplay.',
    inputSchema: { shopSession: token, action: z.enum(['enter', 'zoom', 'exit']) },
    annotations: action,
    plan: ({ action: step, shopSession }) => send(`magnifier_${step}`, { shopSession }),
  }),

  defineTool({
    name: 'use_item',
    title: 'Use an owned item on its own',
    description: 'Use an item by itself, as clicking it in the game does, for example checking a water test strip. Containers do not need opening: list_live_inventory already lists their contents. Pass inventorySnapshot and itemId from list_live_inventory. Testing tools open a panel reported as testerOpen and testerText in get_live_shop. On success the reply\'s inventory field lists the inventory again with the new IDs. Only call this tool when the user requests gameplay.',
    inputSchema: { shopSession: token, inventorySnapshot: token, itemId: rowId },
    annotations: destructive,
    refreshesInventory: true,
    plan: args => send('use_item', args),
  }),

  defineTool({
    name: 'tester_action',
    title: 'Confront, relabel, or close an open testing panel',
    description: 'After using a water scanner, chemical scanner, water test strip, or plant analyser on an item, get_live_shop reports testerOpen and the panel text in testerText (tested result versus label, contaminants). Confront the customer with the result when canTesterConfront is true, relabel your own item to match the result when canTesterMatch is true, or close the panel. Only call this tool when the user requests gameplay.',
    inputSchema: { shopSession: token, action: z.enum(['confront', 'match', 'close']) },
    annotations: action,
    plan: ({ action: step, shopSession }) => send(`tester_${step}`, { shopSession }),
  }),

  defineTool({
    name: 'label_item',
    title: 'Relabel or rename an owned item',
    description: 'Pass inventorySnapshot and itemId from list_live_inventory. With a Labeler in your inventory: list shows the item\'s editable labels, and set changes one (pass the label category and one of its option identifiers). Labels change what the item claims, for example water purity, which affects vending sales and how buyers react if they test it. With a Blue Labeler: rename gives the item a custom name (pass name; an empty name clears it). Only call this tool when the user requests gameplay.',
    inputSchema: {
      shopSession: token,
      inventorySnapshot: token,
      itemId: rowId,
      action: z.enum(['list', 'set', 'rename']),
      category: z.string().trim().min(1).max(80).optional(),
      condition: z.string().trim().min(1).max(80).optional(),
      name: z.string().trim().max(40).optional(),
    },
    annotations: action,
    plan: ({ action: step, category, condition, name, ...args }) => {
      const labels = [category, condition].filter(value => value !== undefined).length;
      if (step === 'rename') {
        if (name === undefined || labels > 0) return { error: 'Pass only a name when renaming.' };
        return send('rename_item', { ...args, newName: name });
      }
      if (name !== undefined) return { error: 'Pass a name only when renaming.' };
      if (labels !== (step === 'set' ? 2 : 0)) return { error: 'Pass both category and condition to set a label, and neither to list them.' };
      return send('label_item', { ...args, labelCategory: category, labelCondition: condition });
    },
  }),

  defineTool({
    name: 'fill_request',
    title: 'Deliver a faction request from the shop PC',
    description: 'Fill a request listed in get_shop_report (requests with canFill true) by its requestId, passing its creditReward as expectedPrice. The game takes the owned items and pays the credit and reputation reward. Refused while a customer is at the counter, so items under negotiation are not handed over. Only call this tool when the user requests gameplay.',
    inputSchema: { shopSession: token, requestId: z.string().trim().min(1).max(160), expectedPrice: price },
    annotations: destructive,
    plan: args => send('fill_request', args),
  }),

  defineTool({
    name: 'set_nightly_service',
    title: 'Switch a nightly service on or off',
    description: 'Choose which optional nightly services (power, insurance, janitorial, debris removal) run when you sleep, as the end-of-day screen\'s checkboxes do. Read nightlyServices in get_shop_report for IDs; mandatory services and ones on cooldown cannot be changed. Sleeping is refused when the selected services cost more than your cash. Only call this tool when the user requests gameplay.',
    inputSchema: { shopSession: token, serviceId: z.string().trim().min(1).max(80), enabled: z.boolean() },
    annotations: action,
    plan: args => send('set_service', args),
  }),

  defineTool({
    name: 'claim_action',
    title: 'Weigh the item on the scale or expose a false claim about it',
    description: 'get_live_shop lists the claims the negotiation tablet shows for the item on the scale in negotiatedItemFeatures (featureId, section, claim, exposed) and what the notebook has discovered about each (discovered, notebook). ' +
      'weigh: click the scale with exactly one item on it (canWeighItem); the real weight is written to the notebook, which can then disprove a weight claim. ' +
      'expose: use the notebook entry, the newspaper, or the scale on a claim (pass negotiatedItemId as itemId, the featureId, and tool). A discovered notebook entry always works on its own claim; the newspaper and scale only work on claims they can disprove, and a wrong choice changes nothing. ' +
      'Read the new negotiated price afterwards, and advance any confrontation dialogue. Only call this tool when the user requests gameplay.',
    inputSchema: {
      shopSession: token,
      action: z.enum(['weigh', 'expose']),
      itemId: z.int().min(1).optional(),
      featureId: rowId.optional(),
      tool: z.enum(['notebook', 'newspaper', 'scale']).optional(),
    },
    annotations: action,
    plan: ({ action: step, itemId, featureId, tool: using, shopSession }) => {
      const extras = [itemId, featureId, using].filter(value => value !== undefined).length;
      if (step === 'weigh') return extras === 0 ? send('weigh_item', { shopSession }) : { error: 'Weighing takes no item, claim, or tool.' };
      if (extras !== 3) return { error: 'To expose a claim, pass itemId, featureId, and tool.' };
      return send('expose_feature', { shopSession, featureItemId: itemId, featureId, exposeTool: using });
    },
  }),

  defineTool({
    name: 'inspection_action',
    title: 'Inspect an item close up or confront the customer',
    description: 'Open the close-up of a cigarette pack, food stamp, injector or other item marked inspectable: a customer\'s offer (customerToken, offerToken, offerId from get_live_shop) or your own item (inventorySnapshot, itemId from list_live_inventory). The reply\'s inspectionCloseUp describes each part against the standard genuine design, and confrontOptions lists the issues the game lets you raise for a customer\'s item. Use confront with an optionId to call out one issue (the game judges it; a wrong call costs reputation), or close. Advance the resulting dialogue with dialogue_action. Only call this tool when the user requests gameplay.',
    inputSchema: {
      shopSession: token,
      action: z.enum(['inspect', 'confront', 'close']),
      customerToken: token.optional(),
      offerToken: token.optional(),
      offerId: rowId.optional(),
      inventorySnapshot: token.optional(),
      itemId: rowId.optional(),
      optionId: z.int().min(1).max(5).optional(),
    },
    annotations: destructive,
    plan: ({ action: step, optionId, ...args }) => {
      const offer = args.customerToken !== undefined && args.offerToken !== undefined && args.offerId !== undefined;
      const owned = args.inventorySnapshot !== undefined && args.itemId !== undefined;
      const target = [args.customerToken, args.offerToken, args.offerId, args.inventorySnapshot, args.itemId].some(value => value !== undefined);
      if (step === 'inspect') {
        if (offer === owned) return { error: 'To inspect, pass either customerToken, offerToken and offerId, or inventorySnapshot and itemId.' };
        if (optionId !== undefined) return { error: 'Pass an optionId only when confronting.' };
        return send('inspect_item', args);
      }
      if (target) return { error: 'Pass the item only when inspecting.' };
      if (step === 'confront') {
        if (optionId === undefined) return { error: 'Pass the optionId of the issue to raise.' };
        return send('confront_item', { shopSession: args.shopSession, choiceId: optionId });
      }
      if (optionId !== undefined) return { error: 'Pass an optionId only when confronting.' };
      return send('close_inspection', { shopSession: args.shopSession });
    },
  }),

  defineTool({
    name: 'appraise_item',
    title: 'Quote a value for an appraisal customer',
    description: 'For a customer whose customerIntent is APPRAISAL_SERVICE, quote the value of the item they brought (customerToken, offerToken, offerId from get_live_shop). The game pays a fee that grows with accuracy; a quote far from the true value is refused and costs the customer\'s patience. Advance the dialogue afterwards. Only call this tool when the user requests gameplay.',
    inputSchema: { shopSession: token, customerToken: token, offerToken: token, offerId: rowId, estimate: z.int().min(1).max(10_000_000) },
    annotations: action,
    plan: args => send('appraise_item', args),
  }),

  defineTool({
    name: 'select_customer_offer',
    title: 'Select a customer’s offered item on the scale',
    description: 'Use the current customerToken, offerToken, and an offerId marked canSelect in get_live_shop. Moves a customer-owned item from their counter to the scale or selects it if already on the scale. Read the resulting negotiation before buying.',
    inputSchema: { shopSession: token, customerToken: token, offerToken: token, offerId: rowId },
    annotations: action,
    plan: args => send('select_customer_offer', args),
  }),

  defineTool({
    name: 'dialogue_action',
    title: 'Advance a line or select a displayed response',
    description: 'Read the current line, speaker, dialogueToken, and dialogueChoices in get_live_shop. Advance one step or select an enabled choice by choiceId. A choice with priceEffect pay or receive moves that many credits: pass its price as expectedPrice. Use the game UI for choices with priceEffect unknown, which includes every choice the bridge prices by name when dialoguePricesVerified is false. A positive expectedPrice is refused when that choice moves no credits. Refresh after every action because the conversation can advance on its own.',
    inputSchema: { shopSession: token, dialogueToken: token, action: z.enum(['advance', 'choose']), choiceId: rowId.optional(), expectedPrice: price.optional() },
    annotations: destructive,
    plan: ({ action: step, choiceId, expectedPrice, ...args }) => {
      if ((step === 'choose') !== (choiceId !== undefined)) {
        return { error: 'Pass a choiceId only when choosing a displayed response.' };
      }
      if (step !== 'choose' && expectedPrice !== undefined) {
        return { error: 'Pass expectedPrice only when choosing a response that shows a price.' };
      }
      return send(`${step}_dialogue`, { ...args, choiceId, expectedPrice });
    },
  }),

  defineTool({
    name: 'pay_rent',
    title: 'Pay the Landlord’s quoted rent',
    description: 'Pay rent through the current Landlord conversation. Read get_live_shop for canPayRentNow, rentAmount, and the current dialogueToken. The amount must still match the game’s quote.',
    inputSchema: { shopSession: token, dialogueToken: token, expectedPrice: price },
    annotations: action,
    plan: args => send('pay_rent', args),
  }),

  defineTool({
    name: 'phone_action',
    title: 'Read contacts, dial, or close the in-game phone',
    description: 'List current contacts and whether they answer, dial an in-game number when canDialPhone is true, or hang up. Read the live dialogue after dialing to select the contact’s responses.',
    inputSchema: { shopSession: token, action: z.enum(['list', 'dial', 'hang_up']), number: z.int().min(1).max(99_999_999).optional() },
    annotations: action,
    plan: ({ action: step, number, shopSession }) => {
      if ((step === 'dial') !== (number !== undefined)) return { error: 'Pass a number only when dialing.' };
      const commands = { list: 'list_phone_contacts', dial: 'dial_phone', hang_up: 'hang_up_phone' } as const;
      return send(commands[step], { shopSession, phoneNumber: number });
    },
  }),

  defineTool({
    name: 'wild_network_action',
    title: 'List, buy, or close upgrades in Wild’s Network',
    description: 'Use the Network once Wild opens it during a visit or phone call. List upgrades to see IDs, prices, and availability. Purchase an available upgrade at the exact listed price. Wild’s favor is used before cash.',
    inputSchema: {
      shopSession: token,
      action: z.enum(['list', 'buy', 'close']),
      upgradeId: z.string().trim().min(1).max(160).optional(),
      expectedPrice: price.optional(),
    },
    annotations: destructive,
    plan: ({ action: step, upgradeId, expectedPrice, shopSession }) => {
      const extras = [upgradeId, expectedPrice].filter(value => value !== undefined).length;
      if (extras !== (step === 'buy' ? 2 : 0)) {
        return { error: 'Pass an upgrade ID and a price only when purchasing a listed upgrade.' };
      }
      const commands = { list: 'list_wild_upgrades', buy: 'buy_wild_upgrade', close: 'close_wild_network' } as const;
      return send(commands[step], { shopSession, upgradeId, expectedPrice });
    },
  }),

  defineTool({
    name: 'buy_property',
    title: 'Buy the shop property outright',
    description: 'Select the Landlord’s displayed buyout response and pay the exact propertyPrice from get_live_shop. This spends most of your credits and ends the run (you can continue playing afterwards), so only buy when the user asks. Wait for canBuyProperty and verify propertyPaid after the action.',
    inputSchema: { shopSession: token, expectedPrice: price },
    annotations: destructive,
    plan: args => send('buy_property', args),
  }),

  defineTool({
    name: 'list_save_slots',
    title: 'List Probably Stolen saves',
    description: 'From the main menu, list saved games, most recent first, with slot number, name, starting scenario, day, credits, last-saved time, and game version. Use a slot number with load_save_slot.',
    inputSchema: {},
    annotations: readOnly,
    plan: () => send('list_saves'),
  }),

  defineTool({
    name: 'load_save_slot',
    title: 'Load a game save slot',
    description: 'Load a saved game from the main menu. Take the slot number from list_save_slots. Then poll get_live_shop until it reports a loaded shop. Only call this tool when the user requests gameplay.',
    inputSchema: { slot: z.int().min(0).max(1_000_000) },
    annotations: action,
    plan: args => send('load_slot', args),
  }),

  defineTool({
    name: 'get_new_game_options',
    title: 'Read the new-game choices',
    description: 'From the main menu, list starting scenarios (with canStart), difficulties (each with canStart; the Custom "House Rules" difficulty is false because the player sets its rules in the game’s own menu), and starting perks with their point costs, extra slots, and incompatibilities. perksAllowed is false until the first run is complete.',
    inputSchema: {},
    annotations: readOnly,
    plan: () => send('new_game_options'),
  }),

  defineTool({
    name: 'start_new_game',
    title: 'Start a new Probably Stolen game',
    description: 'From the main menu, start a new game in a fresh save slot without touching existing saves. Defaults to the apprentice (Generalist) scenario on normal difficulty with no perks. Read get_new_game_options for valid scenario, difficulty, and perk IDs. The custom difficulty cannot be started with this tool: the player sets up a Custom run in the game’s own menu. Perk costs must total at most 3. Then poll get_live_shop until it reports a loaded shop. Only call this tool when the user requests gameplay.',
    inputSchema: {
      scenarioId: z.string().trim().min(1).max(80).default('apprentice'),
      difficultyId: z.string().trim().min(1).max(80).default('normal'),
      skipIntro: z.boolean().default(false),
      endless: z.boolean().default(false),
      perkIds: z.array(z.string().trim().min(1).max(80)).max(20).default([]),
    },
    annotations: action,
    plan: args => {
      if (args.difficultyId.toLowerCase() === 'custom') {
        return { error: customDifficultyMessage };
      }
      return new Set(args.perkIds).size === args.perkIds.length
        ? send('new_game', args)
        : { error: 'List each perk only once.' };
    },
  }),

  defineTool({
    name: 'run_end_action',
    title: 'Keep playing after an ending, or return to the main menu',
    description: 'Only on the ending screen (runEnded in get_live_shop). continue: close the ending screen and keep playing the same run when canContinuePlaying is true, for example after buying the shop. return_to_menu: go to the main menu when canReturnToMenu is true, then wait for get_live_shop to report atMainMenu before loading a save. To leave a game that has not ended, use exit_to_main_menu instead. Only call this tool when the user requests gameplay.',
    inputSchema: { shopSession: token, action: z.enum(['continue', 'return_to_menu']) },
    annotations: action,
    plan: ({ action: step, shopSession }) => send(step === 'continue' ? 'continue_playing' : 'return_to_menu', { shopSession }),
  }),

  defineTool({
    name: 'exit_to_main_menu',
    title: 'Leave the game for the main menu',
    description: 'Leave the loaded game for the main menu, as the pause menu\'s Main Menu button does. Anything since the last save is discarded (the game saves when you sleep). Then poll get_live_shop until atMainMenu is true. Only use when the user asks to leave or switch saves.',
    inputSchema: { shopSession: token },
    annotations: destructive,
    plan: args => send('exit_to_menu', args),
  }),

  defineTool({
    name: 'quit_game',
    title: 'Exit Probably Stolen',
    description: 'Exit the running game, discarding changes since the last save. Only use if the user explicitly requests exiting or restarting. In a shop pass the current shop session; at the main menu (atMainMenu in get_live_shop) leave it out.',
    inputSchema: { shopSession: token.optional() },
    annotations: destructive,
    plan: args => send('quit_game', args),
  }),
];
