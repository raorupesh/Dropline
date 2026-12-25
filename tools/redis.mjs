import { spawn } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { existsSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { createServer, createConnection } from 'node:net';
import { once } from 'node:events';
import { setTimeout as sleep } from 'node:timers/promises';

const win = fileURLToPath(new URL('../.local/redis-win/Redis-8.12.2-Windows-x64-msys2/redis-server.exe', import.meta.url));
const executable = process.env.DROPLINE_REDIS_EXECUTABLE ||
  (process.platform === 'win32' && existsSync(win) ? win : 'redis-server');

async function freePort() {
  const listener = createServer();
  listener.listen(0, '127.0.0.1');
  await once(listener, 'listening');
  const port = listener.address().port;
  await new Promise(resolve => listener.close(resolve));
  return port;
}

function ping(port, password) {
  return new Promise(resolve => {
    const socket = createConnection(port, '127.0.0.1');
    const finish = ok => { socket.destroy(); resolve(ok); };
    socket.setTimeout(500, () => finish(false));
    socket.on('error', () => finish(false));
    socket.on('connect', () => socket.write(`AUTH ${password}\r\nPING\r\n`));
    let reply = '';
    socket.on('data', chunk => {
      reply += chunk;
      if (reply.includes('+PONG')) finish(true);
      if (reply.includes('-ERR')) finish(false);
    });
    socket.on('close', () => finish(false));
  });
}

// Generate a disposable secret and pass it on stdin, never on the command line.
export async function withRedis(run) {
  const port = await freePort();
  const password = randomBytes(32).toString('hex');
  const child = spawn(executable, ['-'], { windowsHide: true, stdio: ['pipe', 'ignore', 'ignore'] });
  let failure;
  const done = new Promise(resolve => {
    child.once('error', e => { failure = e; resolve(); });
    child.once('close', resolve);
  });
  child.stdin.on('error', e => { failure = e; });
  child.stdin.end(`bind 127.0.0.1
port ${port}
protected-mode yes
requirepass ${password}
save ""
appendonly no
`);
  try {
    for (let n = 0; n < 100; n++) {
      if (failure) throw failure;
      if (child.exitCode !== null) throw new Error('Local Redis exited during startup');
      if (await ping(port, password)) {
        const interrupt = async () => {
          if (child.exitCode === null && child.signalCode === null) child.kill();
          await done;
        };
        return await run(`127.0.0.1:${port},password=${password},abortConnect=false,connectTimeout=1500,asyncTimeout=2500`, interrupt);
      }
      await sleep(100);
    }
    throw new Error('Redis did not become ready');
  } finally {
    if (child.exitCode === null && child.pid) child.kill();
    await done;
  }
}
