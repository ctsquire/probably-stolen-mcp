# Development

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
| `src/main.ts` | Entry point: serves over stdio, or runs the `install` command. |
| `src/cli.ts` | The `install` command and its next-step instructions. |
| `src/bridge-install.ts` | Copies the prebuilt bridge into the game's `Mods` folder. |
| `src/server.ts` | Registers every MCP tool and resource, refreshes the inventory after item actions, and applies read-only mode. |
| `src/guide.ts` | Splits `docs/gameplay.md` into the guide resources. |
| `src/game-tools.ts` | Live tool schemas and their mapping to bridge commands. |
| `src/bridge-client.ts` | File-based request queue shared with the game mod. |
| `src/wiki.ts` | Wiki search and page parsing. |
| `src/install.ts` | Local install and achievement lookups. |

To work from a clone, run `npm ci` and `npm run build`, then point your client at `node <clone>\dist\main.js`. Build the game mod on Windows from your installed game assemblies. `build.ps1` finds the game through Steam, or takes `-GameDirectory`. The DLL goes to `game-bridge\bin`, which git ignores. `-Install` also copies it and `manifest.xml` into the game's `Mods` folder, and refuses while the game is running.

```powershell
.\game-bridge\build.ps1 -Install
```

## Publish a release

The npm package ships the prebuilt bridge, so publish from Windows with the game installed:

1. Raise `BridgeVersion` in `ProbablyStolenMcpBridge.cs` and `ModVersion` in `manifest.xml` together when the bridge changes, and test it in the game.
2. Run `npm run bundle-bridge`. It builds the bridge and copies it, the manifest and its version into `bridge/` (ignored by git).
3. Raise the version in `package.json` and `src/version.ts`, and add a `## <version>` section to `CHANGELOG.md`. The tests fail if any of these disagree.
4. Run `npm publish`. `prepublishOnly` runs every check and refuses a package without a current bundled bridge.
5. Push a tag such as `v0.12.0`. The **Release notes** workflow checks the tag against `package.json` and creates a GitHub release from that version's CHANGELOG section.

`docs/gameplay.md` ships in the package because the server serves it as resources. Keep its `## ` headings stable: they are the resource URIs.

Change dependencies in `package.json`, then run **Update lockfile** from the repository's Actions tab to refresh `package-lock.json`.

## Run the live trade smoke test

With the current bridge installed and the Windows game at its main menu, run this from the repository root:

```powershell
npm.cmd run build
node test/live-trade.ts
```

The script launches the compiled MCP over stdio and starts a fresh Apprentice run. It looks for an affordable item over the first five days and saves only to its new slot if it needs to advance the day. It checks the exact change in credits and owned inventory, and confirms that both a stale quote and a departed customer's token are refused. It returns to the main menu on success. If the script stops early, return to the main menu before trying again.
