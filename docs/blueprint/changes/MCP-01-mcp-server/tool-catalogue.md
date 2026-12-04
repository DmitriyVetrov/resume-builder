# MCP-01 — Tool catalogue v1 (draft)

This is the design draft of [ADR-056](../../decisions/ADR-056-mcp-server.md) §4. At the contract step it
becomes `contracts/mcp/tools.json` (JSON Schemas). From then on that file is the source of truth, and this
page is the human-readable record of the first version.

## Shared conventions

| Topic | Rule |
|---|---|
| Identity | The OAuth token decides the user. No tool takes a user id. |
| Ids | Existing ids come from `get_resume_outline`. New ids are made by the server and returned in the result. A model never sends an id for a new element. |
| Positions | `position` is a zero-based index in the target array; omitted = append at the end. |
| Concurrency | Every write tool requires `expectedVersion`. On a mismatch the server rebases once, if the targeted elements are unchanged; otherwise it returns `conflict` (ADR-056 §4). |
| Text | The Markdown subset: paragraphs separated by a blank line, `- ` bullets (one level), `**bold**`, `*italic*`, `<u>underline</u>`, `[text](https://…)`, a trailing `\` for a line break. Reads return the same format. |
| Dates | `{ "year": 1900–2100, "month": 1–12 \| null }`; an end date may also be `"present"`; `null` = not set. `dateText` (≤ 60), when non-empty, is printed instead of the dates. |
| Write result | `{ resumeId, version, warnings[], editorUrl }`, plus `createdIds` when the call made elements. |
| Errors | `validation` (with a JSON path, the limit and the actual value), `conflict`, `not_found`, `trashed`, `rate_limited` (with `retryAfterSeconds`), `limit_reached` (resume count), `unavailable`. |

## Read tools (`readOnlyHint: true`, scope `resumes:read`)

| Tool | Input | Output |
|---|---|---|
| `list_resumes` | `cursor?` | `items[{ resumeId, title, templateId, updatedAt }]`, `nextCursor`. Active resumes only. |
| `get_resume_outline` | `resumeId` | `version`, `title`, `templateId`, `accentPreset`, `language`, `header { fullName, headline, showPhoto, contacts[{ id, kind, text, url }] }`, `sections[{ sectionId, type, title, hidden, placement, summary }]`. For `entries`, `summary` is `entries[{ entryId, title, organization, start, end, dateText }]`; for `list`, the item count and the first items; for `text` and `inline`, the first 200 characters. |
| `get_section` | `resumeId`, `sectionId` | The full section: `title`, `type`, `hidden`, `placement`, `listColumns`, and `text` (text and inline), `items[{ itemId, text }]` (list), or `labels` and `entries[{ entryId, title, organization, location, start, end, dateText, description, pageBreakBefore }]` (entries). |
| `list_templates` | — | `templates[{ templateId, name, description, columns, sidebar, accents[{ index, name }] }]` from `contracts/mcp/templates.json`. |

## Create (scope `resumes:write`)

| Tool | Input | Notes |
|---|---|---|
| `create_resume` | `title`, `templateId`, `accentPreset?` (0), `language` (`en`\|`es`\|`uk`), `dateFormat?`, `header { fullName, headline, contacts[{ kind, text, url? }] }`, `sections[]` (each as in `add_section`) | One call per resume. The server fills in the template's default layout, ids and defaults, then calls `CreateAsync` with `CreateFromDocument`. It takes no `expectedVersion`. Returns `createdIds` per section and entry. |

## Header (scope `resumes:write`)

| Tool | Input | Notes |
|---|---|---|
| `update_header` | `resumeId`, `expectedVersion`, `fullName?`, `headline?`, `showPhoto?` | A partial update: absent fields stay unchanged. |
| `set_contacts` | `resumeId`, `expectedVersion`, `contacts[{ contactId?, kind, text, url? }]` | Replaces the list. A `contactId` keeps an existing contact's id. |

## Sections (scope `resumes:write`)

| Tool | Input | Notes |
|---|---|---|
| `add_section` | `resumeId`, `expectedVersion`, `type`, `title`, `position?`, `placement?`, and the content for the type: `text` (text and inline), `items[]` (list), `labels?` and `entries[]` (entries) | An `inline` section takes exactly one paragraph. |
| `update_section` | `resumeId`, `expectedVersion`, `sectionId`, `title?`, `hidden?`, `placement?`, `text?`, `items?` | `items` replaces a list section's items. Entries are changed with the entry tools. A field that does not fit the section's type is a `validation` error. |
| `remove_section` | `resumeId`, `expectedVersion`, `sectionId` | `destructiveHint: true`. |
| `move_section` | `resumeId`, `expectedVersion`, `sectionId`, `position` | Reorders sections. |

## Entries (scope `resumes:write`, `entries` sections only)

| Tool | Input | Notes |
|---|---|---|
| `add_entry` | `resumeId`, `expectedVersion`, `sectionId`, `entry { title, organization, location, start, end, dateText?, description }`, `position?` | Returns the new `entryId`. |
| `update_entry` | `resumeId`, `expectedVersion`, `sectionId`, `entryId`, any of `title`, `organization`, `location`, `start`, `end`, `dateText`, `description`, `pageBreakBefore` | A partial update. |
| `remove_entry` | `resumeId`, `expectedVersion`, `sectionId`, `entryId` | `destructiveHint: true`. |
| `move_entry` | `resumeId`, `expectedVersion`, `sectionId`, `entryId`, `position` | Within one section. |
| `replace_entries` | `resumeId`, `expectedVersion`, `sectionId`, `entries[]` | `destructiveHint: true`. Replaces every entry, for example "replace my certificates". |

## Not in v1

Layout settings (font preset, spacing, margins, page size, body font), photo, trash, restore, purge,
snapshots and restore from a snapshot, export, account operations, MCP resources. The user does these in
the editor, which `editorUrl` opens.

## Worked example: "build a resume from this CV"

1. The client extracts the text from the attached file. The file itself never reaches the server.
2. `list_templates` → the model picks `T1` (or asks the user).
3. `create_resume` with the structured content:
   - summary → `text`;
   - experience and education → `entries`;
   - skills → `list`;
   - languages → `inline`.
4. The result gives `editorUrl`. The user opens the editor, checks the preview and pagination, and exports.
5. Follow-ups such as "shorten the summary" or "remove the 2015 internship" run `get_resume_outline`, then
   `update_section` or `remove_entry`.
