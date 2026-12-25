import http from 'k6/http';
import { check } from 'k6';

const base = 'https://localhost:7196/api/v1';
const mode = __ENV.DROP_MODE;
const profile = {
  baseline: { executor: 'constant-arrival-rate', rate: 5, timeUnit: '1s', duration: '5s', preAllocatedVUs: 3, maxVUs: 8 },
  catalog: { executor: 'ramping-arrival-rate', startRate: 10, timeUnit: '1s',
    stages: [{ target: 50, duration: '30s' }, { target: 50, duration: '30s' }],
    preAllocatedVUs: 8, maxVUs: 20 },
  retries: { executor: 'shared-iterations', vus: 10, iterations: 50, maxDuration: '30s' }
};
export const options = {
  scenarios: { traffic: profile[mode] },
  summaryTrendStats: ['med', 'p(95)', 'p(99)', 'max'],
  thresholds: { checks: ['rate==1'], http_req_failed: ['rate==0'] }
};

export default function () {
  const params = { redirects: 0, timeout: '10s' };
  if (mode === 'retries') {
    const { headers, body, order } = JSON.parse(__ENV.DROP_RETRY);
    const result = http.post(base + '/checkout', JSON.stringify(body), { ...params, headers });
    check(result, { 'same accepted order': r => r.status === 202 && r.json('id') === order });
  } else {
    const result = http.get(base + '/drops', params);
    check(result, { 'seeded catalog': r => r.status === 200 && r.json().some(d => d.sku === 'TIDE-02') });
  }
}

export function handleSummary(data) {
  return { stdout: JSON.stringify(data.metrics) };
}
