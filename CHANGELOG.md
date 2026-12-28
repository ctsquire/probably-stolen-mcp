# Changelog

Notable changes to the MCP server and the in-game bridge. The server needs the bridge version shown for each release or newer; `npx -y probably-stolen-mcp@latest install` installs the matching bridge.

## 0.19.0

Bridge 35 is bundled. The server still accepts bridge 34, but filling containers at the faucet needs bridge 35. Workshop users should update the subscribed item, approve the mod again if asked and restart the game.

- Once you unlock a water tap, search `list_live_inventory` for `faucet`. To fill a bottle or jug, call `use_item_on_item` with the container as `itemId` and the faucet as `targetItemId`. The bridge checks that the water level rose and tells you if the container was already full.

The faucet was tested in game 1.0.2.2. On this version the bridge still warns about dialogue prices and refuses choices it can't price.

## 0.18.0

Bridge: version 34 or newer. Update the server and the mod together: this server refuses older mods, and older servers cannot deliver gun orders with this mod. Workshop users should update the subscribed item, approve the mod again if the game asks and restart the game.

The gun order change was played in game 1.0.1.5 with orders paid in credits, orders paid in goods and service orders.

- `deliver_gun_order` needs the new `gunOrderTradeToken` from `get_live_shop`, passed as `tradeToken`. Delivering destroys the gun, and the reward was the only check: an order paid in goods always quotes 0, so a gun swapped onto the scale after the quote was handed over unnoticed. Changing a part on the gun now also needs a fresh quote.
- `take_gun_reward` says that part of a stack may be on the scale when the game moves only some of it.

## 0.17.0

Bridge: version 33 is bundled; the server still accepts version 31. Workshop users should update the subscribed item, approve the mod again in the Mods menu and restart the game. The game now also asks for network access ("Access the internet"): the mod uses it to listen for AI apps on this PC only.

This version was checked in game 1.0.1.5 at the main menu. The fixes to play below were checked against the game's code, but not yet played.

- Early preview: AI apps can connect straight to the mod at `http://127.0.0.1:43489/mcp` while the game runs. It has only `get_live_shop` and `list_live_inventory` so far, so keep using the separate server to play.
- `return_to_shop` no longer presses Confirm when the game shows no popup. With only the found hidden stash on the ground, that ran the last popup's action, such as dismantling a machine after the player answered No. `groundStacks` no longer counts the stash.
- After `end_day`, other actions wait until the night is saved. A second `end_day` during the half-second fade ran two nights, and leaving could lose the night.
- `end_day` checks the cost of tonight's services again after the game reprices them, so it no longer overspends when a Current Converter changed after closing.
- `use_item` and `use_item_on_item` answer No to a confirmation the item opens and report it. Before, they said the item was used and left the popup open. `use_item` no longer activates a machine to cancel its running job.
- `commissary_action` reports a purchase the game charged for but had no room to place.
- `take_gun_reward` puts goods back on the counter when the rest do not fit on the scale.
- If a game update breaks the bridge's version check, replies carry a warning. Before, every request timed out.
- `get_install_info` says when `PROBABLY_STOLEN_GAME_DIR` names a folder without the game, and how to fix it.
- Wiki lookups explain a reply that stalls or breaks off partway.
- The README covers a client entry that runs a deleted file, and `npx` run inside a checkout of this repository.

## 0.16.1

Bridge: version 31 or newer. Workshop users should update the subscribed item and restart the game.

- `quit_game` works at the main menu, where there is no shop session (#93).
- The release workflow now updates the Steam Workshop item from the version tag, so the Workshop gets the new bridge at the same time as npm and GitHub (#100).

## 0.16.0

Bridge: version 30 or newer, for game 1.0.1 (the Junker update). Workshop users should update the subscribed item and restart the game. For a manual install, run `npx -y probably-stolen-mcp@0.16.0 install` with the game closed.

- Checked in game 1.0.1.5 (#95, #96, #97): a goods-paid and a faction gun order were delivered and paid through the tools, `take_gun_reward` took goods in two calls, the Recycler, Deconstructor and Ammo Reloading Press were loaded, run overnight and emptied with `move_item`, gun repair and lossless disassembly work with `use_item_on_item`, the loan shark's down payment (2000) and a weekly payment (930) moved credits by the quoted amounts, the payoff quote matched `mortgagePayoffAmount`, and `wild_network_action` listed and bought a Network upgrade matching the game's window.
- Machine grids are named in `list_live_inventory` (`[battery]`, `[input]`, `[projectiles]` and so on), and `machine_action` `inspect` says whether the press can press a round tonight.
- The game destroys everything left on the front counter overnight. `end_day` now moves owned items worth anything into the shop inventory first, and refuses only if one does not fit.
- The security inspection and the loan shark's decline and come-back-later choices are priced, so `dialogue_action` no longer refuses them as unknown.
- Hints no longer offer `select_customer_offer` for a gun order's reward goods, or `take_gun_reward` once nothing is left.
- The bridge declares game 1.0.1 in its manifest, so the game's Mods screen marks it as covering 1.0.1.5.
- The dialogue price table is re-mapped for game 1.0.1 and trusted on version `1.0.1.5`: rent, the buyout, the mortgage down payment, weekly installments and the other priced story choices quote again. The Landlord's refusal no longer quotes the buyout price. Paying the mortgage off early quotes `mortgagePayoffAmount`, which `get_live_shop` now reports (#81). Rent was checked in the game; the loan shark's down payment, weekly and payoff quotes were matched by the game methods each choice calls and have not yet been seen in play.
- `get_live_shop` reports `gameVersion` and `dialoguePricesVerified`. On a game version the price table was not checked against, choices priced by compiler-generated callback names report `priceEffect: "unknown"` and `bridgeWarnings` says so; rent and the buyout are unaffected (#80).
- Custom gun orders report how they pay (#82): `gunOrderRewardKind` is `credits` or `items`. An order paid in goods gives `gunOrderCreditValue` and `gunOrderRewardAllowance`, lists the customer's goods in `customerOffers` with `rewardValue`, and the new destructive `take_gun_reward` tool takes the goods after delivery. The goods cannot be moved with `select_customer_offer`. No goods order came up during testing, so this pick is not yet checked in the game. A faction order names `gunOrderFaction`; `gunOrderFactionDeal` shows an accepted discount.
- `start_new_game` refuses the Custom (House Rules) difficulty, and `get_new_game_options` reports `canStart` for each difficulty, false for Custom (#83). The difficulty rows did not carry `canStart` before.
- `list_live_inventory` marks `important` items, which Night Eating, repossession and random theft skip, and, while the Night Eating perk is active, `nightEatingTarget` on items it can eat. `get_live_shop` reports `nightEatingActive` and `nightEatingChance`. The game has no way for the player to mark an item important, so neither do the tools (#89).
- Junker machines (#85): `machine_action` opens, closes and inspects ruined machines, the Recycler, the Deconstructor and the Ammo Reloading Press. A ruined machine's parts are listed with `machinePart` once it has been opened, and the existing `use_item_on_item`, `use_item` and `move_item` work on them. The new destructive `dismantle_machine` tool salvages a ruined machine.
- The gameplay guide has a corrected Start a new game section and a new Strip ruined machines section (#86).
- Wild's Network no longer calls the obsolete `NetworkUpgrade.IsLockedInDemo` (#92).
- The Workshop upload includes the item preview and a separate record of the game build, compiler and asset hashes. Maintainers can verify the DLL against a local rebuild.
- The Windows setup guide links to the latest extension and connector. Bridge update messages now include the Steam Workshop recovery steps.

## 0.15.0

Bridge: version 27 or newer. Workshop users should update the subscribed item and restart the game. For a manual install, run `npx -y probably-stolen-mcp@0.15.0 install` with the game closed.

- Windows setup downloads the bundle for this release. Rerun the connector with `-Upgrade` to update a Workshop-managed Codex or Claude Code entry and preserve its environment settings.
- Trade quotes now track item identities, quantities and prices. Buy All reports partial moves and checks the outcome. Dialogue choices with an unknown credit effect must be made in the game.
- Save slot zero remains visible, inventory pages share a snapshot when nothing changes, and a failed bridge replacement can restore the previous installation.
- The release includes the Workshop archive and build fingerprints.

## 0.14.0

Bridge: version 26 is the current Workshop build.

- Windows Workshop subscribers can connect Codex or Claude Code with a pasteable instruction and install a Claude Desktop extension. All three use the same release bundle with its own runtime.

## 0.13.2

Bridge: version 26 or newer (was 25). Run `npx -y probably-stolen-mcp@latest install` with the game closed. The server still accepts bridge 25, but that build is the one the game's scanner refuses to activate.

- **The bridge declares the `files` capability.** Screenshots use `ScreenCapture`, and stale exchange files plus save-slot checks use `System.IO`. The mod manifest now says so, which is what the game's scanner requires before a player can activate it. Member lookups whose type is not a literal go through `ModReflect`, so the DLL does not use the deprecated `reflection-external` capability.

## 0.13.1

Bridge: version 25 or newer (was 24). Run `npx -y probably-stolen-mcp@latest install` with the game closed.

- **Dialogue that moves credits asks for the amount.** A response that pays or receives credits reports `price` and `priceEffect`. `dialogue_action` refuses that response unless `expectedPrice` matches. The amount follows the whole branch, including a charge on a later line's start or end action, so rent, buyout, the mortgage down payment, a weekly mortgage installment, fines, bribes, blackmail, the appraisal board, and the other priced story choices all have to be confirmed. Refusing the rent does not move credits and has no price. A positive `expectedPrice` is refused when the choice currently moves no credits. A nuclear-waste offer quotes 100 credits for each item the front counter can hold, and is refused when that number cannot be read (#57).

## 0.13.0

Bridge: version 24 or newer (was 22). Run `npx -y probably-stolen-mcp@latest install` with the game closed.

- **Malformed replies are reported, not timed out.** If the game ever writes a reply that is not valid JSON, the server says so within half a second instead of waiting out the timeout and reporting that the game is not running. The bridge also writes the numbers in its lists with the invariant culture; in game testing the game's runtime already wrote plain ASCII minus signs in every culture tried, so this is a safeguard rather than a fix for a seen failure (#55).
- **Safer deals.** `fill_request` takes the request's `creditReward` as `expectedPrice` and is refused while a customer is at the counter. Accepting a barter takes the current `barterToken`, which changes whenever the offer or the items on either counter change (#57).
- **No stale fields after an action.** Replies after an action no longer repeat sell-all, gun-order, outing, Commissary or ending fields from before it (#58).
- **Sturdier file exchange.** A request file that cannot be read yet no longer holds up the requests behind it, a request in a protocol the bridge does not know gets a reply instead of a timeout, and `capture_screen` waits out a briefly locked screenshot and cleans up after a timeout (#59).
- **Safer install.** `install` stages both files before replacing either, removes its temporary files when the game holds the bridge open, and refuses to replace a newer installed bridge unless you pass `--force` (#60).
- **Release and CI hardening.** The release workflow runs dependency code only in a read-only job, publishes the packed tarball from a job that can only publish, requires the tag to be on `main`, and pins actions to commit SHAs. The bundle test checks the committed DLL against its recorded hash, and pull requests may only change the DLL together with the bridge source (#54, #56).

## 0.12.1

Bridge: version 22 or newer (unchanged). The package contents are the same as 0.12.0.

- Releases are published to npm by CI when a version tag is pushed, through npm trusted publishing with provenance. The prebuilt bridge is now committed in `bridge/`, and a test checks that it was built from the current bridge source.

## 0.12.0

Bridge: version 22 or newer (unchanged).

- **Fewer, clearer tools (51 → 45 game tools).** Related tools with the same safety level are merged, each with an `action` selector that the action hints name:
  - `complete_trade` now takes `action` (`buy`, `sell`, `buy_all`, `sell_all`, `wholesale`, `information`) instead of `direction`, and replaces `trade_all`, `accept_wholesale` and `buy_information`.
  - `label_item` takes `action` (`list`, `set`, `rename`) and replaces `rename_item`.
  - `claim_action` (`weigh`, `expose`) replaces `weigh_on_scale` and `expose_claim`.
  - `run_end_action` (`continue`, `return_to_menu`) replaces `continue_playing` and `return_to_main_menu`, which was easy to confuse with `exit_to_main_menu`.
- **Fewer round trips for item actions.** After a successful `move_item`, `use_item_on_item`, `use_item`, `fit_gun_mod`, `scratch_ticket` or `select_outing_backpack`, the reply includes `inventory`: a fresh `list_live_inventory` result using the filter of your last listing, with the new item IDs. If that listing fails, the reply carries `inventoryRefreshError` instead and the action still counts as done.
- **Gameplay guide as MCP resources.** `docs/gameplay.md` is served at `probably-stolen://guide/gameplay`, with each section at `probably-stolen://guide/gameplay/<section>`, and the server instructions point to it.
- **Read-only mode.** Set `PROBABLY_STOLEN_READ_ONLY=1` to offer only tools that read the game, so a client cannot change a save it was asked to inspect.
- `buy_property` is now marked destructive, so clients that confirm destructive tools ask first.
- The "bridge too old" error now tells npm users to run `npx -y probably-stolen-mcp@latest install` instead of the source build script.
- A unit test now checks that every reply field the action hints read is declared by the C# bridge.

Releases before 0.12.0 are listed on [npm](https://www.npmjs.com/package/probably-stolen-mcp?activeTab=versions) and in the git history.
