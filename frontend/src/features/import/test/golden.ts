import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';

/** IMP-02: the repository's `tests/fixtures/imports/` folder, where the extraction goldens live (DD-IMP2-04, DD-IMP2-05). */
export const IMPORT_FIXTURES = resolve(import.meta.dirname, '../../../../../tests/fixtures/imports');

/**
 * A byte-for-byte golden. A missing golden is written and the test fails, so every new golden is reviewed by eye
 * before it is committed; an existing one is only ever compared, never rewritten by a test run.
 */
export function golden(path: string, actual: string): { expected: string } {
  if (!existsSync(path)) {
    mkdirSync(dirname(path), { recursive: true });
    writeFileSync(path, actual, 'utf8');
    throw new Error(`golden written: ${path}; review it and run again`);
  }
  return { expected: readFileSync(path, 'utf8') };
}
