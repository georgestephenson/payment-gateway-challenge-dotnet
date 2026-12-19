// Load tests for the payment gateway. Also generates traffic for the alert demo.
// SCENARIO picks one: smoke (default), load or alert-demo.
import http from 'k6/http';
import { check } from 'k6';
import { Counter } from 'k6/metrics';

const url = `${__ENV.BASE_URL || 'http://localhost:5067'}/api/payments`;
const name = __ENV.SCENARIO || 'smoke';

// A 409 is the right answer to a duplicate, so k6 shouldn't count it as a failed request.
http.setResponseCallback(http.expectedStatuses(200, 201, 409));

const duplicatePayments = new Counter('duplicate_payments');

const scenarios = {
  smoke: {
    exec: 'payments',
    executor: 'constant-arrival-rate',
    rate: 10,
    duration: '30s',
    preAllocatedVUs: 20,
  },
  load: {
    exec: 'payments',
    executor: 'ramping-arrival-rate',
    preAllocatedVUs: 200,
    stages: [
      { target: 100, duration: '45s' },
      { target: 100, duration: '90s' },
      { target: 0, duration: '45s' },
    ],
  },
  'alert-demo': {
    exec: 'failingBank',
    executor: 'constant-arrival-rate',
    rate: 5,
    duration: '5m',
    preAllocatedVUs: 20,
  },
};

// The alert demo has no thresholds, because its failures are the point.
const thresholds = {
  checks: ['rate==1'],
  duplicate_payments: ['count==0'],
  http_req_duration: ['p(99)<1000'],
};

export const options = {
  scenarios: { [name]: scenarios[name] },
  thresholds: name === 'alert-demo' ? {} : thresholds,
};

function request(lastDigit, key) {
  const body = {
    card_number: `222240534324887${lastDigit}`,
    expiry_month: 12,
    expiry_year: new Date().getFullYear() + 2,
    currency: ['GBP', 'USD', 'EUR'][__ITER % 3],
    amount: 1000 + (__ITER % 1000),
    cvv: '123',
  };
  const headers = { 'Content-Type': 'application/json', 'Idempotency-Key': key };
  return { method: 'POST', url, body: JSON.stringify(body), params: { headers } };
}

function newKey() {
  return `k6-${Date.now()}-${__VU}-${__ITER}-${Math.random()}`;
}

// Sends each payment three times at once with the same key. Only one payment may be created.
// Cards never end in 0 here: those failures would open the circuit breaker and make the bank look fast.
export function payments() {
  const payment = request(1 + (__ITER % 9), newKey());
  const responses = http.batch([payment, payment, payment]);
  const created = responses.filter((response) => response.status === 201);
  const ids = new Set(created.map((response) => response.json('id')));

  check(responses, {
    'every response is 201 or 409': (all) => all.every(({ status }) => status === 201 || status === 409),
    'at least one payment is created': () => created.length > 0,
  });
  duplicatePayments.add(Math.max(0, ids.size - 1));

  if (created.length > 0) {
    const found = http.get(`${url}/${created[0].json('id')}`, { tags: { name: 'GET payment' } });
    check(found, { 'the payment can be retrieved': (response) => response.status === 200 });
  }
}

// Three in ten cards end in 0, which the simulator answers with a 503. Four in ten are declined.
export function failingBank() {
  const lastDigit = [0, 0, 0, 2, 4, 6, 8, 1, 3, 5][Math.floor(Math.random() * 10)];
  const payment = request(lastDigit, newKey());
  http.post(payment.url, payment.body, payment.params);
}
