# Tools and live controls

Every tool the server offers, and how the live game controls behave. MCP clients read the same descriptions from the tools themselves; this page is for reading them all at once.

## Tools

| Tool | What it does |
| --- | --- |
| `search_wiki` | Finds items, characters, mechanics, and guides on the [Probably Stolen Wiki](https://probablystolen.wiki.gg/). |
| `get_wiki_page` | Returns item facts, section links, excerpts, and sample table rows. Pass `section` to focus on a heading such as `Obtaining`. |
| `get_install_info` | Finds the game folder (from `PROBABLY_STOLEN_GAME_DIR` or Steam's libraries) and Steam, and reports where achievement definitions will be read from. |
| `list_achievements` | Reads achievement definitions from Steam’s local cache. Set `includeHidden` to `true` to allow hidden entries. |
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
| `select_customer_offer` | Moves a seller’s offered item to the scale or selects an item already on the scale. |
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
| `bargain` | Offers a discount or markup, demands a discount, blackmails, or threatens an Aug through the Bargain window, reporting the game’s success and walk-out chances. |
| `accept_wholesale` | Buys a seller’s whole offer at their wholesale discount. |
| `barter_action` | Shows a bartering customer’s other offers, or accepts the barter once the items they want are on the scale. |
| `buy_information` | Pays an information dealer their quoted price. |
| `dialogue_action` | Advances the current line or selects a displayed response. |
| `pay_rent` | Selects the Landlord’s pay-rent response at the quoted amount. |
| `buy_property` | Selects the Landlord’s buyout response at the quoted price. |
| `phone_action` | Lists in-game contacts, dials a contact, or hangs up. |
| `wild_network_action` | Lists available upgrades, buys at the quoted price, or closes Wild’s Network. |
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

You can turn off live controls from the game's **Mods** menu. The bridge operates inside the game and uses its own mod data folder for short-lived requests and replies: `%USERPROFILE%\AppData\LocalLow\Questing Goose Studio\Probably Stolen\ModData\probably_stolen_mcp_bridge`. Set `PROBABLY_STOLEN_BRIDGE_DIR` to use a different folder, for example when the game runs under Proton.

If the game did not confirm an action, call `get_live_shop` and inspect the result before deciding whether to retry. The server requires that refresh before sending another gameplay command.

`get_live_shop` and selected tool replies can include `actionHints`. Each hint gives a tool name, any required action selector, and a short reason. For example, shop status points to `get_shop_report` when the tablet is open, then the report reply points to `shop_day_action` with `close_report`. Use the latest tokens and IDs and choose the action that fits the request.

Replies leave out fields that are false, zero, empty, or absent: a missing flag means false, a missing number means 0, and a missing list means none. Numbers inside lists, such as a bargain's per-percent `successChance`, are kept. When a game update renames a private member the bridge reads, every reply carries `bridgeWarnings` naming it and what may be wrong as a result (bargain outcomes, ending details, or item tooltips).

To try an item transfer, ask Claude to list your live inventory. Then name an item and where it should go, such as “Move one water filter to the front counter.” The game picks a legal slot in the destination. The tool returns the number of units it moved. Read the inventory again before each move because item and container IDs belong to the latest inventory snapshot.
