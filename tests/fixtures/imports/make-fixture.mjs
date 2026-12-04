// IMP-01 E2E fixtures: a synthetic two-column CV (fictional person), a PDF without a text layer, and the TXT
// is hand-written in the §9 shape. IMP-02 adds `table-cv.pdf`: a skills grid and an experience table inside one
// column (S2). Run from the repository root: node tests/fixtures/imports/make-fixture.mjs
import { createWriteStream, readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const { default: PDFDocument } = await import(resolve(here, '../../../frontend/node_modules/pdfkit/js/pdfkit.js'));
const photo = readFileSync(resolve(here, '../resumes/photo.jpg'));
const fixed = { CreationDate: new Date('2026-11-15T00:00:00Z'), ModDate: new Date('2026-11-15T00:00:00Z'), Producer: 'IMP-01 fixture', Creator: 'IMP-01 fixture' };

const font = face => readFileSync(resolve(here, `../../../frontend/src/assets/fonts/roboto/${face}.ttf`));
const pending = [];
function save(name, draw, size = 'A4') {
  const doc = new PDFDocument({ size, margin: 0, info: fixed });
  // Embedded Roboto: the standard PDF fonts cannot encode "●".
  doc.registerFont('Regular', font('regular')); doc.registerFont('Bold', font('bold')); doc.registerFont('Italic', font('italic'));
  const out = createWriteStream(resolve(here, name));
  pending.push(new Promise(done => out.on('finish', done)));
  doc.pipe(out);
  draw(doc);
  doc.end();
}
const write = (doc, value, x, y, size = 9, face = 'Regular', link) => doc.font(face).fontSize(size).fillColor('#222222').text(value, x, y, { lineBreak: false, ...(link ? { link } : {}) });

save('synthetic-cv.pdf', doc => {
  doc.rect(20, 20, 172, 802).fill('#F2F6F7');
  doc.image(photo, 66, 30, { width: 80, height: 80 });
  write(doc, 'CONTACT', 31, 125, 8.5, 'Bold');
  write(doc, '● alex.sample@example.com', 31, 141);
  write(doc, '● Springfield', 31, 153);
  write(doc, 'SKILLS', 31, 185, 8.5, 'Bold');
  write(doc, 'Kubernetes', 31, 201, 9, 'Bold');
  write(doc, 'Advanced', 31, 213);
  write(doc, 'Alex Sample', 211, 30, 22, 'Bold');
  write(doc, 'Platform Engineer', 211, 58, 13, 'Bold');
  write(doc, 'Builds platforms that product teams enjoy using.', 211, 85);
  write(doc, 'WORK EXPERIENCE', 211, 115, 11, 'Bold');
  write(doc, 'Platform Engineer | 2024 - Present', 211, 135, 9, 'Bold');
  write(doc, 'Example Systems · Springfield', 211, 147, 9, 'Italic');
  write(doc, '● Ran the platform for twelve teams.', 211, 161);
  write(doc, '● Cut build times in half.', 211, 173);
});
// IMP-02 S2: an untagged US Letter CV with the geometry of a table-and-grid CV (IMP-02 handoff §3), all text invented.
// One column on the page (the summary and Languages run full width), and inside it a 3 × 3 skills grid with 8
// bulleted items and an experience table: a narrow left cell (organisation, location, dates) beside a wide right
// cell (title, bullets, a Stack paragraph). Row 4 is split by the page break. Lines are wrapped by measured width.
const BODY = 9.5;
const PITCH = 12;
const BOTTOM = 760;
function wrap(doc, words, width, first = 0) {
  const lines = [];
  let line = '';
  for (const word of words.split(' ')) {
    const next = line ? `${line} ${word}` : word;
    if (line && doc.widthOfString(next) > width - (lines.length ? 0 : first)) { lines.push(line); line = word; } else line = next;
  }
  if (line) lines.push(line);
  return lines;
}
/** A line of runs: [text, face, link?] pieces set one after another from x. */
function runs(doc, pieces, x, y) {
  let at = x;
  for (const [value, face, link] of pieces) {
    doc.font(face).fontSize(BODY);
    write(doc, value, at, y, BODY, face, link);
    at += doc.widthOfString(value);
  }
}
/** Text after an optional label wrapped to `width`; a label is [text, face] runs, so a bold word may be split mid-word. */
function rich(doc, label, rest, x, y, width, indent = 0) {
  const labelWidth = label.reduce((sum, [piece, face]) => sum + doc.font(face).fontSize(BODY).widthOfString(piece), 0);
  doc.font('Regular').fontSize(BODY);
  const lines = wrap(doc, rest, width - indent, labelWidth);
  lines.forEach((line, index) => {
    if (index === 0) runs(doc, [...label, [label.length && !/^[:,]/.test(line) ? ` ${line}` : line, 'Regular']], x + indent, y);
    else write(doc, line, x + indent, y + index * PITCH, BODY);
  });
  return lines.length;
}
/** A bullet: the glyph at x, its text and continuation lines at x + 11 (a hanging indent). As in the reference
 * geometry, the glyph is set larger than the text, so a glyph line and its continuation differ in size. */
function bullet(doc, label, rest, x, y, width) {
  write(doc, '•', x, y - 1, 11);
  return rich(doc, label, rest, x, y, width, 11);
}
function paragraph(doc, text, x, y, width, face = 'Regular') {
  doc.font(face).fontSize(BODY);
  const lines = wrap(doc, text, width);
  lines.forEach((line, index) => write(doc, line, x, y + index * PITCH, BODY, face));
  return lines.length;
}
const heading = (doc, value, y) => write(doc, value, 32, y, 11, 'Bold');

const b = value => [value, 'Bold'];
const GRID = [
  [[b('Languages')], ': Go, Python, Bash'],
  [[b('Cloud')], '(public): Northwind Cloud, Contoso Cloud, object storage, managed queues'],
  [[b('Observability')], ': metrics, tracing, log pipelines, alert routing, on-call rotations and runbooks'],
  [[b('Containers')], ': Kubernetes, Helm, Kustomize, container image builds'],
  [[b('Delivery')], ': GitOps, canary releases'],
  [[b('Data')], '(ops): Postgres, Redis, Kafka, backups and restore drills'],
  [[b('Security')], ': secrets rotation, image signing, SBOM checks'],
  // The label set as two bold runs split mid-word, as some CV builders write it.
  [[b('Othe'), b('r')], ': Terraform, Ansible'],
];
const ROWS = [
  { organisation: 'Northwind Labs', location: ['Springfield, Freedonia', '(Remote)'], dates: 'Mar 2023 - Present', title: 'Staff Site Reliability Engineer',
    bullets: ['Moved forty services from hand-built virtual machines to a shared cluster with per-team namespaces and quotas', 'Cut the median deploy time from forty minutes to six by caching builds', 'Wrote the incident review template every team now uses'],
    stack: 'Kubernetes, Terraform, Go, Postgres, Grafana, Northwind Cloud load balancers, managed queues and object storage' },
  { organisation: 'Acme & Sons, North Branch', location: ['Shelbyville'], dates: 'Jan 2020 - Feb 2023', title: 'Build & Release Engineer',
    bullets: ['Replaced nightly release trains with trunk-based delivery and feature flags across six product teams', 'Kept the artifact registry within its storage budget by pruning stale images'],
    stack: 'Jenkins, GitLab CI, Bash, Python, Artifactory' },
  { organisation: 'Initech', location: ['Capital City', '(Hybrid)'], dates: 'May 2018 - Dec 2019', title: 'Platform Engineer',
    bullets: ['Built the self-service portal that creates a repository, a pipeline and a staging environment in one step', 'Ran the on-call rotation for the shared platform', 'Automated certificate renewal for two hundred internal hosts', 'Documented the recovery drill for the primary database'],
    stack: 'Ansible, Terraform, Postgres, HAProxy' },
  { organisation: 'Globex Systems', location: ['Ogdenville'], dates: 'Jun 2016 - Apr 2018', title: 'Systems Engineer',
    bullets: ['Consolidated three monitoring stacks into one with shared dashboards and alert rules for every service', 'Migrated the mail relay to a managed service', 'Scripted the quarterly access review'],
    stack: 'Nagios, Prometheus, Bash, Debian' },
  { organisation: 'Vandelay Industries', location: ['Springfield, Freedonia', '(On-Site)'], dates: 'Feb 2014 - May 2016', title: 'Junior Operations Engineer',
    bullets: ['Kept the build farm running for the import and export desktop applications across two offices and a warehouse', 'Wrote the first backup verification job'],
    stack: 'Windows Server, PowerShell, Bacula' },
];

save('table-cv.pdf', doc => {
  for (const face of ['Regular', 'Bold']) doc.font(face);
  // Header: name and headline left; four contacts right, one per line, the last a link whose text is not its target.
  write(doc, 'Morgan Avery', 24, 18, 24, 'Bold');
  write(doc, 'Site Reliability Engineer | Platform', 24, 52, 12, 'Bold');
  write(doc, 'morgan.avery@example.com', 430, 18);
  write(doc, '+1 555 010 0200', 430, 32);
  write(doc, 'Springfield, Freedonia', 430, 46);
  write(doc, 'LinkedIn', 430, 60, BODY, 'Regular', 'https://example.com/in/morgan-avery');
  heading(doc, 'SUMMARY', 96);
  let y = 116 + PITCH * paragraph(doc, 'Site reliability engineer with ten years of keeping shared platforms boring: clusters, delivery pipelines and the alerting that wakes the right person. Moves teams from hand-built servers to self-service platforms without a freeze, and writes the runbooks that let the next engineer sleep through the night.', 32, 116, 544);

  // Skills: a 3 × 3 grid of 8 items with the last cell empty. Cells start at 36 / 214 / 398, 25 pt apart.
  heading(doc, 'TECHNICAL SKILLS', y + 14);
  y += 38;
  const cells = [[36, 153], [214, 159], [398, 178]];
  for (let row = 0; row < 3; row++) {
    let lines = 0;
    for (let cell = 0; cell < 3; cell++) {
      const item = GRID[row * 3 + cell];
      if (item) lines = Math.max(lines, bullet(doc, item[0], item[1], cells[cell][0], y, cells[cell][1]));
    }
    y += lines * PITCH + 4;
  }

  // Experience: a two-cell table, left cell 32–132, right cell from 152 (a 20 pt gutter). Tops aligned per row.
  heading(doc, 'EXPERIENCE', y + 14);
  y += 42;
  let split = false;
  const tableRow = (row, top) => {
    doc.font('Bold').fontSize(10.5);
    const organisation = wrap(doc, row.organisation, 100);
    organisation.forEach((line, index) => write(doc, line, 32, top + index * PITCH, 10.5, 'Bold'));
    let left = top + 5 + organisation.length * PITCH;
    for (const line of [...row.location, row.dates]) { write(doc, line, 32, left, BODY); left += PITCH; }
    write(doc, row.title, 152, top, 10.5, 'Bold');
    let right = top + 22;
    const room = (lines) => {
      if (right + lines * PITCH <= BOTTOM) return;
      doc.addPage({ size: 'LETTER', margin: 0 });
      right = 18;
      split = true;
    };
    for (const text of row.bullets) {
      doc.font('Regular').fontSize(BODY);
      room(wrap(doc, text, 424 - 11).length);
      right += bullet(doc, [], text, 152, right, 424) * PITCH + 4;
    }
    room(2);
    right += rich(doc, [b('Stack')], `: ${row.stack}`, 152, right - 4, 424) * PITCH - 4;
    // The next row's top 15 pt below the last line's top (a 12 pt pitch). After a page break the left cell's
    // bottom is on the previous page.
    return (split && row === ROWS[3] ? right : Math.max(left, right)) + 3;
  };
  for (const [index, row] of ROWS.entries()) {
    if (index === 4 && !split) throw new Error('table-cv: row 4 must be split by the page break');
    y = tableRow(row, y);
    // Row 4 starts low enough on page 1 for its right cell to continue at the top of page 2.
    if (index === 2) y = Math.max(y, 700);
  }

  heading(doc, 'EDUCATION', y + 14);
  y += 42;
  write(doc, 'Springfield University', 32, y, 10.5, 'Bold');
  ['Springfield', 'Sep 2010 - Jun 2014'].forEach((line, index) => write(doc, line, 32, y + 17 + index * PITCH, BODY));
  write(doc, 'B.Sc. in Computer Science', 152, y, 10.5, 'Bold');
  ['Faculty of Applied Computing', 'https://example.com/thesis', 'Thesis: Scheduling batch jobs on shared clusters'].forEach((line, index) => write(doc, line, 152, y + 14 + index * PITCH, BODY));
  y += 70;

  heading(doc, 'LANGUAGES', y);
  // One paragraph over two lines: bold names, ` | ` separators and one ` & `.
  runs(doc, [b('English'), [' - Native | ', 'Regular'], b('Spanish'), [' - Fluent, worked two years in Ogdenville with a Spanish-speaking support team |', 'Regular']], 32, y + 22);
  runs(doc, [b('Freedonian'), [' & ', 'Regular'], b('Latin'), [' - Reading', 'Regular']], 32, y + 22 + PITCH);
}, 'LETTER');

save('no-text.pdf', doc => { doc.image(photo, 50, 50, { width: 200, height: 200 }); });
await Promise.all(pending);
