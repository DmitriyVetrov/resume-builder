// @vitest-environment node
import { beforeAll, describe, expect, it } from 'vitest';
import { fallbackDraft } from './fallback';
import type { ImportDraft, ImportDraftSection } from './types';
import { comparable, readTableCv } from './test/table-cv';

/**
 * IMP-02 F2-01…F2-03 (AC-IMP2-08, ADR-055 Amendment 2): without the model, each row of a two-cell table is an entry —
 * organisation, location and dates from the left cell, title and description from the right cell. The parser still
 * only picks and splits the source's own strings.
 */
let draft: ImportDraft;
let source: string;
beforeAll(async () => {
  const { analysis, text } = await readTableCv();
  draft = fallbackDraft(analysis);
  source = comparable(text);
});
const sectionOf = (title: string) => draft.sections.find(section => section.title === title) as ImportDraftSection;

const EXPERIENCE = [
  { organization: 'Northwind Labs', location: 'Springfield, Freedonia (Remote)', start: { year: 2023, month: 3 }, end: null, present: true, title: 'Staff Site Reliability Engineer', bullets: 3, stack: 'Stack: Kubernetes, Terraform, Go, Postgres, Grafana, Northwind Cloud load balancers, managed queues and object storage' },
  { organization: 'Acme & Sons, North Branch', location: 'Shelbyville', start: { year: 2020, month: 1 }, end: { year: 2023, month: 2 }, present: false, title: 'Build & Release Engineer', bullets: 2, stack: 'Stack: Jenkins, GitLab CI, Bash, Python, Artifactory' },
  { organization: 'Initech', location: 'Capital City (Hybrid)', start: { year: 2018, month: 5 }, end: { year: 2019, month: 12 }, present: false, title: 'Platform Engineer', bullets: 4, stack: 'Stack: Ansible, Terraform, Postgres, HAProxy' },
  { organization: 'Globex Systems', location: 'Ogdenville', start: { year: 2016, month: 6 }, end: { year: 2018, month: 4 }, present: false, title: 'Systems Engineer', bullets: 3, stack: 'Stack: Nagios, Prometheus, Bash, Debian' },
  { organization: 'Vandelay Industries', location: 'Springfield, Freedonia (On-Site)', start: { year: 2014, month: 2 }, end: { year: 2016, month: 5 }, present: false, title: 'Junior Operations Engineer', bullets: 2, stack: 'Stack: Windows Server, PowerShell, Bacula' },
];

describe('fallback entries from table rows (AC-IMP2-08)', () => {
  it('F2-01 Experience becomes an entries section with five entries', () => {
    const experience = sectionOf('EXPERIENCE');
    expect(experience?.type).toBe('entries');
    expect(experience.entries).toHaveLength(5);
  });

  it('F2-02 left cell → organisation, location, dates; right cell → title and description', () => {
    const entries = sectionOf('EXPERIENCE').entries;
    for (const [index, expected] of EXPERIENCE.entries()) {
      const entry = entries[index]!;
      expect({ organization: entry.organization, location: entry.location, start: entry.start, end: entry.end, present: entry.present, dateText: entry.dateText, title: entry.title }, `entry ${index + 1}`)
        .toEqual({ organization: expected.organization, location: expected.location, start: expected.start, end: expected.end, present: expected.present, dateText: null, title: expected.title });
      expect(entry.blocks.map(block => block.kind), `entry ${index + 1}`).toEqual([...Array<'bullet'>(expected.bullets).fill('bullet'), 'paragraph']);
      expect(comparable(entry.blocks.at(-1)!.text), `entry ${index + 1}`).toBe(expected.stack);
    }
    const education = sectionOf('EDUCATION');
    expect(education.type).toBe('entries');
    expect(education.entries.map(entry => [entry.organization, entry.location, entry.start, entry.end, entry.title])).toEqual([['Springfield University', 'Springfield', { year: 2010, month: 9 }, { year: 2014, month: 6 }, 'B.Sc. in Computer Science']]);
  });

  it('F2-03 every string of the fallback draft is verbatim in the source', () => {
    const strings = [draft.fullName, draft.headline, ...draft.contacts.map(contact => contact.text), ...draft.sections.flatMap(section => [
      section.title, ...section.items, ...section.blocks.map(block => block.text),
      ...section.entries.flatMap(entry => [entry.title, entry.organization, entry.location, entry.dateText, ...entry.blocks.map(block => block.text)]),
    ])].filter((value): value is string => Boolean(value));
    expect(strings.length).toBeGreaterThan(40);
    expect(strings.filter(value => !source.includes(comparable(value)))).toEqual([]);
  });
});
