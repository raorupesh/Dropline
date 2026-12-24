import { checkEditor } from './editor-smoke.mjs';
import { spawn, execFileSync } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { withDatabase } from '../tests/ReservationRace/database.mjs';
import { withRedis } from './redis.mjs';

const root = fileURLToPath(new URL('../', import.meta.url));
const origin = 'https://localhost:7186';
const smoke = process.argv.includes('--smoke');

await withRedis(queue => withDatabase(async ({ port, password }) => {
  const api = randomUUID().replaceAll('-', '');
  const workerSecret = randomUUID().replaceAll('-', '');
  execFileSync('dotnet', ['tools/Dropline.Local/bin/Debug/net10.0/Dropline.Local.dll'], {
    cwd: root, stdio: 'inherit', windowsHide: true,
    env: { ...process.env, DROPLINE_LOCAL_PORT: String(port),
      DROPLINE_LOCAL_ADMIN: password, DROPLINE_LOCAL_API: api, DROPLINE_LOCAL_WORKER: workerSecret }
  });

  const worker = spawn('dotnet', ['src/Dropline.Worker/bin/Debug/net10.0/Dropline.Worker.dll'], {
    cwd: root, stdio: 'inherit', windowsHide: true,
    env: { ...process.env, ConnectionStrings__queue: queue,
      ConnectionStrings__worker:
        `Host=127.0.0.1;Port=${port};Database=postgres;Username=dropline_worker;Password=${workerSecret}` }
  });
  const workerClosed = new Promise(resolve => worker.once('close', resolve));
  const child = spawn('dotnet', ['src/Dropline.Api/bin/Debug/net10.0/Dropline.Api.dll',
    '--urls', origin], {
    cwd: root, stdio: 'inherit', windowsHide: true,
    env: { ...process.env, ASPNETCORE_ENVIRONMENT: 'Development', ConnectionStrings__queue: queue,
      ConnectionStrings__reservations:
        `Host=127.0.0.1;Port=${port};Database=postgres;Username=dropline_api;Password=${api}` }
  });
  const closed = new Promise((resolve, reject) => {
    child.once('error', reject);
    child.once('close', resolve);
  });
  let stopping = false;
  function stop() {
    stopping = true;
    if (child.exitCode === null) child.kill();
    if (worker.exitCode === null) worker.kill();
  }
  process.once('SIGINT', stop);
  process.once('SIGTERM', stop);
  try {
    if (smoke) {
      // TLS verification stays enabled. Use the public development certificate
      // as a process-local trust anchor when the OS trust store is unavailable.
      for (let i = 0; i < 60; i++) {
        if (child.exitCode !== null) throw new Error('API stopped during startup');
        try {
          const ready = await fetch(origin + '/health/ready', { signal: AbortSignal.timeout(3000) });
          if (ready.ok) break;
        } catch (error) {
          if (error.cause?.code !== 'ECONNREFUSED') throw error;
        }
        if (i === 59) throw new Error('Readiness timed out');
        await new Promise(resolve => setTimeout(resolve, 500));
      }
      const csrf = await fetch(origin + '/api/v1/auth/csrf');
      if (!csrf.ok || !(await csrf.json()).token) throw new Error('Antiforgery failed');
      const me = await fetch(origin + '/api/v1/me');
      if (me.status !== 401) throw new Error('Unexpected anonymous access');
      const drops = await (await fetch(origin + '/api/v1/drops')).json();
      if (drops.length !== 2 || worker.exitCode !== null) throw new Error('Drop setup failed');
      const cookies = new Map();
      async function call(path, expected, method = 'GET', body, headers = {}) {
        if (method !== 'GET') headers['X-CSRF-TOKEN'] = (await call('/auth/csrf', 200)).token;
        headers.Cookie = [...cookies.values()].join('; ');
        if (body) headers['Content-Type'] = 'application/json';
        const response = await fetch(origin + '/api/v1' + path, {
          method, headers, body: JSON.stringify(body), signal: AbortSignal.timeout(5000)
        });
        for (const item of response.headers.getSetCookie()) {
          cookies.set(item.split('=')[0], item.split(';')[0]);
        }
        if (response.status !== expected) throw new Error(path + ' returned ' + response.status);
        if (expected === 200 || expected === 201 || expected === 202 && path === '/checkout') return response.json();
      }
      const user = { email: randomUUID() + '@example.test', password: 'Local-' + randomUUID() };
      await call('/auth/register', 202, 'POST', { ...user, displayName: 'Demo' });
      await call('/auth/login', 204, 'POST', user);
      const path = '/drops/' + drops.find(drop => drop.state === 'open').id;
      let place = await call(path + '/queue/join', 200, 'POST', {});
      for (let i = 0; i < 20 && place.state !== 'admitted'; i++) {
        await new Promise(resolve => setTimeout(resolve, 500));
        place = await call(path + '/queue', 200);
      }
      const { admissionToken } = await call(path + '/admission', 200, 'POST', {});
      const hold = await call(path + '/reservations', 201, 'POST', { admissionToken },
        { 'Idempotency-Key': randomUUID() });
      await call('/me/reservations/' + hold.id, 204, 'DELETE');
      await call(path + '/queue/join', 200, 'POST', {});
      for (let i = 0; i < 20; i++) {
        await new Promise(resolve => setTimeout(resolve, 500));
        if ((await call(path + '/queue', 200)).state === 'admitted') break;
      }
      const next = await call(path + '/admission', 200, 'POST', {});
      const second = await call(path + '/reservations', 201, 'POST',
        { admissionToken: next.admissionToken }, { 'Idempotency-Key': randomUUID() });
      const order = await call('/checkout', 202, 'POST',
        { reservationId: second.id, paymentMethod: 'demo_success' }, { 'Idempotency-Key': randomUUID() });
      for (let i = 0; i < 30; i++) {
        const status = await call('/me/orders/' + order.id, 200);
        if (status.status === 'paid' && status.fulfilled) break;
        if (i === 29) throw new Error('Order did not reach fulfillment');
        await new Promise(resolve => setTimeout(resolve, 500));
      }
      // Exercise delegated checkout using a fresh owner and a cookie-free client.
      await call('/auth/logout', 204, 'POST', {});
      cookies.clear();
      const owner = { email: randomUUID() + '@example.test', password: 'Local-' + randomUUID() };
      await call('/auth/register', 202, 'POST', { ...owner, displayName: 'Demo owner' });
      await call('/auth/login', 204, 'POST', owner);
      const agent = await call('/me/agents', 201, 'POST', { name: 'Demo scout' });
      const sale = drops.find(drop => drop.state === 'open');
      const grant = await call('/me/agents/' + agent.id + '/mandates', 201, 'POST', {
        category: sale.category, sku: sale.sku, capCents: sale.priceCents,
        thresholdCents: sale.priceCents, minutes: 10
      });
      async function waitForAttempt(key, status) {
        for (let i = 0; i < 25; i++) {
          const reply = await fetch(origin + '/api/v1/agent/purchases', {
            method: 'POST', signal: AbortSignal.timeout(5000),
            headers: { Authorization: 'Bearer ' + agent.key, 'Idempotency-Key': key,
              'Content-Type': 'application/json' },
            body: JSON.stringify({ mandate: grant.mandate, dropId: sale.id })
          });
          if (!reply.ok) throw new Error('Agent purchase returned ' + reply.status);
          const attempt = await reply.json();
          if (attempt.status === status) return attempt;
          await new Promise(resolve => setTimeout(resolve, 750));
        }
        throw new Error('Agent attempt did not reach ' + status);
      }
      for (const approve of [false, true]) {
        const key = randomUUID();
        const pending = await waitForAttempt(key, 'pending');
        const [policy] = await call('/me/mandates', 200);
        if (policy.reservedCents !== sale.priceCents || policy.spentCents !== 0)
          throw new Error('Pending budget mismatch');
        await call('/me/mandates/reviews/' + pending.id, 200, 'POST', { approve });
        const final = await waitForAttempt(key, approve ? 'paid' : 'denied');
        const [settled] = await call('/me/mandates', 200);
        if (final.id !== pending.id || settled.reservedCents !== 0 ||
            settled.spentCents !== (approve ? sale.priceCents : 0))
          throw new Error('Agent settlement mismatch');
      }
      await call('/me/mandates/' + grant.id, 204, 'DELETE');
      await call('/me/agents/' + agent.id, 204, 'DELETE');
      await call('/auth/logout', 204, 'POST', {});
      cookies.clear();
      const shopper = { email: randomUUID() + '@example.test', password: 'Local-' + randomUUID() };
      await call('/auth/register', 202, 'POST', { ...shopper, displayName: 'MCP demo' });
      await call('/auth/login', 204, 'POST', shopper);
      const machine = await call('/me/agents', 201, 'POST', { name: 'MCP scout' });
      for (const thresholdCents of [sale.priceCents, 0]) {
        const permission = await call('/me/agents/' + machine.id + '/mandates', 201, 'POST', {
          sku: sale.sku, category: sale.category, capCents: sale.priceCents, thresholdCents, minutes: 15
        });
        async function runClient(query, mode) {
          const client = spawn('dotnet', ['src/Dropline.Agent/bin/Debug/net10.0/Dropline.Agent.dll',
            query, String(sale.priceCents), mode], {
            windowsHide: true, stdio: ['ignore', 'pipe', 'inherit'],
            env: { ...process.env, DROPLINE_AGENT_KEY: machine.key,
              DROPLINE_MANDATE: permission.mandate, DROPLINE_DEMO_PORT: new URL(origin).port }
          });
          let output = '';
          client.stdout.setEncoding('utf8').on('data', chunk => { output += chunk; });
          const code = await new Promise((resolve, reject) => {
            client.once('error', reject);
            client.once('close', resolve);
          });
          if (code !== 0) throw new Error('MCP client failed with exit ' + code);
          return JSON.parse(output.trim().split('\n').at(-1));
        }
        if (thresholdCents) {
          await checkEditor(root, machine.key, permission.mandate, new URL(origin).port, sale);
          if (process.argv.includes('--ollama')) {
            const preview = await runClient('Please find ' + sale.sku, '--ask');
            if (preview.dropId !== sale.id || preview.orderId) throw new Error('Unexpected Ollama preview');
            console.log('Ollama local preview passed');
          }
        }
        const order = await runClient(sale.sku, '--buy');
        const policy = (await call('/me/mandates', 200)).find(m => m.id === permission.id);
        if (order.status !== (thresholdCents ? 'pending' : 'paid') ||
            policy.reservedCents !== thresholdCents || policy.spentCents !== sale.priceCents - thresholdCents)
          throw new Error('MCP settlement mismatch');
        if (thresholdCents)
          await call('/me/mandates/reviews/' + order.orderId, 200, 'POST', { approve: false });
        await call('/me/mandates/' + permission.id, 204, 'DELETE');
      }
      console.log('MCP smoke passed for owner review and automatic payment');
      console.log('HTTPS smoke passed: shopper fulfillment, agent denial, approval, settlement and revocation');
    } else {
      const code = await Promise.race([closed,workerClosed]);
      if (!stopping && code !== 0) throw new Error('API exited unexpectedly');
    }
  } finally {
    stop();
    await Promise.all([closed, workerClosed]);
    process.off('SIGINT', stop);
    process.off('SIGTERM', stop);
  }
}));
