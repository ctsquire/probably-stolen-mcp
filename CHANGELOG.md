# Changelog

Notable changes to the MCP server and the in-game bridge. The server needs the bridge version shown for each release or newer; `npx -y probably-stolen-mcp@latest install` installs the matching bridge.

## Unreleased

- Custom gun orders report how they pay (game 1.0.1): `gunOrderRewardKind` is `credits` or `items`, and an order paid in goods gives its credit value in `gunOrderCreditValue` instead of looking worthless at 0 credits. `gunOrderCustomerFaction` and `gunOrderFactionDeal` show a faction customer and whether its discount is accepted. Needs a rebuilt bridge.
- `start_new_game` refuses the Custom (House Rules) difficulty added in game 1.0.1, and `get_new_game_options` marks it as not startable from the tools. The player sets up a Custom run in the game's own menu. This needs a rebuilt bridge to show `canStart`; the refusal itself works with the current server.
- The Workshop upload includes the item preview and a separate record of the game build, compiler and asset hashes. Maintainers can verify the DLL against a local rebuild.
- The Windows setup guide links to the latest extension and connector. Bridge update messages now include the Steam Workshop recovery steps.
- `get_live_shop` reports `gameVersion` and `dialoguePricesVerified`. On a game version the dialogue price table was not checked against, choices priced by compiler-generated callback names report `priceEffect: "unknown"` and `bridgeWarnings` says so; rent and the buyout are unaffected (#80).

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
