# Development

The server is written in TypeScript (`src/`) with strict compiler settings, linted with ESLint and typescript-eslint, and tested with the Node.js test runner. GitHub Actions runs every check on each push.

CI does not compile the C# bridge (`game-bridge/`): it builds against the game's own assemblies, which cannot be redistributed. Build it locally with `build.ps1` and test bridge changes in the running game, for example with the live trade smoke test below. The prebuilt bridge is committed in `bridge/`, and the npm package ships it from there. The unit tests check that every command the server sends appears in the bridge source. They also check that `bridge/` was built from the current source (via the fingerprint in `bridge/bridge-source.sha256`), so a bridge change without a rebuilt bundle fails CI. The DLL itself is checked against `bridge/bridge-dll.sha256`, and on pull requests CI refuses a DLL change that comes without a bridge source change.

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

The Windows packaging job builds a single x64 MCP bundle and exercises the extracted server with a simulated game and an empty PATH. The tag workflow attaches the tested bundle and `connect.ps1` to the GitHub release. To test locally, run `npm run build`, then `./windows/pack.ps1 -OutputDirectory ../release` in PowerShell 7 and `node test/windows-bundle.ts ../release/probably-stolen-win-x64.mcpb`.

The tag workflow also attaches `probably-stolen-workshop.zip`. Build `bridge/` with `build.ps1 -Bundle` against a Steam installation before tagging. On a Windows host with the recorded game build, run `./windows/verify-workshop-build.ps1 -GameDirectory '<Steam game folder>'` in PowerShell 7 from the release checkout. This recompiles the source against the installed game assemblies and compares the result with the bundled DLL after normalizing the compiler timestamp and module GUID.

Extract the Workshop archive. Set the Steam uploader's content folder to the extracted `content/`, its preview to `content/preview.jpg`, and its existing item ID to `3848134342`. Submit the update manually using the Workshop publisher account. Keep the adjacent `build-info.json` with the release. It records the Steam build, compiler, and SHA-256 hashes of the DLL, manifest, and preview. The older v0.15.0 archive has a flat layout and requires the existing item preview.

Use [the player-facing Workshop description](../windows/workshop-description.bbcode) for the item's English listing. Keep its setup steps readable as plain text. Steam can remove external links from the displayed description. After Steam delivers the update, compare the subscribed copy from the release checkout using `./windows/stage-workshop.ps1 -OutputPath ../release/workshop-check.zip -SubscribedDirectory <installed-item-directory>`. Confirm that the game log records the expected Workshop item, bridge version and `running=True`. Verify the supported client on a clean Windows installation by subscribing through Steam, enabling the mod, approving file access, restarting, and checking `get_live_shop` at the main menu.

On 2026-12-04, the subscribed DLL and manifest for item 3848134342 matched the published v0.15.0 archive byte for byte. The C# rebuild matched on Steam build 26525552 with compiler 14.8.10001.0 after normalization. The game log recorded v0.27.0 running from the Workshop. Codex returned `bridgeVersion: 27` and `atMainMenu: true`. Claude Code registered the released Windows bundle in a fresh client configuration and reported a connected server. A direct MCP call through that registered command returned the same live result with an empty PATH. The host had an existing Steam installation.

During PR #78 review, SteamCMD published the revised listing and downloaded item 3848134342 into an empty library. The public description matched the checked-in BBCode, and all three downloaded assets matched the staged hashes. The published v0.15.0 connector registered the bundle in an empty Claude Code configuration and runtime directory. A signed-in Claude Code session loaded only that registration and called `get_live_shop` against the running game. It returned `atMainMenu: true` and `bridgeVersion: 27`. The first-time Steam subscription and mod activation on a clean Windows installation remain to be verified for [#66](https://github.com/ctsquire/probably-stolen-mcp/issues/66).

For 0.16.0 (bridge 29), the recorded game build is game 1.0.1, Steam build 27316719, which reports `Application.version` `1.0.1.5`. The bridge was built with `build.ps1 -Bundle` and compiler 14.8.10001.0, and `bridge/build-info.json` records the hashes. On 2026-12-12 the game's Mods screen listed v0.29.0 as covering 1.0.1 with no issue line, `get_live_shop` at the main menu returned `bridgeVersion: 29` with no `bridgeWarnings`, and the live trade smoke test passed. `mod-scan` was not run, because the developer console did not open. The Workshop update and the subscribed-copy comparison for 0.16.0 are still to do after tagging.

The bridge still needs the game's `files` capability. Request and response bodies already use per-mod storage. Stale-file cleanup reads timestamps, screenshot capture uses `ScreenCapture` and renames a temporary file so readers only see a complete JPEG, and the menu checks whether game save slots exist outside per-mod storage. Moving exchange cleanup alone would still leave the other scanner-visible uses. Removing the prompt requires supported replacements and testing the rebuilt DLL with the game's scanner, screenshot reader and save-slot checks.

Releases are published by CI from a tag, not from your machine:

1. If the bridge changed: raise `BridgeVersion` in `ProbablyStolenMcpBridge.cs` and `ModVersion` in `manifest.xml` together, run `npm run bundle-bridge` on Windows with the game installed, test it in the game, and commit the updated `bridge/` folder in the same pull request.
2. Raise the version in `package.json`, `package-lock.json` and `src/version.ts`, and add a `## <version>` section to `CHANGELOG.md`. The tests fail if these disagree.
3. Merge to `main`, then push a tag for that commit: `git tag v0.13.0` and `git push origin v0.13.0`.

The **Release** workflow (`.github/workflows/release.yml`) checks the tag against `package.json` and the CHANGELOG, and runs `npm publish`. That runs the type check, lint, tests and bundle check first. It then creates a GitHub release from the CHANGELOG section. Re-running it is safe: a version already on npm, or a release that already exists, is skipped.

npm authenticates the workflow through [trusted publishing](https://docs.npmjs.com/trusted-publishers), so there is no npm token or one-time password, and each version carries a provenance attestation linking it to the workflow run. This is set up once on npmjs.com: in the package's **Settings → Trusted Publisher**, choose GitHub Actions with owner `ctsquire`, repository `probably-stolen-mcp` and workflow `release.yml`.

`docs/gameplay.md` ships in the package because the server serves it as resources. Keep its `## ` headings stable: they are the resource URIs.

Change dependencies in `package.json`, then run **Update lockfile** from the repository's Actions tab to refresh `package-lock.json`.

## Run the live trade smoke test

With the current bridge installed and the Windows game at its main menu, run this from the repository root:

```powershell
npm.cmd run build
node test/live-trade.ts
```

The script launches the compiled MCP over stdio and starts a fresh Apprentice run. It looks for an affordable item over the first five days and saves only to its new slot if it needs to advance the day. It checks the exact change in credits and owned inventory, and confirms that both a stale quote and a departed customer's token are refused. It returns to the main menu on success. If the script stops early, return to the main menu before trying again.
