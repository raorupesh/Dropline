// Check the recorded measurements without running any services.
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';

const dir = new URL('./results/',import.meta.url);
const seen = new Set();
for (const name of readdirSync(dir).filter(f=>f.endsWith('.json'))) {
  const run=JSON.parse(readFileSync(new URL(name,dir),'utf8'));
  for (const field of ['cpu','logical','ramGiB','hostname','username','homeDir'])
    assert.ok(!Object.hasOwn(run,field), 'Remove machine metadata from '+name+' ('+field+')');
  assert.ok(Date.parse(run.finished)>Date.parse(run.started));
  for (const key of ['baseline','catalog','retries']) {
    const sample=run[key];
    if (!sample) continue;
    seen.add(key);
    const {metrics,count,rate,ms}=sample;
    assert.equal(metrics.http_reqs.values.count,count);
    assert.equal(metrics.checks.values.passes,count);
    assert.equal(metrics.checks.values.fails,0);
    assert.equal(metrics.http_req_failed.values.rate,0);
    assert.equal(sample.errors,0);
    assert.equal(sample.dropped,0);
    assert.equal(metrics.dropped_iterations?.values.count ?? 0,0);
    assert.deepEqual(ms,metrics.http_req_duration.values);
    assert.ok(count>0 && rate>0 && ms.med<=ms['p(95)'] && ms['p(95)']<=ms['p(99)'] && ms['p(99)']<=ms.max);
    console.log(name,key,count,rate.toFixed(2),ms.med.toFixed(2),ms['p(95)'].toFixed(2),ms['p(99)'].toFixed(2));
  }
  if (run.retries || run.rankCheck) assert.equal(run.inventoryDrift,0);
  if (run.retries) {
    assert.equal(run.retries.count,50);
    assert.equal(run.recovery.pendingAtRestart,4);
    assert.equal(run.recovery.backlog,2);
    assert.equal(run.redisOffline.reservationStatus,503);
  }
  if (run.rankCheck) {
    assert.deepEqual(run.rankCheck.admitted,[1,2,3,4,5]);
    assert.deepEqual(run.rankCheck.agentRanks,[2,5,9]);
    assert.equal(run.rankCheck.entrants,10);
  }
  const scenarios=run.retries ? [['humans',10],['afterReplay',10],['mixed',10,3],
    ['recovery',2,0,2],['redisOffline',1],['rejoined',2]] : [];
  if (run.rankCheck) scenarios.push(['rankCheck',5,2]);
  for (const [key,paid,agents=0,declined=0] of scenarios) {
    seen.add(key);
    const s=run[key];
    assert.ok(s.sold<=s.total);
    assert.equal(s.held,0);
    assert.equal(s.unfinished,0);
    assert.equal(s.orders,paid+declined);
    assert.equal(s.delegated,agents);
    assert.equal(s.declined,declined);
    for (const field of ['paid','sold','captures','fulfilled']) assert.equal(s[field],paid);
  }
}
assert.equal(seen.size,10);
console.log('Verified all ten measurement groups.');
