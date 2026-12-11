# Playing through the tools

How each part of the game maps onto the tools and the fields `get_live_shop` reports. See [tools.md](tools.md) for the full tool list.

## Start a new game

Read `get_new_game_options` first. Each difficulty has `canStart`. The Custom (House Rules) difficulty is not startable from the tools, because the player sets its rules on the game’s own settings screen and a Custom run may earn no achievements. If the player wants one, ask them to set it up in the game’s menu. The Junker start appears in the scenario list like the others.

## Scavenge after closing

1. Close the shop and check `canVisitDumpingGround` in `get_live_shop`. Pick an item marked `canBeOutingBackpack` with `select_outing_backpack` if you want more carrying space.
2. Call `afterhours_action` with `visit_dumping_ground`. Read the live shop until `outingLocation` is `dumping_ground` and the transition has finished.
3. Check `canSearchDumpingGround`, `searchesLeft`, and the wound chances. Use `search_dumping_ground` for each search. List the inventory and move useful finds from **After-hours / Ground** to a pocket or your backpack’s storage.
4. Use `return_to_shop` and confirm arrival in `get_live_shop`. If you choose to leave items behind, pass the current `groundStacks` count as `leaveGroundCount`.

For other outings, check `canVisitCommissary` or `canVisitDoctor`. The matching blocker fields explain when a route is unavailable. The game decides when each location is discovered and open.

## Inspect a fish tank

List `ras` in the live inventory and use the selected Recirculating Aquaculture System's item ID and snapshot with `fish_tank_action`. The `inspect` action reads tank status. The `open` and `close` actions update the actual window and report its visibility. One inventory snapshot can identify several tanks until another inventory listing or item move replaces it.

To fill a tank, list the inventory and call `use_item_on_item` with a Jug of Water as `itemId` and the tank's **RAS Water Tank** as `targetItemId`. The game pours as much as fits. Inspect the tank afterwards to read the new water volume. The same tool cuts a fish with a blade (the first use kills, the second butchers) and fits Scrap Metal, Metal Ingots, or Common Electronic Parts to the system as upgrades.

## Scratch a ticket

List `scratcher` in the live inventory and call `scratch_ticket` with the ticket's item ID and snapshot. It works at the shop or at the Dumping Ground, so a ticket can be scratched before deciding whether it is worth carrying home. A fresh ticket gets the same luck reroll as opening it by hand. A winning ticket is cashed in straight away unless `redeem` is `false`.

## Fill a custom gun order

When a customer's `customerIntent` is `GUNSMITH`, `get_live_shop` shows the order: `gunOrderRequest`, `gunOrderKind` (`spec`, `best`, or `service`), `gunOrderBaseReward`, and `gunOrderRequirements`, each with its stat, target, the gun's current value, bonus reward, and whether it is met. Inventory rows list each gun's current stats and each mod's slot and stat changes in `details`.

Since game 1.0.1 an order can pay in two ways, shown in `gunOrderRewardKind`:

- `credits`: the customer pays `gunOrderReward` credits when the gun is handed over.
- `items`: the customer pays in goods instead of credits. `gunOrderReward` is then 0, which does not mean the order is worthless: `gunOrderCreditValue` is what the order would have paid in credits, as a guide to what the goods are worth. Nothing is paid in credits. The bridge does not yet name the goods; check the order on the game screen.

`gunOrderReward` and `gunOrderCreditValue` are only filled once the order is accepted and a gun is ready to hand over.

Some orders come from a faction. `gunOrderCustomerFaction` is the customer's faction (empty if they have none), and `gunOrderFactionDeal` is true when the faction discount has been accepted. With the discount accepted, `gunOrderBaseReward` and `gunOrderReward` are already the discounted amounts.

1. For a `spec` or `best` order, pick a gun, fit mods with `fit_gun_mod`, and move the gun to the **Back counter** (the scale). For a `service` order, advance the greeting so the customer's gun appears on the counter, then fit mods to it; the customer pays for the parts.
2. When `canDeliverGunOrder` is true, call `deliver_gun_order` with the current customer token and `gunOrderReward` (0 for an order paid in goods).
3. Read the live shop again: the customer may stay to buy ammunition, a melee weapon, or munitions within a stated budget.

## Sell or buy several items at once

For a buying customer, `customerWants` lists the item types they buy and `customerRefuses` the types they turn down, as the negotiation panel's Interests and Restrictions rows do. `customerRestrictions` adds rules such as wanting variety or refusing contraband, and `customerAttractedBy` names the item or type that brought them in. To sell, move the items to the **Back counter**. `get_live_shop` reports `sellAllValue`, `customerBudget`, and `canSellAll`; call `complete_trade` with `sell_all`, `sellAllValue` as `expectedPrice`, and `sellAllTradeToken` as `tradeToken`. When a single item is refused, `notBuyingReason` gives the game's reason. To buy a seller's whole offer, read `buyAllValue`, `canBuyAll`, and `buyAllBlockReason`, then call `complete_trade` with `buy_all` with `buyAllValue` as `expectedPrice` and `buyAllTradeToken` as `tradeToken`. If a partial move is reported, read the new counter state before retrying.

## Check items and call out false claims

Inventory rows and customer offers carry the game's hover tooltip in `details`: value, stolen or contraband status, condition, and stats. For the item on the scale, `negotiatedItemFeatures` lists the claims the negotiation tablet shows (`condition`, `market`, `bargain`) and what the notebook has discovered about each. Discover more by weighing with `claim_action` `weigh` or using a tool on the item with `use_item_on_item` (for example a flashlight), then use `claim_action` `expose` with the notebook, newspaper, or scale to correct a false claim and lower the price.

Items marked `inspectable` open a close-up with `inspection_action`. `inspectionCloseUp` describes each part against the standard genuine design without saying whether the item is fake. For a customer's item, `confrontOptions` lists the issues you can raise; `confront` calls one out and the game judges it. An appraisal customer (`customerIntent` `APPRAISAL_SERVICE`) pays for a quote with `appraise_item`.

## Test water and chemicals

Use a water scanner, chemical scanner, or plant analyser on an item with `use_item_on_item`, or check a water test strip with `use_item`. `get_live_shop` then reports the open panel in `testerOpen` and its text in `testerText`. `tester_action` confronts the customer with the result, relabels your own item to match it, or closes the panel. With a Labeler, `label_item` changes what an item's label claims; with a Blue Labeler, `label_item` `rename` gives it a custom name.

## Run the shop between customers

`get_shop_report` lists faction requests from the shop PC (`requests`); deliver one with `fill_request`, passing its `creditReward` as `expectedPrice` (not while a customer is at the counter). It also shows the wanted posters, the clientele board, the Exchange trades (leave the required items in the trash can overnight), and the nightly services with their cost. Choose services with `set_nightly_service`; sleeping is refused when they cost more than your cash. Stock the vending machine and water fountain with `move_item`: they sell overnight. At Dr. Jackson's, trade over the counters with the usual customer tools.

`capture_screen` returns what the game shows as an image, for example the customer through the magnifying glass after `magnifier_action` `enter`.

## Bargain

When `bargainAvailable` is true, `bargainOptions` lists the bargains the game offers this customer, each with its `percents` and, for each percent, the game’s `successChance` and `leaveChance`. A discount (when selling) or a buying markup (when buying) is always accepted and improves reputation gain. A markup or a buying discount can be refused or make the customer walk out. Blackmail works only on wanted customers and threaten only on Augs; both cost reputation when used on anyone else. Each bargain can be tried once per customer. Call `bargain`, read `bargainOutcome`, advance the reply with `dialogue_action`, then trade at the new negotiated price. `bargainBlockReason` explains when bargaining is unavailable, for example before the game introduces it.

## Wholesale, barter, and information dealers

A seller offering a wholesale deal sets `wholesaleAvailable`, `wholesalePrice`, and `wholesaleDiscount`; accept it with `complete_trade` `wholesale` with `wholesalePrice` and `wholesaleTradeToken`. A bartering customer sets `barterActive`: `barterText` and `barterItems` describe the offer and `barterWants` lists explicit requirements when available. `barterItemPlacedResponse` gives the customer's assessment of what is on the Back counter. Use `barter_action` with `next` or `previous` to see their other offers, move the wanted items to the **Back counter**, and `accept` once `canAcceptBarter` is true, passing the current `barterToken`. An information dealer sets `infoDealerActive` and `infoPrice`; pay with `complete_trade` `information` and advance the dialogue to hear it.

## Shop at the Commissary

At the Commissary, `commissaryTokens` shows your redeemed food-stamp tokens. `commissary_action` lists the stock, redeems the food stamps you own, buys an item at its listed token price, or cashes in winning lottery tickets for credits. Purchases land on **After-hours / Ground**: move them into a pocket or your backpack before returning to the shop.

## Use the alarm or shotgun

Check `canReportCustomer` in `get_live_shop` before using the alarm. Omit the reason to let the game evaluate the report. Pass `stolen_goods` to require `offerStolenItem` or `contraband` to require `offerSeriousContrabandItem` on the counter. The game handles the customer's response, the reward, and any false-report fine.

For a suspected Aug, equip the unlocked shotgun with `shotgun_action` and the current customer token. Wait until `canFireShotgun` is true, then use the same token to fire. The game resolves the shot and its consequences. Use `holster` to put the shotgun away.

## Handle visitors and rent day

Read `dialogueChannel`, `dialogueLine`, and `dialogueChoices` in `get_live_shop`. Use `dialogue_action` with the current `dialogueToken` to advance a counter or phone line or choose a displayed response. A choice that moves credits has `price` and `priceEffect` (`pay` or `receive`); pass that `price` as `expectedPrice`. The price covers the whole branch, including a charge on a later line's start or end action. Refusing the rent does not move credits and has no price. Accepting the mortgage quotes the down payment, and a weekly installment quotes the current payment. Select choices with `priceEffect: unknown` in the game after checking the dialogue. When `dialoguePricesVerified` is false (the game was updated since the bridge's price table was checked), every priced story choice reports `unknown`; rent and the buyout still quote. A positive `expectedPrice` is refused when the choice currently moves no credits. A nuclear-waste offer quotes 100 credits for each item the front counter can hold. If a seller has several items, use the current offer token and item ID to select one on the scale, then read its negotiated price and `negotiatedTradeToken` before buying. Pass the token as `tradeToken`.

`rentAmount`, `daysUntilRent`, and mortgage status come from the loaded save. On a rent visit, advance the Landlord’s dialogue until `canPayRentNow` or `canBuyProperty` is true. Send the exact amount shown in `get_live_shop`. For a Loan Shark visit, use the responses the game displays. A buyout is complete when the game sets `propertyPaid`.

Use `phone_action` to list answering contacts and dial a number. After calling Joe Wild’s assistant on `8376`, choose the response for browsing services. Once the Network is open, `wild_network_action` returns its upgrade list and prices. Purchases spend Wild’s favor first and pay any remainder in credits.

## Start a new game

Only start a new game when the player asks for gameplay. Call `get_new_game_options` first. It lists the starting scenarios (each with `canStart`), the difficulties, and the starting perks with their point costs, extra slots and incompatibilities. Use those IDs in `start_new_game`. Perks cost points and the total must be 3 or fewer. `perksAllowed` is false until the player has finished a first run, so start without perks until it is true. Then poll `get_live_shop` until a shop loads. A new game uses a fresh save slot and leaves existing saves alone.

**Scenarios.** Read the name and `canStart` for each in `get_new_game_options`; do not start one that cannot start yet. The default is `apprentice` (Generalist), the standard start. `fence` is another start. <!-- verify in game: scenario IDs and names, including fence -->  The Junker start (game 1.0.1) is built around ruined machines, the Deconstructor and a Scavenger who sells ruined machines. <!-- verify in game: Junker scenario ID, its one-line description and its starting stock -->

**Difficulty.** Use `normal` unless the player picks another. The Custom difficulty ("House Rules", id `custom`) has rules the player sets on the game's own settings screen, so `start_new_game` refuses it. Ask the player to set up a Custom run in the game's menu themselves. A Custom run counts as the hardest standard difficulty its rules match, or as off the ladder with no achievements when they match none.

**Perks that change day-to-day play.** Take each perk's cost, extra slots and incompatibilities from `get_new_game_options`, and read the active perks in `get_shop_report`. The effects below come from the 1.0.1 API notes; check anything marked in the source against the game's own text.

- **Night Eating.** During the night it eats one unit of any owned item that has calories. That can be stock you meant to sell. The game keeps items tagged important safe, but no tool can mark an item important, so you cannot protect stock. Before sleeping, sell or move food you want to keep, and expect the Nightly Report to show something eaten. <!-- verify in game: what Night Eating's text says it eats, whether it eats the cheapest or a random item, and whether it can eat the last unit of a stack -->
- **Supplier Connection.** Supplier introductions unlock silently at the start, with no unlock message. Read what is available (the Network and `phone_action`) instead of waiting to be told. <!-- verify in game: which suppliers it introduces and whether any cost or condition applies -->
- **Specialist.** Network upgrades for other professions cost more, and two upgrades exist only in Specialist runs and stay hidden otherwise. Check prices with `wild_network_action` before buying. <!-- verify in game: how much dearer other professions' upgrades are, which professions and what the two Specialist-only upgrades do -->
- **Specialist with Sawyer's Crew.** The two perks can now be taken together. That start has the Underground Exchange open, with its directive in the inventory. Read the Exchange offers in `get_shop_report` from day one. <!-- verify in game: the perk point costs of the pair and what Sawyer's Crew gives on its own -->
- **Secret Stash.** The 1.0.1 API notes only name the perk. They say items kept in the Dumping Ground stash are in none of the store's item lists, so `list_live_inventory` may not show stock kept there. Count stock before and after sleeping and do not assume it is gone. <!-- verify in game: what Secret Stash does, whether it is the Dumping Ground stash, how items get in and whether a tool can reach them -->

## End a run

When a run ends, `get_live_shop` sets `runEnded` with the game’s `endingId`, `endingReason`, and `endingDescription`, and refuses other actions. Buying the shop outright (`buyout` or `buyout_mortgage`) is the winning ending and sets `canContinuePlaying`: use `run_end_action` with `continue` to keep going or `return_to_menu` to finish. Other endings, such as `rent`, `arrest`, or `repo`, only return to the menu.
