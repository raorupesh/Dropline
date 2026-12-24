import { readFileSync } from 'node:fs';
import { spawn } from 'node:child_process';
import { createInterface } from 'node:readline';
import assert from 'node:assert/strict';

export async function checkEditor(root, key, mandate, port, sale) {
  const config = JSON.parse(readFileSync(new URL('../.vscode/mcp.json', import.meta.url)));
  const server = config.servers.dropline;
  assert.equal(server.command, 'dotnet');
  assert.deepEqual(server.args, ['${workspaceFolder}/src/Dropline.Mcp/bin/Debug/net10.0/Dropline.Mcp.dll', '--read-only']);
  const values = { '${input:droplineKey}': key, '${input:droplineMandate}': mandate };
  assert.ok(config.inputs.every(item => item.password === true));
  const env = { ...process.env, DROPLINE_DEMO_PORT: port };
  for (const [name, input] of Object.entries(server.env)) env[name] = values[input];
  const child = spawn(server.command, server.args.map(arg => arg.replace('${workspaceFolder}', root)),
    { env, windowsHide: true, timeout: 30000 });
  const lines = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
  let id = 0;
  async function call(method, params) {
    child.stdin.write(JSON.stringify({ jsonrpc: '2.0', method, params, id: ++id }) + '\n');
    for (;;) {
      const reply = JSON.parse((await lines.next()).value);
      if (reply.id !== id) continue;
      if (reply.error || !reply.result) throw new Error('MCP request failed: ' + method);
      return reply.result;
    }
  }
  try {
    await call('initialize', { protocolVersion: '2025-06-18', capabilities: {},
      clientInfo: { name: 'editor-check', version: '1' } });
    child.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\n');
    assert.equal((await call('tools/list', {})).tools.length, 7);
    const search = await call('tools/call', { name: 'search_products',
      arguments: { query: sale.sku, category: sale.category } });
    if (search.isError) throw new Error('Read-only MCP product search failed');
    assert.equal(JSON.parse(search.content[0].text)[0].sku, sale.sku);
    for (const [name, args] of Object.entries({
      join_queue: { drop_id: sale.id },
      reserve_item: { drop_id: sale.id, qty: 1, request_id: sale.id },
      checkout: { hold_id: sale.id }
    })) {
      const denied = await call('tools/call', { name, arguments: args });
      assert.equal(denied.isError, true);
      assert.match(denied.content[0].text, /read-only/);
    }
    console.log('VS Code MCP configuration passed discovery, search and write denial');
  } finally {
    child.stdin.end();
    child.kill();
  }
}
