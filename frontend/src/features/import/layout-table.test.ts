// @vitest-environment node
import { beforeAll, describe, expect, it } from 'vitest';
import type { Analysis, TextBlock } from './types';
import { golden } from './test/golden';
import { comparable, readTableCv, TABLE_CV_GOLDEN, tableCvExpected } from './test/table-cv';

/**
 * IMP-02 T-01…T-06, G-01…G-04, K-01, K-02 (AC-IMP2-02…04): a skills grid and an experience table inside one column
 * come out in reading order, cell by cell, so each item, bullet and location is contiguous in the source text.
 */
const ROWS = [
  { organisation: 'Northwind Labs', location: 'Springfield, Freedonia (Remote)', dates: 'Mar 2023 - Present', title: 'Staff Site Reliability Engineer' },
  { organisation: 'Acme & Sons, North Branch', location: 'Shelbyville', dates: 'Jan 2020 - Feb 2023', title: 'Build & Release Engineer' },
  { organisation: 'Initech', location: 'Capital City (Hybrid)', dates: 'May 2018 - Dec 2019', title: 'Platform Engineer' },
  { organisation: 'Globex Systems', location: 'Ogdenville', dates: 'Jun 2016 - Apr 2018', title: 'Systems Engineer' },
  { organisation: 'Vandelay Industries', location: 'Springfield, Freedonia (On-Site)', dates: 'Feb 2014 - May 2016', title: 'Junior Operations Engineer' },
];
const FIRST_BULLETS = [
  'Moved forty services from hand-built virtual machines to a shared cluster with per-team namespaces and quotas',
  'Replaced nightly release trains with trunk-based delivery and feature flags across six product teams',
  'Built the self-service portal that creates a repository, a pipeline and a staging environment in one step',
  'Consolidated three monitoring stacks into one with shared dashboards and alert rules for every service',
  'Kept the build farm running for the import and export desktop applications across two offices and a warehouse',
];
const SKILLS = [
  'Languages: Go, Python, Bash',
  'Cloud (public): Northwind Cloud, Contoso Cloud, object storage, managed queues',
  'Observability: metrics, tracing, log pipelines, alert routing, on-call rotations and runbooks',
  'Containers: Kubernetes, Helm, Kustomize, container image builds',
  'Delivery: GitOps, canary releases',
  'Data (ops): Postgres, Redis, Kafka, backups and restore drills',
  'Security: secrets rotation, image signing, SBOM checks',
  'Other: Terraform, Ansible',
];

let analysis: Analysis;
let text: string;
let source: string;
beforeAll(async () => {
  ({ analysis, text } = await readTableCv());
  source = comparable(text);
});

const plainOf = (block: TextBlock) => comparable(block.text);
const indexOf = (value: string) => analysis.blocks.findIndex(block => plainOf(block) === value);
/** A list item with its continuation lines: the item's block and the indented, unmarked blocks right after it. */
function items(from: number, to: number): string[] {
  const found: string[] = [];
  for (let index = from; index < to; index++) {
    const block = analysis.blocks[index]!;
    if (block.listItem) found.push(plainOf(block));
    else if (found.length && block.x > analysis.blocks.slice(from, index).reverse().find(item => item.listItem)!.x) found[found.length - 1] += ` ${plainOf(block)}`;
  }
  return found;
}

describe('table rows inside a column (AC-IMP2-02)', () => {
  it('T-01 each row reads left cell (organisation, location, dates), then the title', () => {
    for (const [index, row] of ROWS.entries()) expect(source, `row ${index + 1}`).toContain(`${row.organisation} ${row.location} ${row.dates} ${row.title}`);
  });

  it('T-02 every first bullet keeps its wrapped lines together, as one list item', () => {
    const start = indexOf('EXPERIENCE');
    const bullets = items(start, indexOf('EDUCATION'));
    for (const [index, bullet] of FIRST_BULLETS.entries()) {
      expect(source, `row ${index + 1}`).toContain(bullet);
      expect(bullets, `row ${index + 1}`).toContain(bullet);
    }
  });

  it('T-03 a two-line location is two consecutive lines', () => {
    for (const location of ['Springfield, Freedonia (Remote)', 'Capital City (Hybrid)', 'Springfield, Freedonia (On-Site)']) {
      expect(source).toContain(` ${location} `);
    }
  });

  it('T-04 rows keep their order; row 4 continues at the top of page 2 before row 5', () => {
    const at = (value: string) => source.indexOf(value);
    const order = ['Globex Systems', 'Consolidated three monitoring stacks', 'Migrated the mail relay', 'Scripted the quarterly access review', 'Stack: Nagios', 'Vandelay Industries'].map(at);
    expect(order.every(position => position >= 0)).toBe(true);
    expect(order).toEqual([...order].sort((a, b) => a - b));
    expect(ROWS.map(row => at(row.organisation))).toEqual(ROWS.map(row => at(row.organisation)).sort((a, b) => a - b));
  });

  it('T-05 the header still reads as separate lines: name, headline and four contacts, the link with its target', () => {
    const header = analysis.blocks.slice(0, 6);
    expect(header.map(plainOf).sort()).toEqual(['+1 555 010 0200', 'LinkedIn', 'Morgan Avery', 'Site Reliability Engineer | Platform', 'Springfield, Freedonia', 'morgan.avery@example.com'].sort());
    expect(indexOf('Morgan Avery')).toBeLessThan(indexOf('Site Reliability Engineer | Platform'));
    expect(header.find(block => block.plain === 'LinkedIn')?.text).toBe('<a href="https://example.com/in/morgan-avery">LinkedIn</a>');
  });

  it('T-06 headings stay before their sections; full-width paragraphs are single blocks', () => {
    const headings = ['SUMMARY', 'TECHNICAL SKILLS', 'EXPERIENCE', 'EDUCATION', 'LANGUAGES'].map(indexOf);
    expect(headings.every(index => index >= 0)).toBe(true);
    expect(headings).toEqual([...headings].sort((a, b) => a - b));
    expect(indexOf(tableCvExpected().strings[6]!)).toBe(headings[0]! + 1);
    expect(indexOf(tableCvExpected().strings.at(-1)!)).toBe(headings[4]! + 1);
    expect(indexOf('Northwind Labs')).toBe(headings[2]! + 1);
    expect(indexOf('Springfield University')).toBe(headings[3]! + 1);
  });
});

describe('a grid of items inside a column (AC-IMP2-03)', () => {
  const grid = () => items(indexOf('TECHNICAL SKILLS') + 1, indexOf('EXPERIENCE'));

  it('G-01 eight items, each with its continuation lines directly after it', () => {
    expect(grid()).toHaveLength(8);
    for (const item of SKILLS) expect(source).toContain(item);
  });

  it('G-02 row-major order: row by row, left to right', () => {
    expect(grid()).toEqual(SKILLS);
  });

  it('G-03 the empty last cell makes no item and takes no line of the next section', () => {
    const blocks = analysis.blocks.slice(indexOf('TECHNICAL SKILLS') + 1, indexOf('EXPERIENCE'));
    expect(blocks.every(block => block.plain.trim())).toBe(true);
    expect(blocks.filter(block => block.listItem)).toHaveLength(8);
    expect(source).toContain(`${SKILLS[7]} EXPERIENCE Northwind Labs`);
  });

  it('G-04 a label split over two bold runs mid-word stays one item', () => {
    const other = analysis.blocks.find(block => block.listItem && plainOf(block).startsWith('Other'));
    expect(other && plainOf(other)).toBe('Other: Terraform, Ansible');
  });
});

describe('the bridge to the server check (AC-IMP2-04)', () => {
  it('K-01 the extracted source text equals the committed golden', () => {
    expect(text).toBe(golden(TABLE_CV_GOLDEN, text).expected);
  });

  it('K-02 every expected string is contiguous in the source; no near-miss is', () => {
    const expected = tableCvExpected();
    const missing = expected.strings.filter(value => !source.includes(comparable(value)));
    expect(missing).toEqual([]);
    expect(expected.titles.filter(value => !source.toLocaleLowerCase('en').includes(comparable(value).toLocaleLowerCase('en')))).toEqual([]);
    expect(expected.nearMisses).toHaveLength(5);
    expect(expected.nearMisses.filter(value => source.includes(comparable(value)))).toEqual([]);
  });
});

describe('guards against over-eager cells (IMP-02 risks)', () => {
  it('T-07 a heading set close under a table row is not taken into the row\'s left cell', async () => {
    const { analyze } = await import('./layout');
    const { extraction, textRun } = await import('./test/pdfs');
    // A full-width line below, as a CV's Languages paragraph, so the page itself has one column (IMP-01's page gutter).
    const analysis = analyze(extraction([
      textRun('A paragraph that runs the full width of the page.', 32, 200, { width: 540 }),
      textRun('EXPERIENCE', 32, 80, { size: 11, bold: true }),
      textRun('Acme Corp', 32, 100, { bold: true }), textRun('Springfield', 32, 112), textRun('Jan 2020 - Mar 2022', 32, 124),
      textRun('Platform Engineer', 150, 100, { bold: true }), textRun('• Built the first pipeline that the', 150, 112), textRun('whole team relied on.', 161, 124), textRun('• Kept the lights on.', 150, 136),
      textRun('EDUCATION', 32, 150, { size: 11, bold: true }),
      textRun('Springfield University', 32, 165, { bold: true }),
    ]));
    expect(analysis.blocks.map(block => block.plain)).toEqual(['EXPERIENCE', 'Acme Corp', 'Springfield', 'Jan 2020 - Mar 2022', 'Platform Engineer', 'Built the first pipeline that the whole team relied on.', 'Kept the lights on.', 'EDUCATION', 'Springfield University', 'A paragraph that runs the full width of the page.']);
  });

  it('T-09 a short name wrapped inside a narrow cell stays one block (DD-IMP2-16)', async () => {
    const { analyze } = await import('./layout');
    const { extraction, textRun } = await import('./test/pdfs');
    const analysis = analyze(extraction([
      textRun('Kramerica Industries,', 32, 100, { bold: true }), textRun('North Ltd', 32, 112, { bold: true }), textRun('Springfield', 32, 128), textRun('Jan 2005 - Jan 2013', 32, 140),
      textRun('Systems Consultant', 150, 100, { bold: true }), textRun('• Customised the ordering workflow for', 150, 122), textRun('three regional offices.', 161, 134),
      textRun('• Moved the ledgers to one database.', 150, 150),
      textRun('A paragraph that runs the full width of the page.', 32, 200, { width: 540 }),
    ]));
    expect(analysis.blocks.map(block => block.plain)).toEqual(['Kramerica Industries, North Ltd', 'Springfield', 'Jan 2005 - Jan 2013', 'Systems Consultant', 'Customised the ordering workflow for three regional offices.', 'Moved the ledgers to one database.', 'A paragraph that runs the full width of the page.']);
  });

  it('T-08 dates set to the right of a title stay on the title\'s row (one line per row is not a cell)', async () => {
    const { analyze } = await import('./layout');
    const { extraction, textRun } = await import('./test/pdfs');
    const analysis = analyze(extraction([
      textRun('Platform Engineer', 50, 100, { bold: true }), textRun('Jan 2020 - Mar 2023', 470, 100),
      textRun('Example Systems', 50, 112, { italic: true }), textRun('Ran the platform.', 50, 124),
      textRun('Site Engineer', 50, 146, { bold: true }), textRun('May 2018 - Dec 2019', 470, 146),
      textRun('Other Systems', 50, 158, { italic: true }), textRun('Kept it running.', 50, 170),
      textRun('A paragraph that runs the full width of the page.', 50, 200, { width: 520 }),
    ]));
    expect(analysis.blocks.map(block => block.plain)).toEqual(['Platform Engineer', 'Jan 2020 - Mar 2023', 'Example Systems', 'Ran the platform.', 'Site Engineer', 'May 2018 - Dec 2019', 'Other Systems', 'Kept it running.', 'A paragraph that runs the full width of the page.']);
  });
});
