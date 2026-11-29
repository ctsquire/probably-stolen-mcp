import { randomUUID } from 'node:crypto';
import { readFile, rename, rm, writeFile } from 'node:fs/promises';
import { homedir } from 'node:os';
import { join } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { z } from 'zod';
import { errorCode } from './errors.ts';
import { actionProtocolVersion, minimumBridgeVersion, readProtocolVersion } from './version.ts';

export const bridgeId = 'probably_stolen_mcp_bridge';

/** The game ignores requests that expire more than 15 seconds ahead, so timeouts must stay below that. */
export const maxTimeoutMs = 15_000;

/** Commands that only read state; a missing reply to these means the bridge is not running. */
const readCommands = new Set([
  'status', 'inventory', 'list_saves', 'new_game_options', 'list_commissary', 'report', 'capture_screen',
  'list_phone_contacts', 'list_wild_upgrades',
]);
const refreshAfterAction = 'The game did not confirm the action. Call get_live_shop and inspect the outcome before retrying.';

/** The bridge answered that it does not know the command, so it cannot have run. */
class UnknownCommandError extends Error {}

const outdatedBridge = (found: string): string =>
  `The running game has ${found}, but this server needs bridge version ${String(minimumBridgeVersion)} or newer. ` +
  'Close the game, run `npx -y probably-stolen-mcp@latest install` (or, from a source checkout, ' +
  'game-bridge\\build.ps1 -Install), and start the game again.';

/**
 * Errors worth retrying while waiting for a reply: the file does not exist yet, or (on Windows)
 * the game still has it open for writing.
 */
const retryableReadErrors = new Set(['ENOENT', 'EBUSY', 'EPERM', 'EACCES']);

const replySchema = z.looseObject({
  version: z.number(),
  id: z.string(),
  ok: z.boolean(),
  bridgeVersion: z.number().optional(),
});
const bridgeInstanceSchema = z.string().regex(/^[a-f0-9]{32}$/);

export type BridgeReply = { ok: boolean } & Record<string, unknown>;

export type BridgeClientOptions = {
  /** Folder shared with the game mod. Defaults to the mod's data folder under LocalLow. */
  directory?: string;
  timeoutMs?: number;
  pollMs?: number;
};

export type BridgeClient = {
  readonly directory: string;
  send: (command: string, payload: Record<string, unknown>, signal?: AbortSignal) => Promise<BridgeReply>;
};

export function defaultBridgeDirectory(): string {
  const configured = process.env.PROBABLY_STOLEN_BRIDGE_DIR;
  if (configured) return configured;
  return join(homedir(), 'AppData', 'LocalLow', 'Questing Goose Studio', 'Probably Stolen', 'ModData', bridgeId);
}

/** Reads a reply file, returning undefined while it is missing, locked, or still being written. */
async function readReply(path: string, id: string, version: number): Promise<BridgeReply | undefined> {
  let raw: string;
  try {
    raw = await readFile(path, 'utf8');
  } catch (error) {
    if (retryableReadErrors.has(errorCode(error) ?? '')) return undefined;
    throw error;
  }

  let json: unknown;
  try {
    json = JSON.parse(raw.replace(/^\uFEFF/, ''));
  } catch {
    return undefined;
  }

  const parsed = replySchema.safeParse(json);
  if (!parsed.success || parsed.data.version !== version) throw new Error('The game returned a response this server does not understand.');
  if (parsed.data.id !== id) throw new Error('The game returned an unrelated response.');
  const { bridgeVersion } = parsed.data;
  if (bridgeVersion === undefined || bridgeVersion < minimumBridgeVersion) {
    throw new Error(outdatedBridge(bridgeVersion === undefined ? 'an older bridge' : `bridge version ${String(bridgeVersion)}`));
  }
  if (parsed.data.message === 'Unknown game action.') throw new UnknownCommandError(outdatedBridge('an older bridge'));

  const fields = Object.entries(parsed.data).filter(([key]) => key !== 'version' && key !== 'id');
  return { ...Object.fromEntries(fields), ok: parsed.data.ok };
}

/**
 * Talks to the in-game bridge through request and response files. Requests are sent one at a
 * time, in call order, so concurrent tool calls queue instead of failing.
 */
export function createBridgeClient(options: BridgeClientOptions = {}): BridgeClient {
  const directory = options.directory ?? defaultBridgeDirectory();
  const timeoutMs = Math.min(options.timeoutMs ?? 6_000, maxTimeoutMs);
  const pollMs = options.pollMs ?? 10;
  let queue: Promise<unknown> = Promise.resolve();
  let needsStatus = false;

  async function exchange(
    command: string, payload: Record<string, unknown>, signal?: AbortSignal, bridgeInstance?: string,
  ): Promise<BridgeReply> {
    signal?.throwIfAborted();
    const version = bridgeInstance === undefined ? readProtocolVersion : actionProtocolVersion;
    const id = randomUUID().replaceAll('-', '');
    const requestPath = join(directory, `request-${id}.json`);
    const temporaryPath = `${requestPath}.tmp`;
    const responsePath = join(directory, `response-${id}.json`);
    const expiresAtMs = Date.now() + timeoutMs;
    let written = false;
    let published = false;

    try {
      try {
        const body = JSON.stringify({ ...payload, version, id, command, expiresAtMs, bridgeInstance });
        await writeFile(temporaryPath, body, { flag: 'wx' });
        written = true;
        signal?.throwIfAborted();
        await rename(temporaryPath, requestPath);
        published = true;
      } catch (error) {
        if (errorCode(error) === 'ENOENT') {
          throw new Error(`The in-game bridge has not started. Expected its data folder at "${directory}". Check PROBABLY_STOLEN_BRIDGE_DIR or enable the mod in Mods and restart the game.`, { cause: error });
        }
        throw error;
      }

      while (Date.now() < expiresAtMs) {
        signal?.throwIfAborted();
        const reply = await readReply(responsePath, id, version);
        if (reply) return reply;
        await delay(pollMs, undefined, { signal });
      }
      throw new Error('The in-game bridge did not respond. Check that the game is running, the bridge mod is enabled, and PROBABLY_STOLEN_BRIDGE_DIR points to its ModData folder if set.');
    } catch (error) {
      if (bridgeInstance === undefined || !published || error instanceof UnknownCommandError) throw error;
      needsStatus = true;
      if (signal?.aborted) throw error;
      const reason = error instanceof Error ? ` (${error.message})` : '';
      throw new Error(refreshAfterAction + reason, { cause: error });
    } finally {
      if (written) await Promise.allSettled([requestPath, temporaryPath, responsePath].map(file => rm(file, { force: true })));
    }
  }

  async function send(command: string, payload: Record<string, unknown>, signal?: AbortSignal): Promise<BridgeReply> {
    if (readCommands.has(command)) {
      const reply = await exchange(command, payload, signal);
      if (command === 'status' && reply.ok && !reply.gameLoading && !reply.outingInTransit) needsStatus = false;
      return reply;
    }
    if (needsStatus) throw new Error(refreshAfterAction);

    // The preflight is read-only even at the menu, and runs inside the same queue as the action.
    const info = await exchange('bridge_info', {}, signal);
    const instance = bridgeInstanceSchema.safeParse(info.bridgeInstance);
    if (!info.ok || !instance.success) throw new Error('The in-game bridge did not confirm compatibility. Restart the game with the current bridge.');
    const reply = await exchange(command, payload, signal, instance.data);
    if (reply.actionMayHaveRun === true) needsStatus = true;
    return reply;
  }

  return {
    directory,
    send(command, payload, signal) {
      const run = queue.then(() => send(command, payload, signal));
      queue = run.catch(() => undefined);
      return run;
    },
  };
}
