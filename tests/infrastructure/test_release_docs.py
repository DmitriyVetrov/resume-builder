"""P15 AC-P15-12, 13, 14 (DOC01, SEC01): the release documents say what the phase claims, and every rehearsed
checklist item points at evidence that exists."""
import re
import unittest

from infra_helpers import ROOT, read

RUNBOOK = 'docs/operations/runbook.md'
CHECKLIST = 'docs/operations/release-checklist.md'
PRIVACY = 'docs/operations/privacy-notice.md'
SUBPROCESSORS = 'docs/operations/sub-processors.md'
DPIA = 'docs/operations/dpia-note.md'
REVIEW = 'docs/phases/P15/architecture/security-review.md'
THREATS = 'docs/phases/P01/architecture/threat-model.md'
ALERT_NAMES = ('purge-pending', 'lifecycle-pending', 'trash-pending', 'mail-deferred', 'job-failed', 'request-failed', 'login-failures', 'pdf-failures', 'availability')
KINDS = ('rehearsed', 'go-live', 'manual')


def headings(text):
    return [h.strip().lower() for h in re.findall(r'^#{2,3} (.+)$', text, re.M)]


def checklist_rows(text):
    rows = []
    for line in text.splitlines():
        cells = [c.strip() for c in line.strip().strip('|').split('|')]
        if line.startswith('|') and len(cells) >= 5 and re.fullmatch(r'R-\d{2}', cells[0]):
            rows.append(cells)
    return rows


def checklist_problems(text):
    problems = []
    rows = checklist_rows(text)
    if len(rows) < 20:
        problems.append(f'{len(rows)} checklist rows')
    for row in rows:
        ident, _, kind, evidence = row[0], row[1], row[2], row[3]
        if kind not in KINDS:
            problems.append(f'{ident} kind {kind!r}')
            continue
        paths = re.findall(r'`([^`]+)`', evidence)
        if kind == 'rehearsed':
            existing = [p for p in paths if '/' in p and (ROOT / p.split('#')[0].split(' ')[0]).exists()]
            if not existing:
                problems.append(f'{ident} has no existing evidence path in {evidence!r}')
        elif kind in ('go-live', 'manual') and not paths:
            problems.append(f'{ident} names no command or procedure')
    return problems


class ReleaseDocsTests(unittest.TestCase):
    def test_doc01_runbook_has_the_release_procedures(self):
        text = read(RUNBOOK)
        found = ' | '.join(headings(text))
        for section in ('deployment', 'rollback', 'incident response', 'alerts'):
            self.assertIn(section, found)
        self.assertIn('72 hours', text)
        for name in ALERT_NAMES:
            self.assertIn(name, text, f'alert {name} not in the runbook')
        self.assertRegex(text, r'N = 4')
        self.assertNotIn('**P15**', text, 'a P15 placeholder is still open in the runbook')

    def test_doc02_every_checklist_item_has_evidence_or_an_owner_step(self):
        text = read(CHECKLIST)
        self.assertEqual([], checklist_problems(text))
        kinds = {row[2] for row in checklist_rows(text)}
        self.assertEqual(kinds, set(KINDS))

    def test_doc02_negative_a_missing_evidence_file_is_caught(self):
        row = '| R-01 | Item | rehearsed | `docs/phases/P15/qa-evidence/does-not-exist.txt` | PASS |'
        self.assertTrue(any('R-01' in p for p in checklist_problems(row)))
        row = '| R-02 | Item | go-live | the owner does it | — |'
        self.assertTrue(any('R-02' in p for p in checklist_problems(row)))

    def test_doc03_privacy_notice_sub_processors_and_dpia(self):
        notice = read(PRIVACY)
        for phrase in ('30 days', '24 hours', 'Anthropic', 'United States', '[CONTROLLER', 'not verified'):
            self.assertIn(phrase, notice)
        table = read(SUBPROCESSORS)
        names = [c.split('|')[1].strip() for c in table.splitlines() if c.startswith('| ') and not c.startswith('| Sub-processor') and not c.startswith('|---')]
        self.assertGreaterEqual(len(names), 4)
        for name in names:
            self.assertIn(name, notice, f'{name} is in the record but not in the notice')
        self.assertIn('ADR-012 Amendment 1', read(DPIA))

    def test_sec01_security_review_covers_every_threat(self):
        ids = sorted(set(re.findall(r'^\| (T-[A-Z]{2}-\d{2}) \|', read(THREATS), re.M)))
        self.assertGreater(len(ids), 20)
        review = read(REVIEW)
        for ident in ids:
            self.assertRegex(review, rf'\| {ident}\b', f'{ident} has no row in the security review')
        self.assertRegex(review, r'\| T-RE-01\b[^\n]*\| Closed')
        for line in review.splitlines():
            if re.search(r'\|\s*(blocker|critical)\s*\|', line, re.I):
                self.assertNotRegex(line, r'\|\s*Open', line)


if __name__ == '__main__':
    unittest.main()
