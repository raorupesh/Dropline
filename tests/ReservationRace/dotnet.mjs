import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { withDatabase } from './database.mjs';
import { withRedis } from '../../tools/redis.mjs';

await withRedis(queue => withDatabase(async ({ port, password }) => {
  const child = spawn('dotnet', ['test', 'tests/Dropline.IntegrationTests', '--no-build'], {
    cwd: fileURLToPath(new URL('../../', import.meta.url)),
    env: { ...process.env, DROPLINE_TEST_PORT: String(port), DROPLINE_TEST_PASSWORD: password,
      ConnectionStrings__queue: queue },
    stdio: 'inherit'
  });
  process.exitCode = await new Promise((resolve, reject) => {
    child.once('error', reject);
    child.once('close', code => resolve(code ?? 1));
  });
}));
