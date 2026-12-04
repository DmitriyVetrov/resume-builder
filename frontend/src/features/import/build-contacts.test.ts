import { describe, expect, it } from 'vitest';
import { buildDocument, type BuildContext } from './build';
import type { ImportDraft } from './types';

/**
 * IMP-02 L-01…L-04 (AC-IMP2-07, DD-IMP2-06): a contact drawn as a link keeps the link's own target when it is safe and
 * differs from the URL derived from the text; otherwise `url` stays null and the editor derives it (FR-HDR-04).
 */
const context: BuildContext = { columns: 1, sidebarSide: null, warnings: [], droppedImages: 0, photo: false, basic: false, sourceCapped: false };
const draft = (contacts: ImportDraft['contacts']): ImportDraft => ({ fullName: 'Alex Sample', headline: null, contacts, language: 'en', sections: [] });
const contactsOf = (contacts: ImportDraft['contacts']) => buildDocument(draft(contacts), context).document.header.contacts.map(item => [item.text, item.kind, item.url]);

describe('contact links (AC-IMP2-07)', () => {
  it('L-01 link text that is not its target: the text and the target are both kept', () => {
    expect(contactsOf([{ text: '<a href="https://example.com/in/alex">LinkedIn</a>', kind: 'link' }])).toEqual([['LinkedIn', 'link', 'https://example.com/in/alex']]);
  });

  it('L-02 a target the text already derives stays derived (url null)', () => {
    expect(contactsOf([{ text: '<a href="https://example.com/alex">example.com/alex</a>', kind: 'link' }])).toEqual([['example.com/alex', 'link', null]]);
    expect(contactsOf([{ text: '<a href="mailto:alex.sample@example.com">alex.sample@example.com</a>', kind: 'email' }])).toEqual([['alex.sample@example.com', 'email', null]]);
  });

  it('L-03 an unsafe target is dropped and the text kept', () => {
    expect(contactsOf([{ text: '<a href="javascript:alert(1)">Portfolio</a>', kind: 'link' }])).toEqual([['Portfolio', 'link', null]]);
  });

  it('L-04 plain contacts build exactly as D-01 expects', () => {
    expect(contactsOf([{ text: 'alex.sample@example.com', kind: 'email' }, { text: 'example.com/alex', kind: 'link' }, { text: 'Work permit S', kind: 'other' }]))
      .toEqual([['alex.sample@example.com', 'email', null], ['example.com/alex', 'link', null], ['Work permit S', 'other', null]]);
  });
});
