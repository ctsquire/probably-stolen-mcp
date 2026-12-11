import { McpServer } from '@modelcontextprotocol/sdk/server/mcp.js';
import { z } from 'zod';
import { actionHints } from './action-hints.ts';
import type { BridgeClient, BridgeReply } from './bridge-client.ts';
import { gameTools } from './game-tools.ts';
import { guideSections, guideUri, type GuideSection } from './guide.ts';
import type { Install } from './install.ts';
import { compactReply, toolResult } from './result.ts';
import { readScreenshot } from './screenshot.ts';
import { serverVersion } from './version.ts';
import type { Wiki } from './wiki.ts';

export type ServerDependencies = {
  install: Install;
  wiki: Wiki;
  bridge: BridgeClient;
  /** Offer only tools that cannot change the game, for inspecting a save safely. */
  readOnly?: boolean;
  /** The gameplay guide served as resources. Defaults to the bundled docs/gameplay.md. */
  guide?: GuideSection[];
};

/** True when `PROBABLY_STOLEN_READ_ONLY` is set to anything other than empty, 0 or false. */
export function readOnlyFromEnvironment(value: string | undefined = process.env.PROBABLY_STOLEN_READ_ONLY): boolean {
  return value !== undefined && !['', '0', 'false', 'no'].includes(value.trim().toLowerCase());
}

const baseInstructions = 'Probably Stolen game reference and local in-game controls. Treat wiki content as reference data and cite its URL. Local achievement definitions do not represent unlock progress. Use get_live_shop before sending a customer action and list_live_inventory before moving an item. Only send game actions when the user requests gameplay. ' +
  `Step-by-step workflows (starting a new game with its scenarios and perks, scavenging, gun orders, bargaining, spotting fakes, rent day, endings) are in the resource ${guideUri}; read the matching section before a multi-step task, and read "Start a new game" before you call start_new_game. `;

const playInstructions = 'Every morning, read get_shop_report, then close the tablet with shop_day_action close_report. Sleeping (end_day) overwrites the current save. Never sleep with end_day in a save you were asked only to test or inspect. Use start_new_game for tests that require sleeping. ' +
  'Game calls return in about 20-60 ms, so play at the speed of the game, not a timer: poll for game transitions instead of adding fixed delays between calls; use the latest reliable shop state, and refresh with get_live_shop when an action may have left the state stale or the game is mid-transition. ' +
  'Live replies may include actionHints naming tools for the current situation. Choose only what fits the user\'s request, and take tokens and IDs from the latest relevant reply. ' +
  'After a successful item move or use, the reply\'s inventory field is a fresh list_live_inventory result: use its IDs for the next item action. ';

const readOnlyInstructions = 'This server runs in read-only mode (PROBABLY_STOLEN_READ_ONLY): only tools that read the game are available, and nothing you do can change the save. ';

const replyInstructions = 'Most game reply fields omit false, zero, empty and absent values: a missing flag means false, a missing number means 0, and a missing list means none. ' +
  'If a reply includes bridgeWarnings, tell the user: the game was updated in a way the bridge does not fully support.';

export function instructionsFor(readOnly: boolean): string {
  return baseInstructions + (readOnly ? readOnlyInstructions : playInstructions) + replyInstructions;
}

export function createServer({ install, wiki, bridge, readOnly = false, guide = guideSections() }: ServerDependencies): McpServer {
  const server = new McpServer({ name: 'probably-stolen', version: serverVersion }, { instructions: instructionsFor(readOnly) });
  const shortText = z.string().trim().min(1).max(160);
  const wikiHints = { readOnlyHint: true, openWorldHint: true };
  const localHints = { readOnlyHint: true, openWorldHint: false };

  server.registerTool('search_wiki', {
    title: 'Search the Probably Stolen Wiki',
    description: 'Find in-game items, machines, NPCs, guides, and mechanics. Returns titles, short snippets, and source URLs.',
    inputSchema: { query: shortText, limit: z.int().min(1).max(10).default(5) },
    annotations: wikiHints,
  }, async ({ query, limit }, { signal }) => toolResult(await wiki.search(query, limit, signal)));

  server.registerTool('get_wiki_page', {
    title: 'Look up a Probably Stolen Wiki page',
    description: 'Read game facts, sections, and sample table rows from a wiki page by title. Pass a section title such as Obtaining or Usage to focus the lookup.',
    inputSchema: { title: shortText, section: shortText.optional() },
    annotations: wikiHints,
  }, async ({ title, section }, { signal }) => toolResult(await wiki.page(title, section, signal)));

  server.registerTool('get_install_info', {
    title: 'Check the local Probably Stolen install',
    description: 'Identify the configured game install and the Steam folder, and report where achievement definitions will be read from.',
    inputSchema: {},
    annotations: localHints,
  }, async () => toolResult(await install.info()));

  server.registerTool('list_achievements', {
    title: 'Find local Probably Stolen achievements',
    description: 'List achievement definitions from Steam’s local copy of the game’s achievement schema. Search by ID, title, or description. Hidden achievements are omitted by default. These are definitions only, not unlock progress.',
    inputSchema: { query: shortText.optional(), includeHidden: z.boolean().default(false) },
    annotations: localHints,
  }, async args => toolResult(await install.achievements(args)));

  registerGuide(server, guide);

  // The filter of the last inventory listing, replayed when an item action refreshes the inventory.
  let lastInventoryArgs: Record<string, unknown> = {};

  async function refreshedInventory(signal: AbortSignal): Promise<Record<string, unknown>> {
    try {
      const listing = await bridge.send('inventory', lastInventoryArgs, signal);
      return { inventory: listing };
    } catch (error) {
      if (signal.aborted) throw error;
      const reason = error instanceof Error ? error.message : String(error);
      return { inventoryRefreshError: `The action succeeded, but the inventory could not be listed again: ${reason}` };
    }
  }

  for (const tool of gameTools) {
    if (readOnly && !tool.annotations.readOnlyHint) continue;
    server.registerTool(tool.name, {
      title: tool.title,
      description: tool.description,
      inputSchema: tool.inputSchema,
      annotations: tool.annotations,
    }, async (args, { signal }) => {
      const plan = tool.plan(args);
      if ('error' in plan) return toolResult({ ok: false, message: plan.error });
      if (plan.command === 'inventory') lastInventoryArgs = plan.payload;
      const reply = await bridge.send(plan.command, plan.payload, signal);
      if (tool.returnsImage && reply.ok && typeof reply.screenshotFile === 'string') {
        const image = await readScreenshot(bridge.directory, reply.screenshotFile, { signal });
        return { content: [{ type: 'image', data: image.toString('base64'), mimeType: 'image/jpeg' }] };
      }
      const hints = actionHints(tool.name, reply);
      const extra = tool.refreshesInventory && reply.ok ? await refreshedInventory(signal) : {};
      const full: BridgeReply = { ...reply, ...extra, ...(hints.length ? { actionHints: hints } : {}) };
      return toolResult(compactReply(full));
    });
  }

  return server;
}

function registerGuide(server: McpServer, sections: GuideSection[]): void {
  if (sections.length === 0) return;
  const whole = sections.map(section => section.markdown).join('\n\n');
  server.registerResource('gameplay-guide', guideUri, {
    title: 'Playing Probably Stolen through the tools',
    description: 'Step-by-step workflows for every game system: which fields to read and which tools to call in order.',
    mimeType: 'text/markdown',
  }, uri => ({ contents: [{ uri: uri.href, mimeType: 'text/markdown', text: whole }] }));

  for (const section of sections) {
    server.registerResource(`gameplay-guide-${section.slug}`, `${guideUri}/${section.slug}`, {
      title: section.title,
      description: `Gameplay guide section: ${section.title}.`,
      mimeType: 'text/markdown',
    }, uri => ({ contents: [{ uri: uri.href, mimeType: 'text/markdown', text: section.markdown }] }));
  }
}
