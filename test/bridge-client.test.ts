import assert from 'node:assert/strict';
import { readdir, readFile, rm, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { describe, it } from 'node:test';
import { setTimeout as delay } from 'node:timers/promises';
import { createBridgeClient, maxTimeoutMs } from '../src/bridge-client.ts';
import { actionProtocolVersion, minimumBridgeVersion, readProtocolVersion } from '../src/version.ts';
import { fakeBridgeInstance, makeBridgeDirectory, startFakeGame } from './helpers/fake-game.ts';

/** Waits for the client to publish a request (other than `skip`) and returns its ID. */
async function waitForRequestId(directory: string, skip?: string): Promise<string> {
  for (;;) {
    const id = (await readdir(directory))
      .map(file => /^request-([a-f0-9]{32})\.json$/.exec(file)?.[1])
      .find(found => found !== undefined && found !== skip);
    if (id !== undefined) return id;
    await delay(5);
  }
}

describe('bridge client', () => {
  it('writes a versioned request and returns the reply without protocol fields', async () => {
    const game = await startFakeGame(request => ({ ok: true, message: `ran ${String(request.command)}`, day: 3 }));
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5 });
      const reply = await client.send('move_item', { itemId: 4, destinationId: 9 });

      assert.deepEqual(reply, { ok: true, message: 'ran move_item', day: 3, bridgeVersion: minimumBridgeVersion });
      const [preflight, request] = game.requests;
      assert.equal(preflight?.version, readProtocolVersion);
      assert.equal(preflight.command, 'bridge_info');
      assert.ok(request);
      assert.equal(request.version, actionProtocolVersion);
      assert.equal(request.bridgeInstance, fakeBridgeInstance);
      assert.equal(request.command, 'move_item');
      assert.equal(request.itemId, 4);
      assert.equal(request.destinationId, 9);
      assert.match(String(request.id), /^[a-f0-9]{32}$/);
      assert.equal(typeof request.expiresAtMs, 'number');
      assert.deepEqual(await readdir(game.directory), []);
    } finally {
      await game.stop();
    }
  });

  it('does not let a payload override protocol fields', async () => {
    const game = await startFakeGame();
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5 });
      await client.send('status', { command: 'quit_game', version: 99, bridgeInstance: 'wrong' });
      const [request] = game.requests;
      assert.ok(request);
      assert.equal(request.command, 'status');
      assert.equal(request.version, readProtocolVersion);
      assert.equal(request.bridgeInstance, undefined);
    } finally {
      await game.stop();
    }
  });

  it('queues concurrent requests instead of rejecting them', async () => {
    const game = await startFakeGame(request => ({ ok: true, command: request.command }));
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5 });
      const replies = await Promise.all(['status', 'inventory', 'call_next'].map(command => client.send(command, {})));

      assert.deepEqual(replies.map(reply => reply.command), ['status', 'inventory', 'call_next']);
      assert.deepEqual(game.requests.map(request => request.command), ['status', 'inventory', 'bridge_info', 'call_next']);
    } finally {
      await game.stop();
    }
  });

  it('keeps serving requests after one fails', async () => {
    const game = await startFakeGame(request => (request.command === 'status' ? undefined : { ok: true }));
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5, timeoutMs: 100 });
      const [first, second] = await Promise.allSettled([client.send('status', {}), client.send('call_next', {})]);
      assert.equal(first.status, 'rejected');
      assert.equal(second.status, 'fulfilled');
    } finally {
      await game.stop();
    }
  });

  it('caps the timeout below the window the game accepts', async () => {
    const game = await startFakeGame();
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5, timeoutMs: 60_000 });
      const before = Date.now();
      await client.send('status', {});
      assert.ok(Number(game.requests[0]?.expiresAtMs) <= before + maxTimeoutMs + 50);
    } finally {
      await game.stop();
    }
  });

  it('explains a missing bridge folder', async () => {
    const directory = await makeBridgeDirectory();
    await rm(directory, { recursive: true });
    const client = createBridgeClient({ directory, pollMs: 5 });
    await assert.rejects(client.send('status', {}), /in-game bridge has not started/);
  });

  it('distinguishes an unresponsive bridge from an unconfirmed action', async () => {
    const game = await startFakeGame(request => request.command === 'bridge_info' ? { ok: true } : undefined);
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5, timeoutMs: 80 });
      await assert.rejects(client.send('status', {}), /bridge did not respond/);
      await assert.rejects(client.send('sleep', {}), /did not confirm the action/);
      assert.deepEqual(await readdir(game.directory), []);
    } finally {
      await game.stop();
    }
  });

  it('requires a fresh shop read after an unconfirmed action and never resends it automatically', async () => {
    const game = await startFakeGame(request => request.command === 'sleep' ? undefined : { ok: true });
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5, timeoutMs: 150 });
      await assert.rejects(client.send('sleep', {}), /get_live_shop/);
      await client.send('inventory', {});
      await assert.rejects(client.send('call_next', {}), /get_live_shop/);
      await client.send('status', {});
      await client.send('call_next', {});
      assert.deepEqual(game.requests.map(request => request.command), [
        'bridge_info', 'sleep', 'inventory', 'status', 'bridge_info', 'call_next',
      ]);
    } finally {
      await game.stop();
    }
  });

  it('never publishes a gameplay command when the compatibility check finds an older bridge', async () => {
    let bridgeVersion = minimumBridgeVersion;
    const game = await startFakeGame(() => ({ ok: true, bridgeVersion }));
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5 });
      await client.send('call_next', {});
      bridgeVersion--;
      await assert.rejects(client.send('sleep', {}), /older bridge|needs bridge version/);
      assert.deepEqual(game.requests.map(request => request.command), ['bridge_info', 'call_next', 'bridge_info']);
    } finally {
      await game.stop();
    }
  });

  it('does not publish a gameplay command until the bridge supplies a valid instance ID', async () => {
    const game = await startFakeGame(() => ({ ok: true, bridgeInstance: 'invalid' }));
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5 });
      await assert.rejects(client.send('sleep', {}), /did not confirm compatibility/);
      assert.deepEqual(game.requests.map(request => request.command), ['bridge_info']);
    } finally {
      await game.stop();
    }
  });

  it('waits for a reply that is still being written', async () => {
    const directory = await makeBridgeDirectory();
    try {
      const client = createBridgeClient({ directory, pollMs: 5, timeoutMs: 2_000 });
      const pending = client.send('status', {});

      let id: string | undefined;
      while (id === undefined) {
        id = (await readdir(directory)).map(file => /^request-([a-f0-9]{32})\.json$/.exec(file)?.[1]).find(Boolean);
        await delay(5);
      }
      const responsePath = join(directory, `response-${id}.json`);
      await writeFile(responsePath, '{"version":1,"id":');
      await delay(50);
      await writeFile(responsePath, JSON.stringify({ version: 1, id, bridgeVersion: minimumBridgeVersion, ok: true }));

      assert.deepEqual(await pending, { ok: true, bridgeVersion: minimumBridgeVersion });
    } finally {
      await rm(directory, { recursive: true, force: true });
    }
  });

  it('reports a reply that stays unparseable instead of waiting out the timeout', async () => {
    const directory = await makeBridgeDirectory();
    try {
      const client = createBridgeClient({ directory, pollMs: 5, timeoutMs: 10_000, malformedAfterMs: 100 });
      const started = Date.now();
      const pending = client.send('new_game_options', {});
      const id = await waitForRequestId(directory);
      // What a culture-formatted negative number looked like: U+2212 is not a JSON minus sign.
      await writeFile(join(directory, `response-${id}.json`), `{"version":1,"id":"${id}","ok":true,"perks":[{"cost":−1}]}`);

      await assert.rejects(pending, /not valid JSON \(it starts "\{"version":1/);
      assert.ok(Date.now() - started < 5_000, 'gave up long before the timeout');
    } finally {
      await rm(directory, { recursive: true, force: true });
    }
  });

  it('treats an unparseable action reply as unconfirmed and locks until a refresh', async () => {
    const directory = await makeBridgeDirectory();
    try {
      const client = createBridgeClient({ directory, pollMs: 5, timeoutMs: 10_000, malformedAfterMs: 50 });
      const pending = client.send('sleep', {});
      const preflight = await waitForRequestId(directory);
      await writeFile(join(directory, `response-${preflight}.json`), JSON.stringify({
        version: 1, id: preflight, ok: true, bridgeVersion: minimumBridgeVersion, bridgeInstance: fakeBridgeInstance,
      }));
      const action = await waitForRequestId(directory, preflight);
      await writeFile(join(directory, `response-${action}.json`), '{"version":2,"id":');

      await assert.rejects(pending, /did not confirm the action.*not valid JSON/);
      await assert.rejects(client.send('call_next', {}), /get_live_shop/);
    } finally {
      await rm(directory, { recursive: true, force: true });
    }
  });

  it('rejects replies for another request', async () => {
    const game = await startFakeGame(() => ({ ok: true, id: 'f'.repeat(32) }));
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5 });
      await assert.rejects(client.send('status', {}), /unrelated response/);
    } finally {
      await game.stop();
    }
  });

  it('rejects malformed replies', async () => {
    const game = await startFakeGame(() => ({ ok: 'yes' }));
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5 });
      await assert.rejects(client.send('status', {}), /does not understand/);
    } finally {
      await game.stop();
    }
  });

  it('passes on the game version, the dialogue price check and bridge warnings', async () => {
    const bridgeWarnings = 'The game is version 1.0.2.1, but the bridge\'s dialogue prices were checked on game 1.0.1 (version 1.0.1.5).';
    const game = await startFakeGame(() => ({ ok: true, gameVersion: '1.0.2.1', dialoguePricesVerified: false, bridgeWarnings }));
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5 });
      const reply = await client.send('status', {});
      assert.equal(reply.gameVersion, '1.0.2.1');
      assert.equal(reply.dialoguePricesVerified, false);
      assert.equal(reply.bridgeWarnings, bridgeWarnings);
    } finally {
      await game.stop();
    }
  });

  for (const [field, value] of [['gameVersion', 101], ['dialoguePricesVerified', 'yes'], ['bridgeWarnings', ['missing']]] as const) {
    it(`rejects a reply whose ${field} has the wrong type`, async () => {
      const game = await startFakeGame(() => ({ ok: true, [field]: value }));
      try {
        const client = createBridgeClient({ directory: game.directory, pollMs: 5 });
        await assert.rejects(client.send('status', {}), /does not understand/);
      } finally {
        await game.stop();
      }
    });
  }

  it('asks for a restart when the game runs an older bridge', async () => {
    const game = await startFakeGame(() => ({ ok: false, message: 'Unknown game action.' }));
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5 });
      await assert.rejects(client.send('fish_tank_action', {}), /older bridge/);
    } finally {
      await game.stop();
    }
  });

  it('does not lock actions when the bridge refuses an unknown command', async () => {
    const game = await startFakeGame(request => request.command === 'fish_tank_action'
      ? { ok: false, message: 'Unknown game action.' }
      : { ok: true });
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5 });
      await assert.rejects(client.send('fish_tank_action', {}), /older bridge/);
      assert.equal((await client.send('call_next', {})).ok, true);
    } finally {
      await game.stop();
    }
  });

  it('says why an action reply could not be used and locks until a refresh', async () => {
    const game = await startFakeGame(request => request.command === 'call_next' ? { ok: 'yes' } : { ok: true });
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5 });
      await assert.rejects(client.send('call_next', {}), /get_live_shop.*does not understand/);
      await assert.rejects(client.send('dismiss', {}), /get_live_shop/);
    } finally {
      await game.stop();
    }
  });

  it('refuses a bridge older than the server needs', async () => {
    const game = await startFakeGame(() => ({ ok: true, bridgeVersion: minimumBridgeVersion - 1 }));
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5 });
      await assert.rejects(client.send('status', {}), new RegExp(`bridge version ${String(minimumBridgeVersion - 1)}.*needs bridge version ${String(minimumBridgeVersion)}`));
    } finally {
      await game.stop();
    }
  });

  it('refuses a reply that does not report its bridge version', async () => {
    const game = await startFakeGame(() => ({ ok: true, bridgeVersion: undefined }));
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5 });
      await assert.rejects(client.send('status', {}), /older bridge.*Workshop subscription.*Steam update.*npx -y probably-stolen-mcp@latest install/);
    } finally {
      await game.stop();
    }
  });

  it('accepts a newer bridge', async () => {
    const game = await startFakeGame(() => ({ ok: true, bridgeVersion: minimumBridgeVersion + 5 }));
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5 });
      assert.equal((await client.send('status', {})).ok, true);
    } finally {
      await game.stop();
    }
  });

  it('passes on an error reported by the game instead of timing out', async () => {
    const game = await startFakeGame(request => request.command === 'sleep'
      ? { ok: false, actionMayHaveRun: true, message: "The game hit an error while handling 'sleep' (NullReferenceException: x)." }
      : { ok: true });
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5, timeoutMs: 2_000 });
      const reply = await client.send('sleep', {});
      assert.equal(reply.ok, false);
      assert.match(String(reply.message), /NullReferenceException/);
      await assert.rejects(client.send('sleep', {}), /get_live_shop/);
    } finally {
      await game.stop();
    }
  });

  it('stops waiting when the call is cancelled', async () => {
    const game = await startFakeGame(() => undefined);
    try {
      const client = createBridgeClient({ directory: game.directory, pollMs: 5, timeoutMs: 5_000 });
      const controller = new AbortController();
      const pending = client.send('status', {}, controller.signal);
      await delay(30);
      controller.abort();
      await assert.rejects(pending, { name: 'AbortError' });
      assert.deepEqual(await readdir(game.directory), []);
    } finally {
      await game.stop();
    }
  });
});

describe('game version contract with the C# bridge', () => {
  const bridgeSource = (name: string): Promise<string> => readFile(new URL(`../game-bridge/${name}`, import.meta.url), 'utf8');

  it('declares the reply fields the server types, with the same types', async () => {
    const csharp = await bridgeSource('ProbablyStolenMcpBridge.cs');
    for (const [type, field] of [['string', 'bridgeWarnings'], ['string', 'gameVersion'], ['bool', 'dialoguePricesVerified']] as const) {
      assert.match(csharp, new RegExp(`public\\s+${type}\\s+${field}\\s*;`), `BridgeReply should declare ${type} ${field}`);
    }
  });

  it('documents the game version the dialogue price table was checked on', async () => {
    const verified = /VerifiedGameVersion\s*=\s*"([^"]+)"/.exec(await bridgeSource('DialogueBridge.cs'))?.[1];
    assert.ok(verified, 'DialogueBridge.cs should declare VerifiedGameVersion');
    const docs = await readFile(new URL('../docs/tools.md', import.meta.url), 'utf8');
    assert.ok(docs.includes(`checked against (${verified})`), `docs/tools.md should name ${verified} as the checked version`);
  });

  it('refuses name-matched callbacks before the table when the game version is not the checked one', async () => {
    const csharp = await bridgeSource('DialogueBridge.cs');
    const gate = csharp.indexOf('if (!NamesVerified) return Unreadable();');
    assert.ok(gate > 0, 'CreditQuote.For should refuse name-matched callbacks on an unchecked game version');
    assert.ok(gate > csharp.indexOf('if (action == null) return None();'), 'a null action still moves no credits');
    assert.ok(gate < csharp.indexOf('switch (action.Method.Name)'), 'the gate must come before the name table');
    assert.ok(csharp.indexOf('if (actionName == "pay rent choice")') < gate, 'rent is priced without compiler-generated names');
  });
});

/** The bridge only runs inside the game, so these hold the order of its save guards in the source. */
describe('save guards in the C# bridge', () => {
  const bridgeSource = (name: string): Promise<string> => readFile(new URL(`../game-bridge/${name}`, import.meta.url), 'utf8');

  function assertOrder(text: string, ...steps: string[]): void {
    let from = 0;
    for (const step of steps) {
      const at = text.indexOf(step, from);
      assert.ok(at >= 0, `expected "${step}" after the previous step`);
      from = at + step.length;
    }
  }

  it('confirms leaving loot only when the game asked about loose items', async () => {
    const csharp = await bridgeSource('AfterhoursBridge.cs');
    assertOrder(csharp, 'bool asks = HiddenStashHelper.HasLooseItemsOnGround();', 'map.Return();',
      'if (asks && ConfirmationGuard.IsOpen) confirmation.ConfirmButtonPressed();');
    assert.equal(csharp.split('ConfirmButtonPressed()').length, 2, 'nothing else may press Confirm');
  });

  it('prices services after opening the end-of-day screen and marks the night as running before pressing End Day', async () => {
    const csharp = await bridgeSource('ProbablyStolenMcpBridge.cs');
    assertOrder(csharp, 'case "sleep":', 'bed.OnClick();', 'int servicesCost = ShopToolsBridge.ServicesTotal(store);',
      'if (servicesCost > store.playerCash)', 'sleepUntil = Time.unscaledTime', 'OnEndDayButtonClick();');
  });

  it('refuses every action but the status box while the night is being saved', async () => {
    const csharp = await bridgeSource('ProbablyStolenMcpBridge.cs');
    assertOrder(csharp, 'if (IsSleeping(store) && request.command != "set_game_status")', 'switch (request.command)', 'case "quit_game":');
  });

  it('declines a popup before reporting an item as used', async () => {
    assertOrder(await bridgeSource('InventoryBridge.cs'), 'ConfirmationGuard.Blocks(reply)', 'tool.Target(subject)', 'ConfirmationGuard.Decline(reply', 'reply.ok = true;');
    assertOrder(await bridgeSource('ShopToolsBridge.cs'), 'ConfirmationGuard.Blocks(reply)', 'item.ActivateSlotItem()', 'ConfirmationGuard.Decline(reply', '"Used "');
  });

  it('hands over only the gun that was quoted, since delivering destroys it', async () => {
    assertOrder(await bridgeSource('GunBridge.cs'), 'TradeBridge.CheckQuote(request, reply, reply.gunOrderTradeToken)', 'OnOfferAcceptClick();');
    assertOrder(await bridgeSource('TradeBridge.cs'), 'GunOrderData.ResolveOrderGun()', 'reply.gunOrderTradeToken = UpdateQuote(', 'reply.gunOrderGunStats');
    // The quote reads the reward and stats, so they must be filled first.
    assertOrder(await bridgeSource('ProbablyStolenMcpBridge.cs'), 'GunBridge.FillStatus(', 'trades.FillQuotes(');
  });

  it('answers with a warning when the game version check itself fails', async () => {
    assertOrder(await bridgeSource('GameApiCheck.cs'), 'try { warnings = Check(); }', 'catch (Exception error)', 'MethodImplOptions.NoInlining', 'private static string Check()');
  });
});
