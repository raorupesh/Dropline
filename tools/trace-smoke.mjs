import { createServer } from 'node:http';
import { randomBytes } from 'node:crypto';
import { once } from 'node:events';
import { spawn } from 'node:child_process';
import assert from 'node:assert/strict';

// Read length-delimited fields from the local OTLP protobuf fixture.
// Skip varints/fixed-width scalars. Never print or persist the received payload.
function fields(bytes, number) {
  const result = [];
  let pos = 0;
  function uint() {
    let value = 0;
    for (let i=0; i<10 && pos<bytes.length; i++) {
      const b = bytes[pos++];
      value += (b & 127) * 2 ** (7*i);
      if (b < 128) return value;
    }
    throw Error('Invalid OTLP varint');
  }
  while (pos < bytes.length) {
    const key = uint();
    switch (key & 7) {
      case 0: uint(); break;
      case 1: pos += 8; break;
      case 2: {
        const length = uint();
        if (key >>> 3 === number) result.push(bytes.subarray(pos,pos+length));
        pos += length;
        break;
      }
      case 5: pos += 4; break;
      default: throw Error('Unsupported OTLP wire type');
    }
    assert.ok(pos <= bytes.length);
  }
  return result;
}

const trace = randomBytes(16).toString('hex');
const spans = [];
const metrics = new Set();
let invalid = false;
const receiver = createServer(async (req,res) => {
  try {
    const chunks = [];
    let size = 0;
    for await (const chunk of req) {
      size += chunk.length;
      if (size > 4*1024*1024) throw Error('Oversize export');
      chunks.push(chunk);
    }
    const payload = Buffer.concat(chunks);
    if (/Bearer |dl_[a-f0-9]{64}|eyJ[a-zA-Z0-9_-]{20}|Password=|@example\.test|__Host-dropline/i.test(payload.toString()))
      throw Error('Private value in export');
    for (const resource of fields(payload,1)) {
      for (const scope of fields(resource,2)) {
        for (const item of fields(scope,2)) {
          const get = (n,encoding) => fields(item,n)[0]?.toString(encoding);
          if (req.url === '/v1/metrics') metrics.add(get(1));
          if (req.url === '/v1/traces' && get(1,'hex') === trace)
            spans.push({ name:get(5), id:get(2,'hex'), parent:get(4,'hex') });
        }
      }
    }
    res.writeHead(200,{'Content-Type':'application/x-protobuf'}).end();
  } catch {
    invalid = true;
    res.writeHead(400).end();
  }
});
receiver.listen(0,'127.0.0.1');
await once(receiver,'listening');
try {
  const env = {...process.env};
  for (const name of Object.keys(env)) if (name.startsWith('OTEL_')) delete env[name];
  const child = spawn(process.execPath,['tools/dev.mjs','--smoke'],{
    stdio:'inherit',windowsHide:true,
    env:{...env, DROPLINE_SMOKE_TRACE:trace,
      OTEL_EXPORTER_OTLP_ENDPOINT:'http://127.0.0.1:'+receiver.address().port,
      OTEL_EXPORTER_OTLP_PROTOCOL:'http/protobuf', OTEL_BSP_SCHEDULE_DELAY:'200',
      OTEL_METRIC_EXPORT_INTERVAL:'500', Logging__LogLevel__Default:'Error'}
  });
  const [code] = await once(child,'close');
  assert.equal(code,0);
  assert.ok(!invalid,'Invalid export or synthetic credential marker');
  const checkout = spans.find(s=>s.name==='/api/v1/checkout');
  assert.ok(checkout?.id,'Missing checkout span');
  for (const suffix of ['/queue/join','/reservations'])
    assert.ok(spans.some(s=>s.name.endsWith(suffix)), 'Missing '+suffix);
  for (const name of ['payment.settle','delivery.consume'])
    assert.ok(spans.some(s=>s.name===name && s.parent===checkout.id),'Missing correlated '+name);
  for (const metric of ['dropline.request.duration','dropline.worker.processed'])
    assert.ok(metrics.has(metric),'Missing '+metric);
  console.log('OTLP verified: queue, reservation, checkout, settlement, delivery and both metrics');
} finally {
  receiver.closeAllConnections();
  receiver.close();
}
