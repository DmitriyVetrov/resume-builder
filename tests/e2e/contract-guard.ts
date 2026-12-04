// P14 (AC-P14-03, DD-P14-05): every /api/v1 request the SPA sends and every answer it receives, from a fixture mock or
// the real API, is checked against contracts/openapi/openapi.yaml. A mock that answers what the server never would makes a
// green test that proves nothing; so does a request body the server would refuse.
import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import Ajv2020 from 'ajv/dist/2020.js';
import addFormats from 'ajv-formats';
import yaml from 'js-yaml';

type Json = Record<string, unknown>;
export type Operation = { id: string; method: string; template: string; segments: string[]; node: Json; pointer: string };
export type Violation = string;

const BASE = '/api/v1';
const METHODS = ['get', 'put', 'post', 'delete', 'patch', 'head', 'options'];
const here = dirname(fileURLToPath(import.meta.url));
export const CONTRACT_PATH = resolve(here, '../../contracts/openapi/openapi.yaml');

const escape = (key: string) => key.replaceAll('~', '~0').replaceAll('/', '~1');
const media = (contentType: string | null | undefined) => (contentType ?? '').split(';')[0]!.trim().toLowerCase();
const isJson = (type: string) => type === 'application/json' || type.endsWith('+json');

export class ContractGuard {
  readonly operations: Operation[];
  private readonly doc: Json;
  private readonly ajv: InstanceType<typeof Ajv2020>;
  private readonly validators = new Map<string, ReturnType<InstanceType<typeof Ajv2020>['compile']>>();

  constructor(source = readFileSync(CONTRACT_PATH, 'utf8')) {
    this.doc = yaml.load(source) as Json;
    const servers = this.doc.servers as { url: string }[];
    if (servers?.[0]?.url !== BASE) throw new Error(`contract server is ${servers?.[0]?.url}, expected ${BASE}`);
    // `discriminator` with `mapping` is outside Ajv; the `oneOf` beside it still decides, so it is left to `oneOf`.
    this.ajv = new Ajv2020({ strict: false, allErrors: true, discriminator: false, validateFormats: true });
    addFormats(this.ajv);
    this.ajv.addFormat('binary', true);
    this.ajv.addSchema({ ...this.doc, $id: 'openapi' });
    this.operations = [];
    for (const [template, item] of Object.entries(this.doc.paths as Record<string, Json>)) {
      for (const method of METHODS) {
        const node = item[method] as Json | undefined;
        if (!node) continue;
        this.operations.push({ id: String(node.operationId), method: method.toUpperCase(), template, segments: template.split('/').slice(1), node, pointer: `#/paths/${escape(template)}/${method}` });
      }
    }
  }

  /** The contract operation for a request URL, by method and path template; query strings do not matter. */
  match(method: string, url: string): Operation | null {
    const path = new URL(url, 'http://contract.invalid').pathname;
    if (!path.startsWith(`${BASE}/`)) return null;
    const segments = path.slice(BASE.length).split('/').slice(1);
    const candidates = this.operations.filter(op => op.method === method.toUpperCase() && op.segments.length === segments.length
      && op.segments.every((part, i) => (part.startsWith('{') ? segments[i]!.length > 0 : part === segments[i])));
    // A literal segment beats a parameter (`/resumes/import` would beat `/resumes/{resumeId}` if both existed).
    candidates.sort((a, b) => b.segments.filter(s => !s.startsWith('{')).length - a.segments.filter(s => !s.startsWith('{')).length);
    return candidates[0] ?? null;
  }

  checkRequest(method: string, url: string, contentType: string | null, body: string | null): Violation[] {
    const op = this.match(method, url);
    const label = `${method} ${new URL(url, 'http://contract.invalid').pathname}`;
    if (!op) return [`${label}: unknown operation`];
    const requestBody = this.deref(op.node.requestBody as Json | undefined, `${op.pointer}/requestBody`);
    if (!requestBody) return body ? [`${op.id}: sends a body the operation does not declare`] : [];
    if (!body) return requestBody.node.required ? [`${op.id}: required request body missing`] : [];
    const content = (requestBody.node.content ?? {}) as Record<string, Json>;
    const type = media(contentType);
    if (!(type in content)) return [`${op.id}: request content type '${type}' is not declared (${Object.keys(content).join(', ')})`];
    if (!isJson(type)) return [];
    return this.validate(`${requestBody.pointer}/content/${escape(type)}/schema`, content[type]!.schema, body, `${op.id} request`);
  }

  checkResponse(method: string, url: string, status: number, contentType: string | null, body: string | null): Violation[] {
    const op = this.match(method, url);
    if (!op) return []; // reported once, on the request
    const responses = op.node.responses as Record<string, Json>;
    const key = String(status) in responses ? String(status) : 'default' in responses ? 'default' : null;
    if (!key) return [`${op.id}: status ${status} is not declared`];
    const response = this.deref(responses[key], `${op.pointer}/responses/${escape(key)}`)!;
    const content = (response.node.content ?? {}) as Record<string, Json>;
    const type = media(contentType);
    if (Object.keys(content).length === 0) return body ? [`${op.id} ${status}: a body where the contract declares none`] : [];
    if (!body && !type) return [`${op.id} ${status}: no body where the contract declares ${Object.keys(content).join(', ')}`];
    if (!(type in content)) return [`${op.id} ${status}: content type '${type}' is not declared (${Object.keys(content).join(', ')})`];
    if (!isJson(type)) return [];
    return this.validate(`${response.pointer}/content/${escape(type)}/schema`, content[type]!.schema, body ?? '', `${op.id} ${status}`);
  }

  /** An answer whose body the engine cannot hand over (a navigation discarded it): status and content type only. */
  checkStatus(method: string, url: string, status: number, contentType: string | null): Violation[] {
    const op = this.match(method, url);
    if (!op) return [];
    const responses = op.node.responses as Record<string, Json>;
    const key = String(status) in responses ? String(status) : 'default' in responses ? 'default' : null;
    if (!key) return [`${op.id}: status ${status} is not declared`];
    const content = (this.deref(responses[key], `${op.pointer}/responses/${escape(key)}`)!.node.content ?? {}) as Record<string, Json>;
    if (Object.keys(content).length === 0) return [];
    const type = media(contentType);
    if (!type) return [`${op.id} ${status}: no body where the contract declares ${Object.keys(content).join(', ')}`];
    return type in content ? [] : [`${op.id} ${status}: content type '${type}' is not declared (${Object.keys(content).join(', ')})`];
  }

  private deref(node: Json | undefined, pointer: string): { node: Json; pointer: string } | null {
    let current = node;
    let at = pointer;
    for (let hops = 0; current && typeof current.$ref === 'string'; hops++) {
      if (hops > 10) throw new Error(`ref loop at ${at}`);
      at = current.$ref as string;
      current = at.slice(2).split('/').reduce<unknown>((value, part) => (value as Json)?.[part.replaceAll('~1', '/').replaceAll('~0', '~')], this.doc) as Json | undefined;
    }
    return current ? { node: current, pointer: at } : null;
  }

  private validate(pointer: string, schema: unknown, body: string, label: string): Violation[] {
    if (!schema) return [];
    let value: unknown;
    try { value = JSON.parse(body); } catch { return [`${label}: body is not JSON`]; }
    let validator = this.validators.get(pointer);
    if (!validator) { validator = this.ajv.compile({ $ref: `openapi${pointer}` }); this.validators.set(pointer, validator); }
    if (validator(value)) return [];
    return (validator.errors ?? []).slice(0, 8).map(error => `${label}: ${error.instancePath || '/'} ${error.message}${error.params && 'missingProperty' in error.params ? ` '${String(error.params.missingProperty)}'` : ''}${error.params && 'additionalProperty' in error.params ? ` '${String(error.params.additionalProperty)}'` : ''}`);
  }
}

let shared: ContractGuard | null = null;
export const contractGuard = () => (shared ??= new ContractGuard());
