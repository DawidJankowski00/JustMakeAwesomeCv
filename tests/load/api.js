// A light load test of the API (k6): signed-in users reading their pipeline, syncing and adding offers.
// Runs against a local API in the Development environment, which issues sign-in tokens (see README.md).
import http from 'k6/http';
import { check, group } from 'k6';

const baseUrl = (__ENV.API_URL || 'http://localhost:5080').replace(/\/$/, '');
const users = Number(__ENV.USERS || 20);
const seedOffers = Number(__ENV.SEED_OFFERS || 50);
const stages = ['Saved', 'Applied', 'HrContact', 'TechnicalInterview', 'Rejected'];

export const options = {
  scenarios: {
    pipeline: {
      executor: 'ramping-vus',
      startVUs: 0,
      stages: [
        { duration: '30s', target: users },
        { duration: __ENV.DURATION || '2m', target: users },
        { duration: '15s', target: 0 },
      ],
    },
  },
  thresholds: {
    http_req_failed: ['rate<0.01'],
    'http_req_duration{kind:read}': ['p(95)<300'],
    'http_req_duration{kind:write}': ['p(95)<500'],
    'http_req_duration{kind:sync}': ['p(95)<500'],
  },
};

function uuid() {
  const hex = [...Array(32)].map(() => Math.floor(Math.random() * 16).toString(16));
  hex[12] = '4';
  hex[16] = ((parseInt(hex[16], 16) & 0x3) | 0x8).toString(16);
  const s = hex.join('');
  return `${s.slice(0, 8)}-${s.slice(8, 12)}-${s.slice(12, 16)}-${s.slice(16, 20)}-${s.slice(20)}`;
}

function json(token, kind) {
  return {
    headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
    tags: { kind },
  };
}

function newOffer(n) {
  return {
    url: `https://jobs.example.test/load/${uuid()}`,
    title: `Backend developer ${n}`,
    company: `Company ${n % 17}`,
    location: 'Warsaw',
    workMode: n % 2 === 0 ? 'Remote' : 'Hybrid',
    salaryMin: 15000 + (n % 10) * 1000,
    salaryMax: 22000 + (n % 10) * 1000,
    salaryCurrency: 'PLN',
    descriptionText: 'C#, .NET, SQL Server, Azure. '.repeat(40),
    stage: stages[n % stages.length],
    source: 'Api',
  };
}

// One account per virtual user, each with a pipeline of offers, so reads have something to page through.
export function setup() {
  const tokens = [];
  for (let i = 0; i < users; i++) {
    const res = http.post(
      `${baseUrl}/api/v1/dev/token`,
      JSON.stringify({ email: `load-${i}@example.test`, name: `Load ${i}` }),
      { headers: { 'Content-Type': 'application/json' } },
    );
    if (res.status !== 200) {
      throw new Error(
        `No development token (${res.status}): is the API running in Development at ${baseUrl}?`,
      );
    }
    const token = res.json('accessToken');
    tokens.push(token);

    const existing = http.get(`${baseUrl}/api/v1/offers?limit=1`, json(token, 'setup'));
    if (existing.json('items').length === 0) {
      const batch = [...Array(seedOffers)].map((_, n) => [
        'POST',
        `${baseUrl}/api/v1/offers`,
        JSON.stringify(newOffer(n)),
        json(token, 'setup'),
      ]);
      http.batch(batch);
    }
  }
  return { tokens };
}

export default function ({ tokens }) {
  const token = tokens[(__VU - 1) % tokens.length];
  const roll = Math.random();

  if (roll < 0.6) {
    group('read the pipeline', () => {
      const list = http.get(
        `${baseUrl}/api/v1/offers?limit=50&sort=updated&dir=desc`,
        json(token, 'read'),
      );
      check(list, { 'list 200': (r) => r.status === 200 });
      const items = list.status === 200 ? list.json('items') : [];
      if (items.length > 0) {
        const id = items[Math.floor(Math.random() * items.length)].id;
        check(http.get(`${baseUrl}/api/v1/offers/${id}`, json(token, 'read')), {
          'offer 200': (r) => r.status === 200,
        });
        check(http.get(`${baseUrl}/api/v1/offers/${id}/timeline`, json(token, 'read')), {
          'timeline 200': (r) => r.status === 200,
        });
      }
      check(http.get(`${baseUrl}/api/v1/stats/funnel`, json(token, 'read')), {
        'funnel 200': (r) => r.status === 200,
      });
    });
  } else if (roll < 0.75) {
    group('search', () => {
      check(http.get(`${baseUrl}/api/v1/offers?q=developer&limit=20`, json(token, 'read')), {
        'search 200': (r) => r.status === 200,
      });
    });
  } else if (roll < 0.9) {
    group('sync from the start', () => {
      let since = '';
      for (let page = 0; page < 10; page++) {
        const res = http.get(
          `${baseUrl}/api/v1/sync/changes?limit=200${since ? `&since=${since}` : ''}`,
          json(token, 'sync'),
        );
        check(res, { 'sync 200': (r) => r.status === 200 });
        if (res.status !== 200 || !res.json('hasMore')) {
          break;
        }
        since = res.json('token');
      }
    });
  } else {
    group('add and move an offer', () => {
      const params = json(token, 'write');
      params.headers['Idempotency-Key'] = uuid();
      const created = http.post(
        `${baseUrl}/api/v1/offers`,
        JSON.stringify(newOffer(__ITER)),
        params,
      );
      check(created, { 'created 201': (r) => r.status === 201 });
      if (created.status === 201) {
        const moved = http.post(
          `${baseUrl}/api/v1/offers/${created.json('id')}/stage`,
          JSON.stringify({ stage: 'Applied', source: 'Api' }),
          json(token, 'write'),
        );
        check(moved, { 'moved 2xx': (r) => r.status >= 200 && r.status < 300 });
      }
    });
  }
}
