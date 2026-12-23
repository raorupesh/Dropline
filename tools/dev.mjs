import { spawn, execFileSync } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { withDatabase } from '../tests/ReservationRace/database.mjs';

const root = fileURLToPath(new URL('../', import.meta.url));
const origin = 'https://localhost:7186';
const smoke = process.argv.includes('--smoke');

await withDatabase(async ({ port, password }) => {
  const api = randomUUID().replaceAll('-', '');
  execFileSync('dotnet', ['tools/Dropline.Local/bin/Debug/net10.0/Dropline.Local.dll'], {
    cwd: root, stdio: 'inherit', windowsHide: true,
    env: { ...process.env, DROPLINE_LOCAL_PORT: String(port),
      DROPLINE_LOCAL_ADMIN: password, DROPLINE_LOCAL_API: api }
  });

  // The API receives only its restricted database connection.
  const child = spawn('dotnet', ['src/Dropline.Api/bin/Debug/net10.0/Dropline.Api.dll',
    '--urls', origin], {
    cwd: root, stdio: 'inherit', windowsHide: true,
    env: { ...process.env, ASPNETCORE_ENVIRONMENT: 'Development',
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
      console.log('HTTPS smoke passed: ready, antiforgery, protected profile');
    } else {
      const code = await closed;
      if (!stopping && code !== 0) throw new Error('API exited unexpectedly');
    }
  } finally {
    stop();
    await closed;
    process.off('SIGINT', stop);
    process.off('SIGTERM', stop);
  }
});
