import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { readFile, mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import EmbeddedPostgres from 'embedded-postgres';
import pg from 'pg';

const password = randomUUID();
const port = 52000 + Math.floor(Math.random() * 10000);
const scratch = await mkdtemp(join(tmpdir(), 'dropline-'));
const server = new EmbeddedPostgres({
  databaseDir: join(scratch, 'data'),
  port, user: 'postgres', password, persistent: true,
  authMethod: 'scram-sha-256',
  // Avoid orphaned PostgreSQL 18 I/O workers holding Windows handles open.
  postgresFlags: ['-c', 'io_method=sync'],
  onLog: () => {}
});
const pool = new pg.Pool({
  host: '127.0.0.1', port, user: 'postgres', database: 'postgres', password, max: 32
});
const query = (sql, ...params) => pool.query(sql, params);
const reserve = async (drop, buyer) =>
  (await query('SELECT reserve_one($1,$2) AS id', drop, buyer)).rows[0].id;

await server.initialise();
await server.start();
try {
  await query(await readFile(new URL('../../src/Dropline.Infrastructure/Sql/001_reservations.sql', import.meta.url), 'utf8'));
  for (let round = 1; round <= 20; round++) {
    const drop = randomUUID();
    await query("INSERT INTO drops(id,sku,opens_at,closes_at,price_cents,currency,total) VALUES ($1,'shoe',now(),now()+interval '1 hour',9900,'USD',10)", drop);
    const buyer = randomUUID();
    const duplicates = await Promise.all(Array.from({length: 32}, () => reserve(drop, buyer)));
    const [hold] = duplicates.filter(Boolean);
    assert.equal(duplicates.filter(Boolean).length, 1);
    await query("UPDATE reservations SET expires_at=now() WHERE id=$1", hold);
    const releases = await Promise.all([1,2].map(() => query('SELECT expire_one($1) AS ok', hold)));
    assert.equal(releases.filter(r => r.rows[0].ok).length, 1);
    const attempts = await Promise.all(Array.from({length: 1000}, (_, i) => reserve(drop, i ? randomUUID() : buyer)));
    assert.equal(attempts.filter(Boolean).length, 10);
    const result = await query("SELECT held,sold,(SELECT count(DISTINCT customer_id)::int FROM reservations WHERE drop_id=$1 AND state='held') AS buyers FROM drops WHERE id=$1", drop);
    assert.deepEqual(result.rows[0], {held:10, sold:0, buyers:10});
    console.log('PASS round', round);
  }
} finally {
  await pool.end();
  await server.stop();
  // Windows can retain a directory handle briefly after pg_ctl exits.
  await rm(scratch, { recursive: true, maxRetries: 10, retryDelay: 200 });
}
