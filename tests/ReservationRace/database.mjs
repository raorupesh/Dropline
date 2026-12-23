import { execFileSync } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { existsSync } from 'node:fs';
import { mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import EmbeddedPostgres from 'embedded-postgres';

// Only manage clusters created in this invocation's unique scratch directory.
export async function withDatabase(run) {
  const password = randomUUID();
  const port = 52000 + Math.floor(Math.random() * 10000);
  const scratch = await mkdtemp(join(tmpdir(), 'dropline-test-'));
  const data = join(scratch, 'data');
  const flags = ['-c', 'io_method=sync', '-c', 'listen_addresses=127.0.0.1'];
  const server = new EmbeddedPostgres({
    databaseDir: data, port, user: 'postgres', password, persistent: true,
    authMethod: 'scram-sha-256', postgresFlags: flags, onLog: () => {}
  });

  let control;
  try {
    await server.initialise();
    if (process.platform === 'win32' && process.arch === 'x64') {
      // The wrapper uses taskkill on Windows. Use PostgreSQL's native
      // start/stop pair instead, with bounded waits and no shell.
      const { pg_ctl } = await import('@embedded-postgres/windows-x64');
      control = (...args) => execFileSync(pg_ctl, ['-D', data, '-w', '-t', '60', ...args],
        // Do not leave a Node pipe open in the long-lived database child.
        { windowsHide: true, stdio: 'ignore', timeout: 70000 });
      control('start', '-l', join(scratch, 'postgres.log'), '-o', ['-p', port, ...flags].join(' '));
    } else {
      await server.start();
    }
    await run({ port, password });
  } finally {
    if (control) {
      if (existsSync(join(data, 'postmaster.pid'))) control('stop', '-m', 'fast');
    } else {
      await server.stop();
    }
    // Leave the data intact if shutdown failed.
    await rm(scratch, { recursive: true, maxRetries: 10, retryDelay: 200 });
  }
}
