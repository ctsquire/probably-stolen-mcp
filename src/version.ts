/** Kept in step with package.json; a unit test fails if the two drift apart. */
export const serverVersion = '0.9.0';

/** Wire protocol shared with the in-game bridge (`ProtocolVersion` in ProbablyStolenMcpBridge.cs). */
export const protocolVersion = 1;

/**
 * Oldest bridge (`BridgeVersion` in ProbablyStolenMcpBridge.cs) that handles every command and
 * field this server sends. Raise it whenever a tool depends on a newer bridge.
 */
export const minimumBridgeVersion = 20;
