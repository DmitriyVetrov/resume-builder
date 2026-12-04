import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { analyze } from '../layout';
import { extractPdf } from '../pdf';
import { serialize } from '../serialize';
import type { Analysis } from '../types';
import { IMPORT_FIXTURES } from './golden';

/** IMP-02: the synthetic table CV (`tests/fixtures/imports/table-cv.pdf`, built by `make-fixture.mjs`) and its strings. */
export type TableCvExpected = { strings: string[]; titles: string[]; nearMisses: string[] };
export const TABLE_CV_GOLDEN = resolve(IMPORT_FIXTURES, 'table-cv.source.txt');
export const tableCvExpected = (): TableCvExpected => JSON.parse(readFileSync(resolve(IMPORT_FIXTURES, 'table-cv.expected.json'), 'utf8')) as TableCvExpected;

export async function readTableCv(): Promise<{ analysis: Analysis; text: string }> {
  const analysis = analyze(await extractPdf(new Uint8Array(readFileSync(resolve(IMPORT_FIXTURES, 'table-cv.pdf')))));
  return { analysis, text: serialize(analysis).text };
}

const ENTITIES: Record<string, string> = { '&amp;': '&', '&lt;': '<', '&gt;': '>', '&quot;': '"' };

/**
 * A test-side mirror of the server's comparison form (DD-IMP-07 plus DD-IMP2-02) for a fast local check (K-02): line
 * tags dropped, the three inline tags removed, the four entities decoded once, NFKC, one dash, straight quotes,
 * single spaces. The authoritative check is the server's own (K-03).
 */
export function comparable(value: string): string {
  return value.replace(/^\[[^\]\r\n]{1,40}\][ \t]?/gm, '')
    .replace(/<\/?(?:b|i|a)(?: href="[^"]*")?>/g, '')
    .replace(/&(?:amp|lt|gt|quot);/g, entity => ENTITIES[entity]!)
    .normalize('NFKC')
    .replace(/[‐‑‒–—―−]/g, '-').replace(/[‘’‚‛′]/g, '\'').replace(/[“”„‟″]/g, '"')
    .replace(/\s+/g, ' ').trim();
}
