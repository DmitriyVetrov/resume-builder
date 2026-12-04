// P15 LD01 (AC-P15-09, DD-P15-13): 100 active editors for 10 minutes on the rehearsal stack.
// Each virtual user signs up and logs in once, creates two resumes from the fixtures, then repeats: open the library,
// open a resume, autosave it ten times three seconds apart. Every request carries the user's own client address in
// X-Forwarded-For, which the rehearsal ingress accepts from this container only, so ADR-038's per-IP limits see 100
// clients, as the production ingress would. Content is the committed fixtures; addresses are @example.invalid.
import http from 'k6/http';
import { check, fail, sleep } from 'k6';

const ORIGIN = __ENV.ORIGIN;
const FOUR_PAGES = JSON.parse(open('/fixtures/four-pages.json'));
const ONE_PAGE = JSON.parse(open('/fixtures/one-page.json'));
const PASSWORD = 'load-password-123';

export const options = {
  insecureSkipTLSVerify: true,
  // Each user keeps its session across iterations; k6 empties the jar between iterations by default.
  noCookiesReset: true,
  scenarios: {
    editors: {
      executor: 'ramping-vus',
      startVUs: 0,
      stages: [{ duration: '1m', target: 100 }, { duration: '10m', target: 100 }, { duration: '30s', target: 0 }],
      gracefulRampDown: '30s',
    },
  },
  thresholds: {
    http_req_failed: ['rate<0.01'],
    checks: ['rate>0.99'],
    'http_req_duration{name:listResumes}': ['p(95)<2000'],
    'http_req_duration{name:getResume}': ['p(95)<2000'],
    'http_req_duration{name:replaceResumeDocument}': ['p(95)<2000'],
  },
  summaryTrendStats: ['avg', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'],
};

// 198.18.0.0/15 is the benchmarking range (RFC 2544): one address per virtual user.
const address = () => `198.18.${Math.floor(__VU / 250)}.${(__VU % 250) + 1}`;

const state = { ready: false, csrf: '', resumes: [] };

function headers(extra = {}) {
  return { 'X-Forwarded-For': address(), 'X-XSRF-TOKEN': state.csrf, 'Content-Type': 'application/json', ...extra };
}

function remember(response) {
  const cookie = response.cookies['XSRF-TOKEN'];
  if (cookie && cookie.length > 0) state.csrf = cookie[0].value;
}

function send(method, path, body, name, extra = {}) {
  const response = http.request(method, `${ORIGIN}${path}`, body === null ? null : JSON.stringify(body), { headers: headers(extra), tags: { name } });
  remember(response);
  return response;
}

function start() {
  const email = `load-${__VU}-${Date.now()}@example.invalid`;
  remember(http.get(`${ORIGIN}/api/v1/session`, { headers: headers(), tags: { name: 'getSession' } }));
  if (!check(send('POST', '/api/v1/auth/sign-up', { email, password: PASSWORD }, 'signUp'), { 'sign-up 202': r => r.status === 202 })) fail('sign-up');
  if (!check(send('POST', '/api/v1/auth/login', { email, password: PASSWORD }, 'login'), { 'login 200': r => r.status === 200 })) fail('login');
  for (const [title, document] of [['Load four pages', FOUR_PAGES], ['Load one page', ONE_PAGE]]) {
    const created = send('POST', '/api/v1/resumes', { source: 'document', copyPhotoFromResumeId: null, document: { ...document, title } }, 'createResume', { 'Idempotency-Key': crypto.randomUUID() });
    if (!check(created, { 'create 201': r => r.status === 201 })) fail('create');
    state.resumes.push({ id: created.json('id'), etag: created.headers.Etag, document: { ...document, title } });
  }
  state.ready = true;
}

export default function () {
  if (!state.ready) start();
  check(send('GET', '/api/v1/resumes', null, 'listResumes'), { 'library 200': r => r.status === 200 });
  sleep(1);
  const resume = state.resumes[__ITER % state.resumes.length];
  const opened = send('GET', `/api/v1/resumes/${resume.id}`, null, 'getResume');
  check(opened, { 'resume 200': r => r.status === 200 });
  if (opened.status === 200) resume.etag = opened.headers.Etag;
  for (let save = 0; save < 10; save++) {
    sleep(3);
    resume.document = { ...resume.document, title: `${resume.document.title.split(' #')[0]} #${__ITER}.${save}` };
    const saved = send('PUT', `/api/v1/resumes/${resume.id}/document`, resume.document, 'replaceResumeDocument', { 'If-Match': resume.etag, 'Idempotency-Key': crypto.randomUUID() });
    check(saved, { 'autosave 200': r => r.status === 200 });
    if (saved.status === 200) resume.etag = saved.headers.Etag;
  }
}
