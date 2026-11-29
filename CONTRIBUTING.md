# Contributing

Bug reports, ideas and pull requests are welcome. Please open an [issue](https://github.com/ctsquire/probably-stolen-mcp/issues) before starting on a large change so we can agree on the approach.

## Ground rules

- **No game files.** Do not add game assemblies, decompiled game code, assets, or saves. The bridge source may call the game's API, but it must be this project's own code. Pull requests that include game material will be closed.
- **The bridge only uses the game's own actions.** It must not edit saves or give the player anything the game would not.
- **Keep the guards.** Gameplay commands are tied to the current shop session, customer, dialogue and inventory tokens, and trades are tied to the quoted price. New actions should follow the same pattern.

## Making a change

1. Run `npm ci`, then `npm run check` (type check, lint and tests). It must pass before you open a pull request.
2. Server-only changes (`src/`) are covered by the unit tests and the fake game bridge in `test/helpers/fake-game.ts`. Add a test for new behaviour.
3. Bridge changes (`game-bridge/`) need the game installed on Windows. Build with `.\game-bridge\build.ps1 -Install`, test in the running game, and say in the pull request what you tested. Then run `npm run bundle-bridge` and commit the updated `bridge/` folder; CI fails if the bundle was not rebuilt from the current source. If the server depends on the new bridge, raise `BridgeVersion`, `ModVersion` in `manifest.xml` and `minimumBridgeVersion` in `src/version.ts` together.
4. Add a line under the next version in [CHANGELOG.md](CHANGELOG.md).
5. Update [docs/tools.md](docs/tools.md) or [docs/gameplay.md](docs/gameplay.md) when you add or change a tool. The gameplay guide is also served to clients as an MCP resource.

See [docs/development.md](docs/development.md) for the module layout, the live smoke test and the release steps.
