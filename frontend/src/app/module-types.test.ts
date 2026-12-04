import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { expect, it } from 'vitest';

/** IMP-01 (AC-IMP-08 finding): the pdf.js worker is an `.mjs` module; under `nosniff` a browser loads it only as JavaScript. */
const root = resolve(import.meta.dirname, '../..');

it('M-01 nginx serves .mjs as JavaScript (its mime.types has no .mjs entry)', () => {
  const nginx = readFileSync(resolve(root, 'nginx.conf'), 'utf8');
  expect(nginx).toMatch(/location ~\* \\\.mjs\$ \{ default_type text\/javascript; try_files \$uri =404; \}/);
});

it('M-02 the acceptance host serves .mjs as JavaScript', () => {
  const proxy = readFileSync(resolve(root, '../tests/e2e/real-stack/proxy.mjs'), 'utf8');
  expect(proxy).toMatch(/'\.mjs': 'text\/javascript'/);
});
