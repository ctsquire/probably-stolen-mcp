# Playing through the tools

How each part of the game maps onto the tools and the fields `get_live_shop` reports. See [tools.md](tools.md) for the full tool list.

## Scavenge after closing

1. Close the shop and check `canVisitDumpingGround` in `get_live_shop`. Pick an item marked `canBeOutingBackpack` with `select_outing_backpack` if you want more carrying space.
2. Call `afterhours_action` with `visit_dumping_ground`. Read the live shop until `outingLocation` is `dumping_ground` and the transition has finished.
3. Check `canSearchDumpingGround`, `searchesLeft`, and the wound chances. Use `search_dumping_ground` for each search. List the inventory and move useful finds from **After-hours / Ground** to a pocket or your backpack’s storage.
4. Use `return_to_shop` and confirm arrival in `get_live_shop`. If you choose to leave items behind, pass the current `groundStacks` count as `leaveGroundCount`. A hidden stash you have found stays there and is not counted.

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
- `items`: the customer pays in goods instead of credits. `gunOrderReward` is then 0, which does not mean the order is worthless. `gunOrderCreditValue` is what it would have paid in credits, and `gunOrderRewardAllowance` (115% of that) is how many credits' worth of the customer's goods you may take. The goods are laid out on the counter and listed in `customerOffers`, each with its `rewardValue`.

`gunOrderReward`, `gunOrderCreditValue` and `gunOrderRewardAllowance` are only filled once the order is accepted and a gun is ready to hand over.

A faction order names its faction in `gunOrderFaction`. `gunOrderFactionDeal` is true when the faction discount has been accepted, and the credit amounts are then already discounted.

1. For a `spec` or `best` order, pick a gun, fit mods with `fit_gun_mod`, and move the gun to the **Back counter** (the scale). For a `service` order, advance the greeting so the customer's gun appears on the counter, then fit mods to it; the customer pays for the parts.
2. When `canDeliverGunOrder` is true, call `deliver_gun_order` with the current customer token, `gunOrderReward` (0 for an order paid in goods) and `gunOrderTradeToken` as `tradeToken`. The gun is gone afterwards: the token stops matching if the gun on the scale, its mods or the reward changes, so a different gun is never handed over by mistake.
3. For an order paid in goods, `gunRewardPickOpen` is now true and `gunRewardLeft` says how many credits' worth you may still take. Call `take_gun_reward` with the `offerIds` you want and the sum of their `rewardValue` as `expectedPrice`. You can take goods in several calls. Anything not taken is lost when you dismiss the customer. The goods cannot be selected with `select_customer_offer`, before or after delivery. Offer IDs are renumbered after each take, so read the live shop between calls.
4. Read the live shop again: the customer may stay to buy ammunition, a melee weapon, or munitions within a stated budget.

## Sell or buy several items at once

For a buying customer, `customerWants` lists the item types they buy and `customerRefuses` the types they turn down, as the negotiation panel's Interests and Restrictions rows do. `customerRestrictions` adds rules such as wanting variety or refusing contraband, and `customerAttractedBy` names the item or type that brought them in. To sell, move the items to the **Back counter**. `get_live_shop` reports `sellAllValue`, `customerBudget`, and `canSellAll`; call `complete_trade` with `sell_all`, `sellAllValue` as `expectedPrice`, and `sellAllTradeToken` as `tradeToken`. When a single item is refused, `notBuyingReason` gives the game's reason. To buy a seller's whole offer, read `buyAllValue`, `canBuyAll`, and `buyAllBlockReason`, then call `complete_trade` with `buy_all` with `buyAllValue` as `expectedPrice` and `buyAllTradeToken` as `tradeToken`. If a partial move is reported, read the new counter state before retrying.

## Check items and call out false claims

Inventory rows and customer offers carry the game's hover tooltip in `details`: value, stolen or contraband status, condition, and stats. For the item on the scale, `negotiatedItemFeatures` lists the claims the negotiation tablet shows (`condition`, `market`, `bargain`) and what the notebook has discovered about each. Discover more by weighing with `claim_action` `weigh` or using a tool on the item with `use_item_on_item` (for example a flashlight), then use `claim_action` `expose` with the notebook, newspaper, or scale to correct a false claim and lower the price.

Items marked `inspectable` open a close-up with `inspection_action`. `inspectionCloseUp` describes each part against the standard genuine design without saying whether the item is fake. For a customer's item, `confrontOptions` lists the issues you can raise; `confront` calls one out and the game judges it. An appraisal customer (`customerIntent` `APPRAISAL_SERVICE`) pays for a quote with `appraise_item`.

## Fill a water container

At the shop, search `list_live_inventory` for `faucet`. With bridge 35 or newer, it appears once you unlock a Gutterflow or Rustwater tap. The separate water fountain sells stock overnight.

Find an empty or partly filled bottle or jug in the same `inventorySnapshot`. Call `use_item_on_item` with the container's `itemId` and the faucet's **item ID** as `targetItemId`. The game mixes the selected supply with any liquid already inside. Check the container's `details` in the refreshed inventory.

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

Read `dialogueChannel`, `dialogueLine`, and `dialogueChoices` in `get_live_shop`. Use `dialogue_action` with the current `dialogueToken` to advance a counter or phone line or choose a displayed response. A choice that moves credits has `price` and `priceEffect` (`pay` or `receive`); pass that `price` as `expectedPrice`. The price covers the whole branch, including a charge on a later line's start or end action. Refusing the rent does not move credits and has no price. Accepting the mortgage quotes the down payment, a weekly installment quotes the current payment, and paying the mortgage off early (game 1.0.1) quotes `mortgagePayoffAmount`, every remaining week at once. Select choices with `priceEffect: unknown` in the game after checking the dialogue. When `dialoguePricesVerified` is false (the game was updated since the bridge's price table was checked), every priced story choice reports `unknown`; rent and the buyout still quote. A positive `expectedPrice` is refused when the choice currently moves no credits. A nuclear-waste offer quotes 100 credits for each item the front counter can hold. If a seller has several items, use the current offer token and item ID to select one on the scale, then read its negotiated price and `negotiatedTradeToken` before buying. Pass the token as `tradeToken`.

`rentAmount`, `daysUntilRent`, and mortgage status come from the loaded save. On a rent visit, advance the Landlord’s dialogue until `canPayRentNow` or `canBuyProperty` is true. Send the exact amount shown in `get_live_shop`. For a Loan Shark visit, use the responses the game displays. A buyout is complete when the game sets `propertyPaid`.

Use `phone_action` to list answering contacts and dial a number. After calling Joe Wild’s assistant on `8376`, choose the response for browsing services. Once the Network is open, `wild_network_action` returns its upgrade list and prices. Purchases spend Wild’s favor first and pay any remainder in credits.

## Start a new game

Only start a new game when the player asks for gameplay. Call `get_new_game_options` first. It lists the starting scenarios (each with `canStart`), the difficulties, and the starting perks with their point costs, extra slots and incompatibilities. Use those IDs in `start_new_game`. Perks cost points and the total must be 3 or fewer. `perksAllowed` is false until the player has finished a first run, so start without perks until it is true. Then poll `get_live_shop` until a shop loads. A new game uses a fresh save slot and leaves existing saves alone.

**Scenarios.** Read the name and `canStart` for each in `get_new_game_options`, and do not start one that cannot start yet. On game 1.0.1 the startable scenarios are `apprentice` (Apprentice, the recommended start), `water_merchant`, `fence`, `junker`, `rock_bottom`, `hydroponic_farmer`, `gunsmith`, `chemist`, `rat_wrangler` and `aquafarmer`; `organ_trader` and `street_food_vendor` are marked Work In Progress and cannot start. Some starts, such as `fence` and `gunsmith`, skip the intro (`skipsIntro`). The Junker start (`junker`) opens with a Small Ruined Machine, a Screwdriver, a Plasma Cutter, a Wire Cutter, a Scav Scanner and a small backpack; see [Strip ruined machines](#strip-ruined-machines).

**Difficulty.** Use `normal` (Mark Up) unless the player picks another. Each difficulty has `canStart`. The Custom difficulty ("House Rules", id `custom`) has rules the player sets on the game's own settings screen, so its `canStart` is false and `start_new_game` refuses it. Ask the player to set up a Custom run in the game's menu themselves.

**Perks that change day-to-day play.** Take each perk's cost, extra slots and incompatibilities from `get_new_game_options`, and read the active perks in `get_shop_report`. The descriptions below follow the game's own perk text. The finer Night Eating rules (how the item is picked, how the chance rises and falls, what is never eaten) come from the game's code and have not all been seen in play.

- **Night Eating** (`night_eating`, gives a point back). Some nights you eat one unit of an owned item that has calories, including food you meant to sell, in the shop or in a hidden stash. The game picks at random, weighted by how many units each item has, and it can eat the last unit of a stack. It never eats items marked important (`important` in `list_live_inventory`), animals, items locked inside a container, or ZeroChew. The player cannot mark items important. While the perk is active, `list_live_inventory` sets `nightEatingTarget` on every item it could eat, and `get_live_shop` reports `nightEatingChance`, the percent chance tonight; it starts at 0, rises each night and drops by the calories of whatever is eaten. Taking a ZeroChew Tab lowers it. Before sleeping, sell food you want to keep or accept the risk, and expect the Nightly Report to name anything eaten.
- **Supplier Connection** (`supplier_connection`). Every supplier from Joe Wild starts unlocked, with no free samples, and every order arrives a day sooner. A next-day order only arrives the same day if it is placed before you open the shutter. Read what is available instead of waiting for an introduction.
- **Specialist** (`specialist`, 3 extra perk slots, incompatible with Working Pipes). Starts with an Out of Stock Neon Sign. In Wild's Network the first upgrade from another profession costs 200% of its price and the rest of that profession's upgrades cost the normal price; the next profession's first upgrade costs 300%, then 400%, and so on. Joining the Appraiser Board costs 300% of the fee, except for the Apprentice and Rock Bottom. Check prices with `wild_network_action` before buying.
- **Sawyer's Crew** (`sawyer_crew`). The Underground Exchange is open from the start, Janitorial Service is free unless the store is vandalised, and vandalism clean-up costs much less. Read the Exchange offers in `get_shop_report` from day one.
- **Secret Stash** (`secret_stash`). Starts with a Mini Smuggler's Bay.

## Strip ruined machines

Game 1.0.1 adds ruined machines, the Recycler, the Deconstructor and the Ammo Reloading Press. Their grids are ordinary containers, so the existing tools do most of the work:

1. **Open the machine first.** A ruined machine only creates its parts the first time its window opens. Call `machine_action` with `open`, then `list_live_inventory`: its external, internal and cache grids now hold the parts, each with `machinePart` saying what holds it in place, and `details` with the game's hint ("Remove with a Plasma Cutter", "Double-click to pry it off").
2. **Work on parts.** Use a tool on a part with `use_item_on_item`: the Screwdriver on screws, the Wire Cutter on wires, the Plasma Cutter on structural panels. Use a part by itself with `use_item`, which is how the game's double-click pries off an access panel and opens the internal section. Salvage lands in the shop inventory. The game warns that cutting a live (`powered`) wire sets off its anti-tamper unless that cut is what kills the power, so cut unpowered wires or the wire feeding the power first, and read `machinePart` before each cut.
3. **Take the loot.** Move loose items such as Electronic Parts or an Energy Cell out of the machine with `move_item`. Stuck modules need a Module Extractor.
4. **Dismantle what is left.** `machine_action` with `inspect` says whether a section is still sealed, what the contents are worth and what dismantling yields. `dismantle_machine` destroys the machine for that salvage. It refuses when a section is still sealed or the contents are worth 50 credits or more, unless you pass `acceptLoss`.

The Recycler, the Deconstructor and the Ammo Reloading Press work overnight. `list_live_inventory` names each of their grids, for example `Ammo Reloading Press [projectiles]` or `Recycler [input]`. The press needs a projectile, a casing of the same caliber, a Primer and Gunpowder, and also cleans used casings put in `[used casings to clean]`. Load the grids with `move_item`, empty their output grids the same way, and read their capacity, yield, progress and power with `machine_action` `inspect`. The Retired Junker customer sells the Recycler and the Deconstructor.

Gun Parts used on a worn gun with `use_item_on_item` may refurbish it (each try raises the chance). Precision Tools used on a gun take it apart without losing material.

## End a run

When a run ends, `get_live_shop` sets `runEnded` with the game’s `endingId`, `endingReason`, and `endingDescription`, and refuses other actions. Buying the shop outright (`buyout` or `buyout_mortgage`) is the winning ending and sets `canContinuePlaying`: use `run_end_action` with `continue` to keep going or `return_to_menu` to finish. Other endings, such as `rent`, `arrest`, or `repo`, only return to the menu.
