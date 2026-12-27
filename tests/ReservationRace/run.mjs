import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import pg from 'pg';
import { withDatabase } from './database.mjs';

await withDatabase(async ({ port, password }) => {
  const pool = new pg.Pool({
    host: '127.0.0.1', port, user: 'postgres', database: 'postgres', password, max: 32
  });
  // pg-pool can resolve end() before the individual client sockets close.
  // Keep the embedded server alive until each client has emitted its end event.
  const closed = [];
  pool.on('connect', client => {
    closed.push(new Promise(resolve => client.once('end', resolve)));
  });
  const query = (sql, ...params) => pool.query(sql, params);
  const reserve = async (drop, buyer) =>
    (await query('SELECT reserve_one($1,$2) AS id', drop, buyer)).rows[0].id;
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
    await Promise.all(closed);
  }
});
