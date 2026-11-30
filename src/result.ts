import type { CallToolResult } from '@modelcontextprotocol/sdk/types.js';

export type JsonObject = Record<string, unknown>;

/**
 * Wraps tool data as an MCP result in compact JSON. Data with `ok: false` is flagged with
 * `isError` so clients treat refused game actions and invalid arguments as failures.
 */
export function toolResult(data: JsonObject): CallToolResult {
  return {
    content: [{ type: 'text', text: JSON.stringify(data) }],
    structuredContent: data,
    ...(data.ok === false ? { isError: true } : {}),
  };
}

/** Fields with these values are dropped. Unity writes every reply field, so most of a reply is defaults. */
function isEmpty(value: unknown): boolean {
  return value === false || value === 0 || value === '' || value === null || value === undefined ||
    (Array.isArray(value) && value.length === 0);
}

function prune(value: unknown): unknown {
  if (Array.isArray(value)) return value.map(prune);
  if (value === null || typeof value !== 'object') return value;
  const kept: JsonObject = {};
  for (const [key, field] of Object.entries(value)) {
    if (key === 'saveSlots' && Array.isArray(field) && field.length > 0) {
      // Save rows are records clients can pass back to load_save_slot. Slot zero is a valid ID.
      kept[key] = field;
    } else if (!isEmpty(field)) {
      kept[key] = prune(field);
    }
  }
  return kept;
}

/**
 * Drops false, zero, empty-string, null and empty-list fields from a game reply, at every depth, so
 * replies carry only what is true or present. `ok` and save-slot rows retain their explicit values. Numbers inside lists stay, so
 * per-position lists such as a bargain's successChance keep their length.
 */
export function compactReply(reply: JsonObject): JsonObject {
  const compact = prune(reply) as JsonObject;
  return { ...compact, ok: reply.ok };
}
