// @vitest-environment node
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { writePdf } from '../../entities/layout/pdf';
import { fixture, run_, testFonts } from '../../entities/layout/test-kit';
import { switchTemplate } from '../../entities/resume/design-operations';
import { analyze } from './layout';
import { extractPdf } from './pdf';
import { serialize } from './serialize';
import { golden, IMPORT_FIXTURES } from './test/golden';
import { drawnMarkers, oneColumn, taggedList, twoColumn, withLink } from './test/pdfs';

/**
 * IMP-02 C-01, C-02 (AC-IMP2-05, DD-IMP2-04): the source text the browser sends for every input IMP-01 reads, captured
 * from the unchanged IMP-01 code before any IMP-02 production change. A difference is a regression unless decisions.md
 * lists it with its reason.
 */
const fonts = testFonts();
const sourceOf = async (bytes: Uint8Array) => serialize(analyze(await extractPdf(bytes))).text;
const exportOf = (templateId: 'T1' | 'T2' | 'T3' | 'T4') => {
  const document = switchTemplate(fixture('panel-mirror'), templateId);
  return writePdf({ model: run_(document, fonts), document, fonts, photo: null, updatedAt: '2026-11-15T10:00:00Z' });
};

const INPUTS: [string, () => Promise<Uint8Array>][] = [
  ['one-column', oneColumn],
  ['two-column-left', () => twoColumn('left')],
  ['two-column-right', () => twoColumn('right')],
  ['two-column-left-images', () => twoColumn('left', { images: true })],
  ['drawn-markers', drawnMarkers],
  ['tagged-list', taggedList],
  ['with-link', withLink],
  ['synthetic-cv', async () => new Uint8Array(readFileSync(resolve(IMPORT_FIXTURES, 'synthetic-cv.pdf')))],
  ['export-t1', () => exportOf('T1')],
  ['export-t2', () => exportOf('T2')],
  ['export-t3', () => exportOf('T3')],
  ['export-t4', () => exportOf('T4')],
];

describe('characterization of the extracted source text (IMP-02 S0)', () => {
  for (const [name, input] of INPUTS) {
    it(`C-01 ${name}: equals its golden byte for byte`, async () => {
      const actual = await sourceOf(await input());
      expect(actual).toBe(golden(resolve(IMPORT_FIXTURES, 'characterization', `${name}.source.txt`), actual).expected);
    });
  }

  it('C-02 the extraction is deterministic on every input', async () => {
    for (const [name, input] of INPUTS) expect(await sourceOf(await input()), name).toBe(await sourceOf(await input()));
  });
});
