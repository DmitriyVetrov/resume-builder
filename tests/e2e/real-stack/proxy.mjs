// Throwaway same-origin host for acceptance: serves frontend/dist and forwards /api/v1 to the API, as the production
// ingress does. `__Host-` cookies need http://localhost and antiforgery needs HTTPS as seen by the API, hence the header.
import { createReadStream, existsSync, readFileSync, statSync } from 'node:fs';
import { createServer as createHttpServer, request } from 'node:http';
import { createServer as createHttpsServer } from 'node:https';
import { extname, join, normalize } from 'node:path';
import { createGzip } from 'node:zlib';

const [, , dist = 'frontend/dist', port = '4180', api = '5090'] = process.argv;
// P14 (DD-P14-04): the web image's security headers, read from its nginx.conf so they cannot drift, on every SPA answer.
const security = Object.fromEntries([...readFileSync(new URL('../../../frontend/nginx.conf', import.meta.url), 'utf8')
  .matchAll(/add_header ([A-Za-z-]+) "([^"]+)" always;/g)].map(([, name, value]) => [name, value]));
if (!security['Content-Security-Policy']) throw new Error('nginx.conf has no Content-Security-Policy');
const types = { '.ttf': 'font/ttf', '.html': 'text/html', '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css', '.png': 'image/png', '.svg': 'image/svg+xml', '.woff2': 'font/woff2' };

// P14 (DD-P14-17): HTTPS when a key and certificate are given, as production serves. WebKit on Linux does not store
// `Secure` cookies (the `__Host-` session and antiforgery cookies) from http://localhost, so the real stack runs on TLS.
const tls = process.env.RESUMISER_PROXY_TLS_KEY && process.env.RESUMISER_PROXY_TLS_CERT
  ? { key: readFileSync(process.env.RESUMISER_PROXY_TLS_KEY), cert: readFileSync(process.env.RESUMISER_PROXY_TLS_CERT) }
  : null;
const serve = handler => (tls ? createHttpsServer(tls, handler) : createHttpServer(handler));

serve((req, res) => {
  const path = new URL(req.url, 'http://localhost').pathname;
  // MCP-01 (DD-MCP-35): the OAuth and MCP routes of contracts/mcp/oauth.json go to the API too; /oauth/consent stays in the SPA.
  if (path.startsWith('/api/') || path === '/mcp' || /^\/oauth\/(authorize|token|register|revoke)$/.test(path) || path.startsWith('/.well-known/oauth-')) {
    const forward = request({ host: '127.0.0.1', port: Number(api), path: req.url, method: req.method, headers: { ...req.headers, 'x-forwarded-proto': 'https', 'x-forwarded-for': '127.0.0.1' } }, answer => {
      res.writeHead(answer.statusCode, answer.headers);
      answer.pipe(res);
    });
    forward.on('error', () => { res.writeHead(502); res.end(); });
    req.pipe(forward);
    return;
  }
  const file = join(dist, normalize(path).replace(/^(\.\.[/\\])+/, ''));
  const target = existsSync(file) && statSync(file).isFile() ? file : join(dist, 'index.html');
  const type = types[extname(target)] ?? 'application/octet-stream';
  // What the web image does (DD-P11-12), so the NFR-02 measure sees the bytes production sends.
  if (/gzip/.test(req.headers['accept-encoding'] ?? '') && ['.ttf', '.js', '.css'].includes(extname(target))) {
    res.writeHead(200, { ...security, 'Content-Type': type, 'Content-Encoding': 'gzip', Vary: 'Accept-Encoding' });
    createReadStream(target).pipe(createGzip()).pipe(res);
    return;
  }
  res.writeHead(200, { ...security, 'Content-Type': type });
  createReadStream(target).pipe(res);
}).listen(Number(port), '127.0.0.1');
