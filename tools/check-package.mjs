import { readdirSync, statSync, lstatSync } from 'node:fs';
import { join } from 'node:path';
import assert from 'node:assert/strict';

const root = process.argv[2];
assert.ok(root, 'Pass a freshly published package directory');
assert.deepEqual(readdirSync(root).sort(), ['api','worker']);
for (const entry of readdirSync(root, { recursive: true })) {
  const info = lstatSync(join(root, entry));
  assert.ok(!info.isSymbolicLink(), 'Unexpected package link');
  if (info.isFile()) {
    assert.ok(!/(^|[\\/])\.|\.(pem|pfx|key|log|tfstate|tfvars|env|sql)$|secrets\.json|appsettings\..*\.json$/i.test(entry),
      'Private or unexpected file in package');
  }
}
for (const [dir, project] of [['api','Api'],['worker','Worker']]) {
  for (const suffix of ['dll','deps.json','runtimeconfig.json']) {
    assert.ok(statSync(join(root,dir,'Dropline.'+project+'.'+suffix)).size > 0);
  }
}
console.log('Verified API and worker package layout');
