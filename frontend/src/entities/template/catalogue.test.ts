import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { expect, it } from 'vitest';
import { blankResumeDocument } from '../resume';
import { TEMPLATES } from './index';

/** FT-01 (MCP-01, DD-MCP-09): the MCP server's template catalogue is data in `contracts/`, and it must say what this registry says. */
type Catalogue = {
  newResumeDefaults: { language: string; dateFormat: string; showPhoto: boolean; bodyFont: string | null };
  templates: { templateId: string; name: string; columns: number; sidebar: 'left' | 'right' | null; accents: { index: number; name: string }[]; defaults: Record<string, unknown> }[];
};
const catalogue = JSON.parse(readFileSync(resolve(process.cwd(), '../contracts/mcp/templates.json'), 'utf8')) as Catalogue;

it('FT-01 templates.json equals the template registry', () => {
  expect(catalogue.templates.map(t => t.templateId)).toEqual(TEMPLATES.map(t => t.id));
  for (const definition of TEMPLATES) {
    const entry = catalogue.templates.find(t => t.templateId === definition.id)!;
    expect(entry.name).toBe(definition.name);
    expect(entry.accents).toEqual(definition.accents.map((accent, index) => ({ index, name: accent.name })));
    expect(entry.defaults).toEqual(definition.defaults);
    expect(entry.columns).toBe(definition.zones ? 2 : 1);
    expect(entry.sidebar).toBe(definition.zones ? definition.zones.side ?? 'right' : null);
  }
});

it('FT-01 the new-resume defaults equal the editor blank resume', () => {
  const blank = blankResumeDocument();
  expect(catalogue.newResumeDefaults).toEqual({ language: blank.language, dateFormat: blank.dateFormat, showPhoto: blank.header.showPhoto, bodyFont: blank.layout.bodyFont });
});
