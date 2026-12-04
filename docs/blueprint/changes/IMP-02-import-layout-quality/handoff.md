# IMP-02 — Handoff for the executing session

Read this first, then [plan.md](plan.md), [decisions.md](decisions.md), [test-plan.md](test-plan.md),
`docs/blueprint/AGENT-WORKFLOW.md` and IMP-01's folder (`../IMP-01-cv-import/`: plan, decisions DD-IMP-06/07/11/23/27,
qa-report "AC-IMP-08 run").

## 1. Owner decisions (2026-11-21, final)

| ID | Decision |
|---|---|
| O-1 | Do IMP-02 as a separate, fully specified change, executed in its own session (Opus 5.5, effort xhigh). |
| O-2 | The executing session may use the owner's Anthropic key for AC-IMP2-06 (AC-IMP-08 rerun) and AC-IMP2-10 (live eval): **at most 9 live imports in total**. The key file and the reference CV path are given in the session's launch prompt, not in the repository. |
| O-3 | Everything else is delegated (ADR-051 S-5): decisions are recorded as `DELEGATED-DEFAULT` in `decisions.md`, and the owner is not asked mid-change. The six ADR-051 §C stop conditions still apply. |
| O-4 | Merge IMP-01 and IMP-02 into `main` at the end (plan "Merge"), then stop. MCP-01 is not touched. |

## 2. Secrets and personal data (binding)

- The key file holds one line, `Anthropic__ApiKey=…`. Pass it **only** to the API process environment of the
  acceptance stack, e.g. `set -a; . <keyfile>; set +a` in the subshell that starts the API, then `unset`.
  Never print it, echo it, `cat` it, pass it as a command argument, log it or write it to any file.
  - Before finishing, check that no process still holds it: `pgrep -af dotnet` and the stack's `down`.
- The reference CV is the owner's own personal data:
  - Its text, the extracted source, the model's draft and the stored document stay in the session's scratchpad.
  - Nothing of it goes into the repository, test names, fixtures, commit messages or `code-review` input.
  - `qa-report.md` gets only field-level counts and pass/fail (as the 2026-11-21 section does).
- The Codex reviewer gets the diff only. The diff must not contain CV content (rule 03).

## 3. What the reference CV looks like (geometry only)

US Letter (612 × 791 pt), 2 pages, **untagged**, embedded fonts, body text 9–10 pt, line pitch 12 pt,
bullets are the glyph `•` with a hanging indent of +11 pt. Coordinates are `x` from the left and `y` from the top.

Page 1:
- **Header**: name (bold, large) and headline at x = 24, left. Four contact lines at x = 431, right, one per line, the
  last one a link annotation. They share the vertical band y = 16–90.
- **Summary**: heading at x = 32, then a paragraph running full width (x = 32–576).
- **Technical Skills**: heading, then a **3 × 3 grid with 8 items** (the last cell empty).
  - Cell x-starts: 32, 224, 416 (glyph). Continuation lines are at x + 11.
  - Row tops: y = 266, 306, 334. Items wrap to 1–3 lines. The gaps between cells are ~25 pt.
  - Each item starts with a bold label, e.g. `<b>Label</b>: text` or `<b>Label</b> (x): text`.
- **Experience**: heading at x = 32, then a **two-cell table**, one row per entry, 4 rows on page 1 and 2 more on
  page 2. A row split across the page boundary does not occur in this CV, but the fixture must cover it.
  - Left cell, x = 32 to at most 131:
    - organisation, bold 11, which may wrap to 2 lines;
    - location, 1 or 2 lines, e.g. "City, Country" then "(On-Site)";
    - dates "Mon YYYY - Mon YYYY" or "Mon YYYY - Present".
  - Right cell, x = 150 to 587:
    - title, bold 11, with its top aligned with the organisation's within ~1 pt;
    - 2–5 bullets, each 1–3 lines, with the glyph at x = 150 and continuation lines at x = 161;
    - a final paragraph `<b>Stack</b>: …` at x = 150 that may wrap at x = 150.
  - The ~19 pt gutter (131 → 150) holds for the whole section. The section heading's line (x = 32–114) does
    not cross it.
  - Between rows the vertical gap is ~15 pt, against a 12 pt line pitch. Do not rely on it. Rely on the
    aligned tops of the two cells.

Page 2:
- The table continues: 2 rows of Experience.
- **Education** uses the same table geometry: left cell with institution, city and date; right cell with
  degree, institute, URL and a thesis line.
- **Languages**: a full-width paragraph with bold language names separated by ` | `. One of the separators
  is ` & `.

What IMP-01's `analyze()` makes of it:
- `layoutHint.columns = 1`, because the full-width summary and the Languages paragraph cross every
  candidate gutter.
- `linesOf` sorts by baseline across both cells, so you get, in order:
  title → first bullet line 1 → location line 2 → first bullet line 2 → dates → …
- In the grid, row 1's three glyph lines come first, then the continuation lines of the three cells.
- The header is read correctly today (the name and the contacts are separate lines) and must stay so.

## 4. Recommended approach for S3 (not binding; record what you choose)

Work inside each region that `analyze()` already produces (header, main, sidebar), per page:

1. **Bands.** A band is a maximal vertical run of lines inside which there is a vertical gutter.
   - A gutter is an x-interval of at least ~1.5 em (body size) that no run crosses.
   - Each side of it needs at least two lines with letters.
   - Any line that crosses the gutter ends the band: a full-width paragraph, a heading wider than the left
     cell, the next section.
   - Several gutters in one band give several cells (the grid).
2. **Rows.** Inside a band, a row starts at every y where **each** cell starts a new block, with top lines
   aligned within ~0.5 em. A new block is a glyph line or a bold line after a gap. Lines above the first
   aligned row keep plain y order: the section heading.
3. **Emission.** Row by row. Inside a row, cell by cell from left to right. Inside a cell, top to bottom.
   - The table gives: left cell (organisation, location, dates), then right cell (title, bullets, Stack).
   - The grid gives row-major items.
4. **Guards** against today's correct readings:
   - right-aligned dates on a title's baseline: one line on the right, not two lines, so not a cell;
   - contact rows;
   - T1's timeline dots and T4's panel, already handled by DD-IMP-23.

   S0's characterization goldens are the arbiter.
5. **Across pages.** Each page is analysed on its own. A row whose right cell continues at the top of the
   next page simply continues there in reading order. The fixture pins that the continuation stays after its
   row.

The model also gets a hint from this. The line tags (`[M …]`) are unchanged. Do not add a new tag
vocabulary: the prompt is out of scope.

## 5. Running AC-IMP2-06 (the AC-IMP-08 rerun)

Same harness as the 2026-11-21 run:
- the P13 real stack from a copy on port 4192, because 4190 is fetch-blocked;
- API in Production with the key in its environment only;
- Chromium from the pinned Playwright Docker image;
- import of the reference CV, then capture of the `POST /resume-imports/structure` request and response to
  the scratchpad;
- field tally against the PDF (`pdftotext -bbox-layout` for the geometry).

The memories "Real-stack QA harness" and "CI false failures" apply (a stale API on 5090 fakes 500s; stop by
PID; known non-diff failures).

Pass rule: plan.md AC-IMP2-06. Record in IMP-01's `qa-report.md`:
- a new section "AC-IMP-08 rerun — <date>": setup, model path (escalated or not), tokens, the tally table;
- the verdict line.

Keep the 2026-11-21 section unchanged as history. Screenshots stay in the scratchpad, because they show
the owner's CV.
