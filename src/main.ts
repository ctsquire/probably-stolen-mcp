#!/usr/bin/env node
import { StdioServerTransport } from '@modelcontextprotocol/sdk/server/stdio.js';
import { createBridgeClient } from './bridge-client.ts';
import { install, usage, verifyBundle } from './cli.ts';
import { openInstall } from './install.ts';
import { createServer, readOnlyFromEnvironment } from './server.ts';
import { createWiki } from './wiki.ts';

const [command, ...flags] = process.argv.slice(2);

if (command === undefined) {
  const server = createServer({
    install: openInstall({ gameDirectory: process.env.PROBABLY_STOLEN_GAME_DIR }),
    wiki: createWiki(),
    bridge: createBridgeClient(),
    readOnly: readOnlyFromEnvironment(),
  });
  await server.connect(new StdioServerTransport());
} else if (command === 'install' || command === 'verify-bundle') {
  try {
    await (command === 'install' ? install(console.log, { force: flags.includes('--force') }) : verifyBundle());
  } catch (error) {
    console.error(error instanceof Error ? error.message : String(error));
    process.exitCode = 1;
  }
} else {
  console.log(usage);
  if (command !== '--help' && command !== '-h') process.exitCode = 1;
}
