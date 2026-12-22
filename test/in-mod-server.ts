import assert from 'node:assert/strict';
import { execFileSync, spawn } from 'node:child_process';
import { once } from 'node:events';
import { copyFile, mkdtemp, rm } from 'node:fs/promises';
import { connect } from 'node:net';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { Client } from '@modelcontextprotocol/sdk/client/index.js';
import { StreamableHTTPClientTransport } from '@modelcontextprotocol/sdk/client/streamableHttp.js';

// Builds the server that runs inside the mod into a small host and tests it over real sockets, without the
// game. Needs Windows and the game folder, for the game's own Newtonsoft.Json.dll:
//   node test/in-mod-server.ts "C:\...\steamapps\common\Probably Stolen"
const game = process.argv[2];
if (!game) throw new Error('Pass the folder containing Probably Stolen.exe.');
const port = '43490';
const url = `http://127.0.0.1:${port}/mcp`;
const folder = await mkdtemp(join(tmpdir(), 'in-mod-server-'));
const managed = join(game, 'Probably Stolen_Data', 'Managed');
const source = (name: string): string => fileURLToPath(new URL(`../game-bridge/${name}`, import.meta.url));
await copyFile(join(managed, 'Newtonsoft.Json.dll'), join(folder, 'Newtonsoft.Json.dll'));
execFileSync(join(process.env.WINDIR ?? 'C:\\Windows', 'Microsoft.NET', 'Framework64', 'v4.0.30319', 'csc.exe'), [
  '/nologo', '/nowarn:1701', `/out:${join(folder, 'host.exe')}`, `/reference:${join(folder, 'Newtonsoft.Json.dll')}`,
  `/reference:${join(managed, 'netstandard.dll')}`, source('McpServer.cs'), source('McpTools.cs'), source('harness/Host.cs'),
], { stdio: 'inherit' });

const host = spawn(join(folder, 'host.exe'), [port], { stdio: ['ignore', 'pipe', 'inherit'] });
const exited = once(host, 'exit');

/** Sends raw bytes and returns one whole reply. */
async function raw(...parts: string[]): Promise<string> {
  const socket = connect(Number(port), '127.0.0.1');
  let reply = '';
  const complete = new Promise<void>((resolve, reject) => {
    socket.setEncoding('utf8').on('data', chunk => {
      reply += String(chunk);
      const [head = '', body] = reply.split('\r\n\r\n');
      // In bytes: on a PC with AdGuard, a malformed request gets AdGuard's own page instead of the server's reply.
      if (body !== undefined && Buffer.byteLength(body) >= Number(/Content-Length: (\d+)/.exec(head)?.[1])) resolve();
    }).on('error', reject).on('end', () => { reject(new Error('The server closed without a whole reply.')); });
  });
  await once(socket, 'connect');
  for (const part of parts) {
    socket.write(part);
    await new Promise(resolve => setTimeout(resolve, 40));
  }
  await complete;
  socket.destroy();
  return reply;
}
const status = (reply: string): number => Number(reply.split(' ')[1]);
const ping = '{"jsonrpc":"2.0","id":1,"method":"ping"}';
const request = (headers: Record<string, string>, body = ping, line = 'POST /mcp HTTP/1.1'): string => {
  const all = { Host: `127.0.0.1:${port}`, 'Content-Type': 'application/json', 'Content-Length': String(Buffer.byteLength(body)), ...headers };
  return `${line}\r\n${Object.entries(all).map(([name, value]) => `${name}: ${value}\r\n`).join('')}\r\n${body}`;
};

try {
  await Promise.race([once(host.stdout, 'data'), exited.then(() => { throw new Error('The host did not start.'); })]);

  // The official client: connect, list, call.
  const client = new Client({ name: 'in-mod-server-test', version: '1' });
  await client.connect(new StreamableHTTPClientTransport(new URL(url)));
  assert.equal(client.getServerVersion()?.name, 'probably-stolen');
  assert.deepEqual((await client.listTools()).tools.map(tool => tool.name), ['get_live_shop', 'list_live_inventory']);
  const call = async (name: string, args: Record<string, unknown> = {}): Promise<{ text: string; isError: boolean }> => {
    const result = await client.callTool({ name, arguments: args });
    const [content] = result.content as { text: string }[];
    return { text: content?.text ?? '', isError: result.isError === true };
  };
  assert.equal((JSON.parse((await call('get_live_shop')).text) as { atMainMenu: boolean }).atMainMenu, true);
  assert.deepEqual(JSON.parse((await call('list_live_inventory', { query: ' 2026-12-22T10:00:00Z ', limit: 5, offset: 2 })).text),
    { ok: true, atMainMenu: true, command: 'inventory', query: '2026-12-22T10:00:00Z', limit: 5, offset: 2, padding: '' });
  for (const args of [{ limit: 0 }, { limit: 101 }, { limit: 1.5 }, { limit: '5' }, { limit: 1e30 }, { offset: -1 }, { query: '' }, { query: 3 }, { other: 1 }])
    assert.equal((await call('list_live_inventory', args)).isError, true, JSON.stringify(args));
  assert.match((await call('list_live_inventory', { query: 'throw' })).text, /made-up failure/);
  assert.equal((JSON.parse((await call('list_live_inventory', { query: 'large' })).text) as { padding: string }).padding.length, 3_000_000);
  await assert.rejects(call('move_item'), /Unknown tool/);
  // Bursts and long runs once lost replies here; see the note on McpServer.
  for (let round = 0; round < 10; round++) await Promise.all(Array.from({ length: 40 }, () => call('get_live_shop')));
  for (let count = 0; count < 200; count++) await call('get_live_shop');
  await client.close();

  // Things a web page or a broken client could send.
  assert.equal(status(await raw(request({}))), 200);
  assert.equal(status(await raw(request({ Origin: 'https://example.com' }))), 403);
  assert.equal(status(await raw(request({ Origin: 'null' }))), 403);
  assert.equal(status(await raw(request({ Host: `example.com:${port}` }))), 403);
  assert.equal(status(await raw(request({ Host: '127.0.0.1' }))), 403);
  assert.equal(status(await raw(request({ 'Content-Type': 'text/plain' }))), 415);
  assert.equal(status(await raw(request({}, '', 'OPTIONS /mcp HTTP/1.1'))), 405);
  assert.equal(status(await raw(request({}, '', 'GET /mcp HTTP/1.1'))), 405);
  assert.equal(status(await raw(request({}, ping, 'POST / HTTP/1.1'))), 404);
  assert.equal(status(await raw(request({ 'Content-Length': '99999999' }))), 413);
  // AdGuard may answer these two itself, so only the refusal is checked.
  assert.ok(status(await raw(request({ 'Content-Length': '-1' }))) >= 400);
  assert.ok(status(await raw(request({ 'Transfer-Encoding': 'chunked' }))) >= 400);
  assert.equal(status(await raw(request({ 'MCP-Protocol-Version': '1999-01-01' }))), 400);
  assert.equal(status(await raw(request({ Padding: 'x'.repeat(20_000) }))), 431);
  assert.equal(status(await raw(request({}, '{"jsonrpc":'))), 400);
  assert.equal(status(await raw(request({}, `[${ping}]`))), 400);
  assert.equal(status(await raw(request({}, '['.repeat(5000)))), 400);
  assert.equal(status(await raw(request({}, '{"jsonrpc":"2.0","method":"notifications/initialized"}'))), 202);
  assert.equal(status(await raw('nonsense\r\n\r\n')), 400);
  // A request that arrives in pieces, split inside a header and inside the body.
  const whole = request({});
  assert.match(await raw(whole.slice(0, 30), whole.slice(30, -10), whole.slice(-10)), /"result":\{\}/);

  // Two requests in one write are both answered, in order.
  const second = request({}, '{"jsonrpc":"2.0","id":2,"method":"ping"}');
  const both = connect(Number(port), '127.0.0.1');
  let replies = '';
  both.setEncoding('utf8').on('data', chunk => { replies += String(chunk); });
  both.write(whole + second);
  await new Promise(resolve => setTimeout(resolve, 200));
  both.destroy();
  assert.match(replies, /"id":1[^]*"id":2/);
  // A caller that asks to close gets its reply first, then the server closes.
  const closing = connect(Number(port), '127.0.0.1').resume();
  closing.write(request({ Connection: 'close' }));
  await once(closing, 'end');

  // Every place is taken by an idle connection; the longest idle one makes room.
  const idle = Array.from({ length: 64 }, () => connect(Number(port), '127.0.0.1').on('error', () => undefined).resume());
  idle.forEach(socket => socket.write(whole));
  await new Promise(resolve => setTimeout(resolve, 500));
  assert.equal(status(await raw(request({}))), 200);
  idle.forEach(socket => socket.destroy());
  // Connections that never send anything are dropped after 15 seconds, and then it answers again.
  const silent = Array.from({ length: 64 }, () => connect(Number(port), '127.0.0.1').on('error', () => undefined).resume());
  await new Promise(resolve => setTimeout(resolve, 500));
  assert.equal(status(await raw(request({}))), 200);
  silent.forEach(socket => socket.destroy());
  console.log('The in-mod server passed.');
} finally {
  host.kill();
  await exited;
  await rm(folder, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
}
