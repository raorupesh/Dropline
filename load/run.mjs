import { spawn, execFileSync } from 'node:child_process';
import { once } from 'node:events';
import { randomUUID } from 'node:crypto';
import { createRequire } from 'node:module';
import { setTimeout as sleep } from 'node:timers/promises';
import { mkdirSync, writeFileSync } from 'node:fs';
import { cpus, totalmem } from 'node:os';
import assert from 'node:assert/strict';
import { withDatabase } from '../tests/ReservationRace/database.mjs';
import { withRedis } from '../tools/redis.mjs';

const { Client } = createRequire(new URL('../tests/ReservationRace/package.json', import.meta.url))('pg');
const origin = 'https://localhost:7196';
const k6 = process.env.K6_BIN || 'k6';
const report = { started: new Date().toISOString(), cpu: cpus()[0].model, logical: cpus().length,
  ramGiB: +(totalmem()/2**30).toFixed(2), k6: execFileSync(k6,['version'],{encoding:'utf8'}).trim() };
const env = { ...process.env, Logging__LogLevel__Default: 'Error' };
const started = Date.now();
function record(label, data) {
  report[label] = data;
  console.log(Math.round((Date.now()-started)/1000),label,JSON.stringify(data).slice(0,300));
}
async function until(fn, seconds=45) {
  const end = Date.now()+seconds*1000;
  do {
    const result = await fn();
    if (result) return result;
    await sleep(500);
  } while (Date.now()<end);
  throw Error('Timed out waiting for '+fn.toString().slice(0,70));
}
async function traffic(mode, retry) {
  const out = execFileSync(k6,['run','--quiet','--no-usage-report','--address=','load/traffic.js'],{
    env:{...env, DROP_MODE:mode, DROP_RETRY:JSON.stringify(retry || {})},
    timeout:120000, windowsHide:true, encoding:'utf8', stdio:['ignore','pipe','inherit']
  });
  const metrics = JSON.parse(out);
  const values = name => metrics[name]?.values ?? metrics[name];
  const requests = values('http_reqs');
  assert.ok(requests.count>0);
  record(mode,{count:requests.count, rate:requests.rate, ms:values('http_req_duration'),
    errors:values('http_req_failed').passes, dropped:values('dropped_iterations')?.count ?? 0});
  report[mode].metrics = metrics;
}
function browser() {
  const cookies = new Map();
  async function call(path, expected=200, body, key) {
    const headers = {};
    if (body) {
      headers['Content-Type']='application/json';
      headers['X-CSRF-TOKEN']=(await call('/auth/csrf')).token;
    }
    if (key) headers['Idempotency-Key']=key;
    headers.Cookie=[...cookies.values()].join('; ');
    const response = await fetch(origin+'/api/v1'+path, {
      method:body?'POST':'GET', headers, body:JSON.stringify(body),redirect:'error',signal:AbortSignal.timeout(15000)
    });
    for (const item of response.headers.getSetCookie()) cookies.set(item.split('=')[0],item.split(';')[0]);
    if (response.status!==expected) throw Error(path+' returned '+response.status+' expected '+expected);
    const text = await response.text();
    if (path==='/checkout') return {headers,body,order:JSON.parse(text).id};
    return text ? JSON.parse(text) : null;
  }
  return call;
}
async function hold(call,id) {
  const path='/drops/'+id;
  await call(path+'/queue/join',200,{});
  await until(async()=> (await call(path+'/queue')).state==='admitted',20);
  const {admissionToken}=await call(path+'/admission',200,{});
  return (await call(path+'/reservations',201,{admissionToken},randomUUID())).id;
}
const checkout = (call,reservationId,decline=false) => call('/checkout',202,
  {reservationId,paymentMethod:decline?'demo_decline':'demo_success'},randomUUID());

await withDatabase(async ({port,password}) => withRedis(async (queue,interrupt) => {
  const api=randomUUID().replaceAll('-',''), worker=randomUUID().replaceAll('-','');
  execFileSync('dotnet',['tools/Dropline.Local/bin/Debug/net10.0/Dropline.Local.dll'],{
    env:{...env,DROPLINE_LOCAL_PORT:String(port),DROPLINE_LOCAL_ADMIN:password,
      DROPLINE_LOCAL_API:api,DROPLINE_LOCAL_WORKER:worker},windowsHide:true});
  const db=new Client({host:'127.0.0.1',port,database:'postgres',user:'postgres',password});
  await db.connect();
  const one=async(sql,...args)=>(await db.query(sql,args)).rows[0];
  const children=new Set();
  function launch(name,settings,args=[]) {
    const child=spawn('dotnet',['src/Dropline.'+name+'/bin/Debug/net10.0/Dropline.'+name+'.dll',...args],
      {env:{...env,ConnectionStrings__queue:queue,...settings},windowsHide:true,stdio:'inherit'});
    children.add(child);
    const done=once(child,'close').then(()=>children.delete(child));
    child.stop=async()=>{if(children.has(child))child.kill();await done;};
    return child;
  }
  const conn='Host=127.0.0.1;Port='+port+';Database=postgres;Username=dropline_';
  const startWorker=()=>launch('Worker',{ConnectionStrings__worker:conn+'worker;Password='+worker});
  async function startApi() {
    const child=launch('Api',{ASPNETCORE_ENVIRONMENT:'Development',
      ConnectionStrings__reservations:conn+'api;Password='+api},['--urls',origin]);
    await until(async()=>{
      if(!children.has(child))throw Error('API exited');
      try {return (await fetch(origin+'/health/ready',{signal:AbortSignal.timeout(2000)})).ok;}
      catch {return false;}
    });
    return child;
  }
  try {
    let server=await startApi();
    let jobs=startWorker();
    if (!process.argv.includes('--flows-only') && !process.argv.includes('--rank-only')) {
      await traffic('baseline');
      await traffic('catalog');
    }
    // Registration is limited to five per API process. Prepare two batches before measuring.
    const people=Array.from({length:10},()=>({email:randomUUID()+'@example.test',password:'Local-'+randomUUID()}));
    for (const batch of [people.slice(0,5),people.slice(5)]) {
      for (const p of batch) await browser()('/auth/register',202,{...p,displayName:'Demo'});
      await server.stop();
      server=await startApi();
    }
    const users=[];
    for (const p of people) {
      const call=browser();
      await call('/auth/login',204,p);
      users.push(call);
    }
    async function sale(sku,units) {
      await db.query("INSERT INTO products(sku,name,category) VALUES ($1,$1,'footwear')",[sku]);
      const {id}=await one("INSERT INTO drops(id,sku,opens_at,closes_at,price_cents,currency,total) VALUES(gen_random_uuid(),$1,now()-interval '1 minute',now()+interval '30 minutes',5000,'USD',$2) RETURNING id",sku,units);
      await sleep(2200);
      return id;
    }
    async function reconcile(id,paid,declined=0) {
      const state=async()=>one(`SELECT d.total,d.held,d.sold,count(o.id)::int AS orders,
        count(*) FILTER(WHERE o.status='paid')::int AS paid,
        count(*) FILTER(WHERE o.status='declined')::int AS declined,
        count(*) FILTER(WHERE p.captured)::int AS captures,
        count(f.order_id)::int AS fulfilled,
        count(*) FILTER(WHERE r.state IN ('held','paying'))::int AS unfinished,
        count(t.id)::int AS delegated
        FROM drops d LEFT JOIN reservations r ON r.drop_id=d.id
        LEFT JOIN orders o ON o.reservation_id=r.id LEFT JOIN demo_payments p ON p.order_id=o.id
        LEFT JOIN fulfillments f ON f.order_id=o.id LEFT JOIN delegations t ON t.reservation_id=r.id
        WHERE d.id=$1 GROUP BY d.id`,id);
      const s=await until(async()=>{
        const row=await state();
        return row.fulfilled>=paid && row.declined>=declined && row;
      });
      assert.ok(s.sold<=s.total);
      assert.equal(s.held+s.unfinished,0);
      assert.equal(s.orders,paid+declined);
      assert.equal(s.declined,declined);
      for (const field of ['sold','paid','captures','fulfilled']) assert.equal(s[field],paid);
      return s;
    }
    async function agent(call,sku) {
      const a=await call('/me/agents',201,{name:'Load scout'});
      const permission=await call('/me/agents/'+a.id+'/mandates',201,
        {category:'footwear',sku,capCents:5000,thresholdCents:0,minutes:15});
      return async()=>{
        const child=spawn('dotnet',['src/Dropline.Agent/bin/Debug/net10.0/Dropline.Agent.dll',sku,'5000','--buy'],{
          windowsHide:true,stdio:['ignore','pipe','inherit'],timeout:105000,
          env:{...env,DROPLINE_AGENT_KEY:a.key,DROPLINE_MANDATE:permission.mandate,DROPLINE_DEMO_PORT:'7196'}});
        let output='';
        child.stdout.on('data',c=>{output+=c;});
        const [code]=await once(child,'close');
        assert.equal(code,0);
        assert.equal(JSON.parse(output.trim().split('\n').at(-1)).status,'paid');
        const policy=(await call('/me/mandates')).find(m=>m.id===permission.id);
        assert.equal(policy.spentCents,5000);
        assert.equal(policy.reservedCents,0);
      };
    }
    if (process.argv.includes('--rank-only')) {
      // Freeze admissions while recording ranks. Use the same delegated API as MCP.
      const contest=await sale('LOAD-RANK',5);
      await jobs.stop();
      const entries=[];
      for(const [index,call] of users.entries()) {
        const delegated=[1,4,8].includes(index);
        let position, buy, status;
        if(delegated) {
          const a=await call('/me/agents',201,{name:'Rank scout'});
          const {mandate}=await call('/me/agents/'+a.id+'/mandates',201,
            {category:'footwear',sku:'LOAD-RANK',capCents:5000,thresholdCents:0,minutes:15});
          async function step(action,target) {
            const response=await fetch(origin+'/api/v1/agent/tools/'+action,{
              method:'POST',redirect:'error',signal:AbortSignal.timeout(10000),
              headers:{Authorization:'Bearer '+a.key,'Content-Type':'application/json'},
              body:JSON.stringify({mandate,target,quantity:1,requestId:randomUUID()})});
            assert.ok(response.ok,action+' returned '+response.status);
            return response.json();
          }
          status=()=>step('join',contest);
          position=(await status()).position;
          buy=async()=>{
            await until(async()=> (await step('join',contest)).state==='admitted',10);
            const hold=await step('reserve',contest);
            await step('checkout',hold.holdId);
          };
        } else {
          status=()=>call('/drops/'+contest+'/queue');
          position=(await call('/drops/'+contest+'/queue/join',200,{})).position;
          buy=async()=>checkout(call,await hold(call,contest));
        }
        assert.equal(position,index+1);
        entries.push({position,delegated,buy,status});
      }
      jobs=startWorker();
      await until(async()=> (await entries[0].status()).state==='admitted',15);
      const states=await Promise.all(entries.map(e=>e.status()));
      const admitted=entries.filter((e,i)=>states[i].state==='admitted').map(e=>e.position);
      assert.deepEqual(admitted,[1,2,3,4,5]);
      assert.deepEqual(states.slice(5).map(s=>s.position),[1,2,3,4,5]);
      await Promise.all(entries.slice(0,5).map(e=>e.buy()));
      const outcomes=await reconcile(contest,5);
      assert.equal(outcomes.delegated,2);
      record('rankCheck',{...outcomes,admitted,agentRanks:[2,5,9],entrants:10});
    } else {
      const human=await sale('LOAD-HUMAN',10);
      const h0=Date.now();
      const orders=await Promise.all(users.map(async call=>checkout(call,await hold(call,human))));
      record('humans',{...await reconcile(human,10),elapsedMs:Date.now()-h0});
      await traffic('retries',orders[0]);
      assert.equal(report.retries.count,50);
      record('afterReplay',await reconcile(human,10));

      const mixed=await sale('LOAD-MIXED',10);
      const agents=await Promise.all(users.slice(7).map(call=>agent(call,'LOAD-MIXED')));
      const m0=Date.now();
      const attempts=await Promise.allSettled([...agents.map(run=>run()),
        ...users.slice(0,7).map(async call=>checkout(call,await hold(call,mixed)))]);
      for(const result of attempts) if(result.status==='rejected')throw result.reason;
      const mix=await reconcile(mixed,10);
      assert.equal(mix.delegated,3);
      record('mixed',{...mix,elapsedMs:Date.now()-m0});

      const fault=await sale('LOAD-FAULT',4);
      const holds=await Promise.all(users.slice(0,4).map(call=>hold(call,fault)));
      await jobs.stop();
      await Promise.all(holds.map((h,i)=>checkout(users[i],h,i%2===1)));
      await server.stop();
      const pending=await one("SELECT count(*)::int AS n FROM orders WHERE status='processing'");
      assert.equal(pending.n,4);
      await sleep(3000);
      server=await startApi();
      // Block only the local delivery handoff. Settlement runs on its own connection.
      await db.query('BEGIN');
      await db.query('LOCK TABLE local_delivery IN ACCESS EXCLUSIVE MODE');
      let backlog;
      try {
        jobs=startWorker();
        backlog=await until(async()=>{
          const {n}=await one("SELECT count(*)::int AS n FROM paid_outbox WHERE sent_at IS NULL");
          return n===2 && n;
        });
      } finally {await db.query('ROLLBACK');}
      const drain=Date.now();
      record('recovery',{...await reconcile(fault,2,2),pendingAtRestart:pending.n,backlog,drainMs:Date.now()-drain});

      const outage=await sale('LOAD-OUTAGE',2);
      const ready=await hold(users[0],outage);
      const path='/drops/'+outage;
      await users[1](path+'/queue/join',200,{});
      await until(async()=> (await users[1](path+'/queue')).state==='admitted');
      const {admissionToken}=await users[1](path+'/admission',200,{});
      await interrupt();
      await users[1](path+'/reservations',503,{admissionToken},randomUUID());
      await checkout(users[0],ready);
      record('redisOffline',{...await reconcile(outage,1),reservationStatus:503});
      await server.stop();
      await jobs.stop();
      await withRedis(async fresh=>{
        queue=fresh;
        server=await startApi();
        jobs=startWorker();
        await sleep(2500);
        await checkout(users[1],await hold(users[1],outage));
        record('rejoined',await reconcile(outage,2));
        await jobs.stop();
        await server.stop();
      });
    }
    const {drift}=await one('SELECT count(*)::int AS drift FROM inventory_drift');
    assert.equal(drift,0);
    record('inventoryDrift',drift);
    report.finished=new Date().toISOString();
    mkdirSync('load/results',{recursive:true});
    writeFileSync('load/results/'+report.started.replace(/[:.]/g,'-')+'.json',JSON.stringify(report,null,2)+'\n');
  } finally {
    await db.end();
    await Promise.all([...children].map(c=>c.stop()));
  }
}));
