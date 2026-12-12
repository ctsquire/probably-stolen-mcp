/** Kept in step with package.json; a unit test fails if the two drift apart. */
export const serverVersion = '0.16.1';

/** Read requests can still reach older bridges to report the required upgrade. */
export const readProtocolVersion = 1;

/** Gameplay requests use a protocol older bridges reject before executing. */
export const actionProtocolVersion = 2;

/**
 * Oldest bridge (`BridgeVersion` in ProbablyStolenMcpBridge.cs) that handles every command and
 * field this server sends. Raise it whenever a tool depends on a newer bridge.
 */
export const minimumBridgeVersion = 31;
