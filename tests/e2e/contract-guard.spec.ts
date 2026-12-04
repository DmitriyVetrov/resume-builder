// P14 AC-P14-03: the guard's own negatives. If these pass while the guard checks nothing, every other green test is hollow.
import { readFileSync } from 'node:fs';
import yaml from 'js-yaml';
import { CONTRACT_PATH, ContractGuard, contractGuard } from './contract-guard';
import { expect, test, watch } from './test';
import type { GuardRecord } from './test';

type Json = Record<string, any>;
const doc = yaml.load(readFileSync(CONTRACT_PATH, 'utf8')) as Json;
const ref = (node: Json): Json => (node?.$ref ? ref(node.$ref.slice(2).split('/').reduce((v: Json, k: string) => v[k], doc)) : node);
const RESUME = '/api/v1/resumes/01934f6e-7a2b-7c3d-8e4f-000000000001';

function exampleOf(path: string, method: string, status: string): unknown {
  const content = ref(doc.paths[path][method].responses[status]).content['application/json'];
  return ref(Object.values(content.examples as Json)[0] as Json).value;
}

test.describe('contract guard', () => {
  const guard = contractGuard();

  test('CG01 a contract example answer passes', () => {
    const body = JSON.stringify(exampleOf('/resumes/{resumeId}', 'get', '200'));
    expect(guard.checkResponse('GET', RESUME, 200, 'application/json; charset=utf-8', body)).toEqual([]);
    const write = JSON.stringify(exampleOf('/resumes/{resumeId}/document', 'put', '200'));
    expect(guard.checkResponse('PUT', `${RESUME}/document`, 200, 'application/json', write)).toEqual([]);
  });

  test('CG02 requests match their operations; the query string does not matter', () => {
    expect(guard.match('GET', `${RESUME}?x=1`)?.id).toBe('getResume');
    expect(guard.match('PUT', `http://127.0.0.1:4173${RESUME}/document`)?.id).toBe('replaceResumeDocument');
    expect(guard.match('POST', '/api/v1/client-events')?.id).toBe('reportClientEvents');
    expect(guard.match('GET', '/api/v1/resumes?state=trashed')?.id).toBe('listResumes');
    expect(guard.match('GET', `${RESUME}/photo/rendition?v=3`)?.id).toBe('getPhotoRendition');
    expect(guard.operations.length).toBeGreaterThanOrEqual(35);
  });

  test('CG03 a missing required field is named', () => {
    const body = exampleOf('/resumes/{resumeId}', 'get', '200') as Json;
    delete body.version;
    expect(guard.checkResponse('GET', RESUME, 200, 'application/json', JSON.stringify(body)).join('\n')).toContain("'version'");
  });

  test('CG04 a wrong type is a violation', () => {
    const body = { ...(exampleOf('/resumes/{resumeId}/document', 'put', '200') as Json), version: 'seven' };
    expect(guard.checkResponse('PUT', `${RESUME}/document`, 200, 'application/json', JSON.stringify(body)).join('\n')).toMatch(/\/version must be integer/);
  });

  test('CG05 an unknown operation is a violation', () => {
    expect(guard.checkRequest('GET', '/api/v1/nowhere', null, null)).toEqual(['GET /api/v1/nowhere: unknown operation']);
    expect(guard.checkRequest('DELETE', '/api/v1/session', null, null)[0]).toContain('unknown operation');
  });

  test('CG06 an undeclared status without a default is a violation; a declared one passes', () => {
    const strict = new ContractGuard(readFileSync(CONTRACT_PATH, 'utf8').replace(/(\n {6}operationId: getSession[\s\S]*?\n {8})default:\n {10}\$ref: '#\/components\/responses\/UnexpectedError'\n/, '$1'));
    expect(strict.checkResponse('GET', '/api/v1/session', 418, 'application/problem+json', '{}')).toEqual(['getSession: status 418 is not declared']);
    expect(strict.checkResponse('GET', '/api/v1/session', 200, 'application/json', '{"authenticated":false,"user":null}')).toEqual([]);
    expect(guard.checkResponse('GET', '/api/v1/session', 200, 'text/html', '<html>').join('')).toContain("content type 'text/html' is not declared");
  });

  test('CG07 an invalid request body is a violation', () => {
    const document = ref((doc.components.examples as Json).ResumeDocumentFull).value as Json;
    expect(guard.checkRequest('PUT', `${RESUME}/document`, 'application/json', JSON.stringify(document))).toEqual([]);
    const { title: _title, ...untitled } = document;
    expect(guard.checkRequest('PUT', `${RESUME}/document`, 'application/json', JSON.stringify(untitled)).join('\n')).toContain("'title'");
    expect(guard.checkRequest('PUT', `${RESUME}/document`, 'text/plain', 'x').join('')).toContain("request content type 'text/plain' is not declared");
  });

  test('CG09 an unreadable body still has its status and content type checked', () => {
    expect(guard.checkStatus('GET', RESUME, 200, 'application/json')).toEqual([]);
    expect(guard.checkStatus('GET', '/api/v1/session', 404, null)).toEqual(['getSession 404: no body where the contract declares application/problem+json']);
    expect(guard.checkStatus('GET', RESUME, 200, 'text/html')[0]).toContain("content type 'text/html' is not declared");
    expect(guard.checkStatus('GET', RESUME, 299, 'application/json')[0]).toMatch(/getResume.*(299|default)/);
  });

  test('CG08 in a browser, a mock that answers off-contract is recorded', async ({ browser }) => {
    const context = await browser.newContext({ baseURL: 'http://127.0.0.1:4173' });
    const record: GuardRecord = { violations: [], exchanges: 0, unread: 0, ignore: () => {} };
    const stop = watch(context, record, []);
    const page = await context.newPage();
    // The last route registered is tried first.
    await page.route('**/api/v1/**', route => route.fulfill({ status: 401, contentType: 'application/problem+json', body: JSON.stringify({ type: 'about:blank', title: 'Unauthenticated', status: 401, code: 'unauthenticated', traceId: 't' }) }));
    await page.route('**/api/v1/session', route => route.fulfill({ status: 200, contentType: 'application/json', body: '{"authenticated":"yes","user":null}' }));
    await page.goto('/resumes');
    await expect.poll(() => record.violations.length).toBeGreaterThan(0);
    await page.close();
    await stop();
    await context.close();
    expect(record.violations.join('\n')).toMatch(/getSession 200: \/authenticated must be boolean/);
  });
});
