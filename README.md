# Probably Stolen MCP

A local companion for [Probably Stolen â€“ Cyberpunk Shopkeeper Sim](https://store.steampowered.com/app/4348910/). It works with MCP clients that launch local servers over standard input and output. Reference tools work while the game is closed. Live tools communicate with an installed mod through the game's `ModData` folder and use the game's own methods.

> This is an unofficial fan project. It is not affiliated with, endorsed by, or supported by Questing Goose Studio. You need your own legitimate copy of Probably Stolen to use the live tools, and the bridge mod is built locally against your installed game.

## Windows quick start

1. Install Git, Node.js 22.18 or newer, and [Codex CLI](https://learn.chatgpt.com/docs/extend/mcp?surface=cli). In Steam, open the game's **Properties → Installed Files → Browse** to find the folder containing `Probably Stolen.exe`. Close the game before installing the bridge.
2. Run these commands in PowerShell. For Claude Desktop or another client, follow the corresponding [client setup](#connect-to-claude-desktop) after installing the bridge.

   ```powershell
   git clone https://github.com/ctsquire/probably-stolen-mcp.git
   cd probably-stolen-mcp
   npm.cmd ci
   $gameDir = (Resolve-Path -LiteralPath (Read-Host 'Folder containing Probably Stolen.exe')).Path
   .\game-bridge\build.ps1 -GameDirectory $gameDir -Install
   $serverPath = (Resolve-Path -LiteralPath 'dist\main.js').Path
   $nodePath = (Get-Command node.exe).Source
   codex mcp add probably-stolen --env "PROBABLY_STOLEN_GAME_DIR=$gameDir" -- $nodePath $serverPath
   ```

3. Launch the game. Under **Mods**, enable **Probably Stolen MCP Bridge**, then restart the game through Steam. This uses the game's [mod activation flow](https://github.com/dragonpan2/probably-stolen-modding#run-the-game-and-activate-the-mod). The bridge was tested with Windows build `0.46D`.
4. Start a new Codex chat and ask it to call `get_live_shop`. At the game's main menu, expect `ok: true`, `bridgeVersion: 21` or higher, and `atMainMenu: true`. After loading a shop, expect the day, credits, and a `shopSession`.

| If you see | What to check |
| --- | --- |
| The client can't start the MCP | Run `node --version` and check that `dist\main.js` exists. If the tool is missing, check `codex mcp list` and start a new chat. |
| The game install is unrecognized | Run `get_install_info` and set `PROBABLY_STOLEN_GAME_DIR` to the folder containing `Probably Stolen.exe`. |
| The bridge did not start or respond | With the game running, check that the mod is enabled under **Mods** and restart after enabling it. If you set `PROBABLY_STOLEN_BRIDGE_DIR`, point it to the bridge's own folder under `ModData`. |
| The bridge version is too old | Close the game, rerun the build with `-Install`, and restart. Update the TypeScript server and bridge together. |
| The game did not confirm an action | Call `get_live_shop` and inspect the result before deciding whether to retry. The server requires that refresh before sending another gameplay command. |

## Tools

| Tool | What it does |
| --- | --- |
| `search_wiki` | Finds items, characters, mechanics, and guides on the [Probably Stolen Wiki](https://probablystolen.wiki.gg/). |
| `get_wiki_page` | Returns item facts, section links, excerpts, and sample table rows. Pass `section` to focus on a heading such as `Obtaining`. |
| `get_install_info` | Checks the configured game folder, finds Steam, and reports where achievement definitions will be read from. |
| `list_achievements` | Reads achievement definitions from Steamâ€™s local cache. Set `includeHidden` to `true` to allow hidden entries. |
| `get_live_shop` | Reads day, credits, customer, available actions, and after-hours status, including departure blockers and search risks. |
| `get_shop_report` | Reads the morning report tablet: upcoming events and their price effects, rent and buyout notices, wealth, attractiveness, perks, and nightly service costs. |
| `call_next_customer` | Calls a customer when the game allows it. Requires the active shop token from `get_live_shop`. |
| `dismiss_current_customer` | Dismisses the customer at the counter. Requires the shop and customer tokens from `get_live_shop`. |
| `report_current_customer` | Uses the counter alarm on the current customer. An optional reason checks for stolen goods or serious contraband first. |
| `shotgun_action` | Equips, fires, or holsters the shop shotgun. Equipping and firing require the current customer token. |
| `list_live_inventory` | Lists owned shop items and containers, or the ground, pockets, and backpack storage at the Dumping Ground or the Commissary. |
| `move_item` | Moves a whole item stack or a specified quantity to a different listed container when a legal slot is available. |
| `use_item_on_item` | Uses an owned item on an inventory item or a current customer offer, including testing a sample with a scanner. |
| `scratch_ticket` | Scratches all panels of an owned Scratcher Ticket at the shop or Dumping Ground and cashes in a win unless told not to. |
| `shop_day_action` | Closes the morning report and opens or closes the shop. Every morning, read `get_shop_report`, then use `close_report`. |
| `end_day` | Sleeps, pays the nightly services, and advances to the next morning. Sleeping overwrites the current save, so this tool is marked destructive. Never sleep in a save opened only for testing or inspection. |
| `fit_gun_mod` | Fits an owned gun mod into the first free compatible slot of a gun, including a customer's gun left for a service order. |
| `deliver_gun_order` | Hands over the gun for a custom gun order once every mandatory stat is met, at the quoted reward. |
| `complete_trade` | Completes the currently negotiated purchase or sale, guarded by customer token and expected price. |
| `trade_all` | Sells everything on the scale that the customer will buy, or buys everything a seller offers, with the negotiation panel's Sell All and Buy All buttons. |
| `select_customer_offer` | Moves a sellerâ€™s offered item to the scale or selects an item already on the scale. |
| `capture_screen` | Returns a screenshot of the running game as an image. |
| `magnifier_action` | Enters, zooms, or leaves the magnifying-glass view of the current customer. |
| `use_item` | Uses an owned item on its own, such as checking a water test strip. |
| `tester_action` | Confronts a customer with, or relabels your item to match, the result in an open testing panel, or closes it. |
| `label_item` | Lists or changes an owned item's labels with the Labeler. |
| `rename_item` | Renames an owned item with the Blue Labeler. |
| `fill_request` | Delivers a faction request from the shop PC. |
| `set_nightly_service` | Switches an optional nightly service on or off before sleeping. |
| `weigh_on_scale` | Weighs the single item on the scale, writing its real weight to the notebook. |
| `expose_claim` | Uses a notebook discovery, the newspaper, or the scale on a claim shown for the item being negotiated. |
| `inspection_action` | Opens the close-up of a cigarette pack, food stamp, injector or other inspectable item, confronts the customer about an issue, or closes it. |
| `appraise_item` | Quotes a value for an appraisal customer's item; the fee grows with accuracy. |
| `bargain` | Offers a discount or markup, demands a discount, blackmails, or threatens an Aug through the Bargain window, reporting the gameâ€™s success and walk-out chances. |
| `accept_wholesale` | Buys a sellerâ€™s whole offer at their wholesale discount. |
| `barter_action` | Shows a bartering customerâ€™s other offers, or accepts the barter once the items they want are on the scale. |
| `buy_information` | Pays an information dealer their quoted price. |
| `dialogue_action` | Advances the current line or selects a displayed response. |
| `pay_rent` | Selects the Landlordâ€™s pay-rent response at the quoted amount. |
| `buy_property` | Selects the Landlordâ€™s buyout response at the quoted price. |
| `phone_action` | Lists in-game contacts, dials a contact, or hangs up. |
| `wild_network_action` | Lists available upgrades, buys at the quoted price, or closes Wildâ€™s Network. |
| `select_outing_backpack` | Selects an owned backpack to equip on departure. |
| `afterhours_action` | Visits the Dumping Ground, the Commissary, or Dr. Jackson. It also searches once at the Dumping Ground or returns to the shop. |
| `commissary_action` | At the Commissary, lists the stock, buys with tokens, redeems food stamps, or cashes in winning lottery tickets. |
| `fish_tank_action` | Inspects, opens, or closes an owned aquaculture system and reports water, power, live stock, and storage slot IDs. |
| `set_game_status` | Shows a short progress message at the top center of the screen. It clears automatically or when passed empty text. |
| `list_save_slots` | Lists saved games from the main menu, most recent first, with slot number, name, day, and credits. |
| `load_save_slot` | Loads a slot from `list_save_slots` from the main menu. |
| `get_new_game_options` | Lists the starting scenarios, difficulties, and starting perks that a new game can use. |
| `start_new_game` | Starts a new game from the main menu in a fresh save slot, choosing a scenario, difficulty, perks, and intro and endless options. |
| `return_to_main_menu` | Returns from the game's ending screen to the main menu. |
| `exit_to_main_menu` | Leaves the loaded game for the main menu like the pause menu does, discarding anything since the last save. |
| `continue_playing` | Keeps playing the same run after an ending that allows it, such as buying the shop. |
| `quit_game` | Exits the loaded game on explicit request. Changes since the last save are discarded. |

Wiki tools need internet access and may describe a different game build. Achievement results describe unlock requirements and contain no player progress.

Achievements come from the schema Steam caches at `<Steam>\appcache\stats\UserGameStatsSchema_4348910.bin`. Steam downloads it the first time you launch the game through Steam. The server finds Steam through the registry and the usual install folders; set `STEAM_DIR` if yours is elsewhere. If the schema is missing, it falls back to a `steam_settings\achievements.json` file in the game folder when one exists.

## Use live controls

The server requires bridge version 22 or newer. It checks the running bridge before each gameplay command and binds the command to that instance to cover restarts between the check and execution. To try an action, load a shop and ask the MCP to call the next customer when the counter is ready.

You can turn off live controls from the game's **Mods** menu. The bridge operates inside the game and uses its own mod data folder for short-lived requests and replies.

`get_live_shop` and selected tool replies can include `actionHints`. Each hint gives a tool name, any required action selector, and a short reason. For example, shop status points to `get_shop_report` when the tablet is open, then the report reply points to `shop_day_action` with `close_report`. Use the latest tokens and IDs and choose the action that fits the request.

Replies leave out fields that are false, zero, empty, or absent: a missing flag means false, a missing number means 0, and a missing list means none. Numbers inside lists, such as a bargain's per-percent `successChance`, are kept. When a game update renames a private member the bridge reads, every reply carries `bridgeWarnings` naming it and what may be wrong as a result (bargain outcomes, ending details, or item tooltips).

To try an item transfer, ask Codex to list your live inventory. Then name an item and where it should go, such as â€œMove one water filter to the front counter.â€ The game picks a legal slot in the destination. The tool returns the number of units it moved. Read the inventory again before each move because item and container IDs belong to the latest inventory snapshot.

## Scavenge after closing

1. Close the shop and check `canVisitDumpingGround` in `get_live_shop`. Pick an item marked `canBeOutingBackpack` with `select_outing_backpack` if you want more carrying space.
2. Call `afterhours_action` with `visit_dumping_ground`. Read the live shop until `outingLocation` is `dumping_ground` and the transition has finished.
3. Check `canSearchDumpingGround`, `searchesLeft`, and the wound chances. Use `search_dumping_ground` for each search. List the inventory and move useful finds from **After-hours / Ground** to a pocket or your backpackâ€™s storage.
4. Use `return_to_shop` and confirm arrival in `get_live_shop`. If you choose to leave items behind, pass the current `groundStacks` count as `leaveGroundCount`.

For other outings, check `canVisitCommissary` or `canVisitDoctor`. The matching blocker fields explain when a route is unavailable. The game decides when each location is discovered and open.

## Inspect a fish tank

List `ras` in the live inventory and use the selected Recirculating Aquaculture System's item ID and snapshot with `fish_tank_action`. The `inspect` action reads tank status. The `open` and `close` actions update the actual window and report its visibility. One inventory snapshot can identify several tanks until another inventory listing or item move replaces it.

To fill a tank, list the inventory and call `use_item_on_item` with a Jug of Water as `itemId` and the tank's **RAS Water Tank** as `targetItemId`. The game pours as much as fits. Inspect the tank afterwards to read the new water volume. The same tool cuts a fish with a blade (the first use kills, the second butchers) and fits Scrap Metal, Metal Ingots, or Common Electronic Parts to the system as upgrades.

## Scratch a ticket

List `scratcher` in the live inventory and call `scratch_ticket` with the ticket's item ID and snapshot. It works at the shop or at the Dumping Ground, so a ticket can be scratched before deciding whether it is worth carrying home. A fresh ticket gets the same luck reroll as opening it by hand. A winning ticket is cashed in straight away unless `redeem` is `false`.

## Fill a custom gun order

When a customer's `customerIntent` is `GUNSMITH`, `get_live_shop` shows the order: `gunOrderRequest`, `gunOrderKind` (`spec`, `best`, or `service`), `gunOrderBaseReward`, and `gunOrderRequirements`, each with its stat, target, the gun's current value, bonus reward, and whether it is met. Inventory rows list each gun's current stats and each mod's slot and stat changes in `details`.

1. For a `spec` or `best` order, pick a gun, fit mods with `fit_gun_mod`, and move the gun to the **Back counter** (the scale). For a `service` order, advance the greeting so the customer's gun appears on the counter, then fit mods to it; the customer pays for the parts.
2. When `canDeliverGunOrder` is true, call `deliver_gun_order` with the current customer token and `gunOrderReward`.
3. Read the live shop again: the customer may stay to buy ammunition, a melee weapon, or munitions within a stated budget.

## Sell or buy several items at once

For a buying customer, `customerWants` lists the item types they buy and `customerRefuses` the types they turn down, as the negotiation panel's Interests and Restrictions rows do. `customerRestrictions` adds rules such as wanting variety or refusing contraband, and `customerAttractedBy` names the item or type that brought them in. To sell, move the items to the **Back counter**. `get_live_shop` reports `sellAllValue`, `customerBudget`, and `canSellAll`; call `trade_all` with `sell` and `sellAllValue`. When a single item is refused, `notBuyingReason` gives the game's reason. To buy a seller's whole offer, read `buyAllValue`, `canBuyAll`, and `buyAllBlockReason`, then call `trade_all` with `buy` and `buyAllValue` as `expectedPrice`. A refused purchase leaves the counters untouched.

## Check items and call out false claims

Inventory rows and customer offers carry the game's hover tooltip in `details`: value, stolen or contraband status, condition, and stats. For the item on the scale, `negotiatedItemFeatures` lists the claims the negotiation tablet shows (`condition`, `market`, `bargain`) and what the notebook has discovered about each. Discover more by weighing with `weigh_on_scale` or using a tool on the item with `use_item_on_item` (for example a flashlight), then use `expose_claim` with the notebook, newspaper, or scale to correct a false claim and lower the price.

Items marked `inspectable` open a close-up with `inspection_action`. `inspectionCloseUp` describes each part against the standard genuine design without saying whether the item is fake. For a customer's item, `confrontOptions` lists the issues you can raise; `confront` calls one out and the game judges it. An appraisal customer (`customerIntent` `APPRAISAL_SERVICE`) pays for a quote with `appraise_item`.

## Test water and chemicals

Use a water scanner, chemical scanner, or plant analyser on an item with `use_item_on_item`, or check a water test strip with `use_item`. `get_live_shop` then reports the open panel in `testerOpen` and its text in `testerText`. `tester_action` confronts the customer with the result, relabels your own item to match it, or closes the panel. With a Labeler, `label_item` changes what an item's label claims; with a Blue Labeler, `rename_item` gives it a custom name.

## Run the shop between customers

`get_shop_report` lists faction requests from the shop PC (`requests`); deliver one with `fill_request`. It also shows the wanted posters, the clientele board, the Exchange trades (leave the required items in the trash can overnight), and the nightly services with their cost. Choose services with `set_nightly_service`; sleeping is refused when they cost more than your cash. Stock the vending machine and water fountain with `move_item`: they sell overnight. At Dr. Jackson's, trade over the counters with the usual customer tools.

`capture_screen` returns what the game shows as an image, for example the customer through the magnifying glass after `magnifier_action` `enter`.

## Bargain

When `bargainAvailable` is true, `bargainOptions` lists the bargains the game offers this customer, each with its `percents` and, for each percent, the gameâ€™s `successChance` and `leaveChance`. A discount (when selling) or a buying markup (when buying) is always accepted and improves reputation gain. A markup or a buying discount can be refused or make the customer walk out. Blackmail works only on wanted customers and threaten only on Augs; both cost reputation when used on anyone else. Each bargain can be tried once per customer. Call `bargain`, read `bargainOutcome`, advance the reply with `dialogue_action`, then trade at the new negotiated price. `bargainBlockReason` explains when bargaining is unavailable, for example before the game introduces it.

## Wholesale, barter, and information dealers

A seller offering a wholesale deal sets `wholesaleAvailable`, `wholesalePrice`, and `wholesaleDiscount`; accept it with `accept_wholesale`. A bartering customer sets `barterActive`: `barterText` and `barterItems` describe the offer and `barterWants` lists explicit requirements when available. `barterItemPlacedResponse` gives the customer's assessment of what is on the Back counter. Use `barter_action` with `next` or `previous` to see their other offers, move the wanted items to the **Back counter**, and `accept` once `canAcceptBarter` is true. An information dealer sets `infoDealerActive` and `infoPrice`; pay with `buy_information` and advance the dialogue to hear it.

## Shop at the Commissary

At the Commissary, `commissaryTokens` shows your redeemed food-stamp tokens. `commissary_action` lists the stock, redeems the food stamps you own, buys an item at its listed token price, or cashes in winning lottery tickets for credits. Purchases land on **After-hours / Ground**: move them into a pocket or your backpack before returning to the shop.

## Use the alarm or shotgun

Check `canReportCustomer` in `get_live_shop` before using the alarm. Omit the reason to let the game evaluate the report. Pass `stolen_goods` to require `offerStolenItem` or `contraband` to require `offerSeriousContrabandItem` on the counter. The game handles the customer's response, the reward, and any false-report fine.

For a suspected Aug, equip the unlocked shotgun with `shotgun_action` and the current customer token. Wait until `canFireShotgun` is true, then use the same token to fire. The game resolves the shot and its consequences. Use `holster` to put the shotgun away.

## Handle visitors and rent day

Read `dialogueChannel`, `dialogueLine`, and `dialogueChoices` in `get_live_shop`. Use `dialogue_action` with the current `dialogueToken` to advance a counter or phone line or choose a displayed response. If a seller has several items, use the current offer token and item ID to select one on the scale, then read its negotiated price before buying.

`rentAmount`, `daysUntilRent`, and mortgage status come from the loaded save. On a rent visit, advance the Landlordâ€™s dialogue until `canPayRentNow` or `canBuyProperty` is true. Send the exact amount shown in `get_live_shop`. For a Loan Shark visit, use the responses the game displays. A buyout is complete when the game sets `propertyPaid`.

Use `phone_action` to list answering contacts and dial a number. After calling Joe Wildâ€™s assistant on `8376`, choose the response for browsing services. Once the Network is open, `wild_network_action` returns its upgrade list and prices. Purchases spend Wildâ€™s favor first and pay any remainder in credits.

## End a run

When a run ends, `get_live_shop` sets `runEnded` with the gameâ€™s `endingId`, `endingReason`, and `endingDescription`, and refuses other actions. Buying the shop outright (`buyout` or `buyout_mortgage`) is the winning ending and sets `canContinuePlaying`: use `continue_playing` to keep going or `return_to_main_menu` to finish. Other endings, such as `rent`, `arrest`, or `repo`, only return to the menu.

## Connect to Claude Desktop

Run `npm.cmd ci` from the cloned repository, then add the server to `claude_desktop_config.json` (**Settings â†’ Developer â†’ Edit Config** in Claude Desktop) and restart Claude. Use your own paths; backslashes must be doubled in JSON.

```json
{
  "mcpServers": {
    "probably-stolen": {
      "command": "node",
      "args": ["C:\\path\\to\\probably-stolen-mcp\\dist\\main.js"],
      "env": { "PROBABLY_STOLEN_GAME_DIR": "C:\\path\\to\\Probably Stolen" }
    }
  }
}
```

## Use another client or move the server

On a fresh copy, install Node.js 22.18 or newer and run `npm ci` from the project folder. Configure your client to launch `node` with the absolute path to `dist/main.js` as its sole argument. Set `PROBABLY_STOLEN_GAME_DIR` in the server environment to the folder containing `Probably Stolen.exe`. Leave it unset if you only need the wiki and achievements. Set `STEAM_DIR` if Steam is not in its usual folder.

The server finds the bridge's request folder under `%USERPROFILE%\AppData\LocalLow\Questing Goose Studio\Probably Stolen\ModData`. Set `PROBABLY_STOLEN_BRIDGE_DIR` to use a different folder, for example when the game runs under Proton.

## Develop

The server is written in TypeScript (`src/`) with strict compiler settings, linted with ESLint and typescript-eslint, and tested with the Node.js test runner. GitHub Actions runs every check on each push.

CI does not compile the C# bridge (`game-bridge/`): it builds against the game's own assemblies, which cannot be redistributed. Build it locally with `build.ps1` and test bridge changes in the running game, for example with the live trade smoke test below. The unit tests do check that every command the server sends appears in the bridge source.

| Command | What it does |
| --- | --- |
| `npm run build` | Compiles `src` into `dist`. |
| `npm run typecheck` | Type-checks the sources and tests. |
| `npm run lint` | Lints with the strict type-checked rule set. |
| `npm test` | Runs the unit tests and an in-memory MCP session against a fake game bridge. Probably Stolen does not need to be running. |
| `npm run check` | Runs the type check, lint, and tests together. |

| Module | Responsibility |
| --- | --- |
| `src/main.ts` | Entry point: wires real dependencies and serves over stdio. |
| `src/server.ts` | Registers every MCP tool. |
| `src/game-tools.ts` | Live tool schemas and their mapping to bridge commands. |
| `src/bridge-client.ts` | File-based request queue shared with the game mod. |
| `src/wiki.ts` | Wiki search and page parsing. |
| `src/install.ts` | Local install and achievement lookups. |

Build the game mod on Windows from your installed game assemblies. Run the following from the repository root with `$gameDir` set as above. The DLL goes to `game-bridge\bin`, which git ignores. `-Install` also copies it and `manifest.xml` into the gameâ€™s `Mods` folder, and refuses while the game is running.

```powershell
.\game-bridge\build.ps1 -GameDirectory $gameDir -Install
```

Change dependencies in `package.json`, then run **Update lockfile** from the repository's Actions tab to refresh `package-lock.json`.

### Run the live trade smoke test

With the current bridge installed and the Windows game at its main menu, run this from the repository root:

```powershell
npm.cmd run build
node test/live-trade.ts
```

The script launches the compiled MCP over stdio and starts a fresh Generalist run. It looks for an affordable item over the first five days and saves only to its new slot if it needs to advance the day. It checks the exact change in credits and owned inventory, and confirms that both a stale quote and a departed customer's token are refused. It returns to the main menu on success. If the script stops early, return to the main menu before trying again.

## License

MIT. See [LICENSE](LICENSE). The license covers this project's own code only. Probably Stolen, its name, code, and assets belong to Questing Goose Studio and their respective owners. This project ships no game files, game assemblies, or decompiled game code, and contributions must not add any.
