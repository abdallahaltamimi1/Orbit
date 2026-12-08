# Curriculum extraction and custom lessons

This note explains two connected features: how ORBIT turns a stored textbook into curriculum units and lessons (admin), and how a
teacher creates a lesson when the official list has no match (custom lesson). It is written for the project owner, who is learning.

## 1. The problem

* A national textbook was stored for Grade 9 Physics (152 chunks of text), but the curriculum tree stopped at the **Subject**.
* The teacher's *Create Lesson* page needs an official **Lesson** node, so teachers had nothing to choose.
* Typing the units and lessons by hand is slow and error-prone, and the book already prints them in its table of contents.

## 2. Admin: extraction with review (nothing is published automatically)

```
stored book (chunks)           AiCurriculumExtractionService                 admin review page            curriculum tree
-------------------   ->  find contents -> ask model (JSON) -> check  ->  edit / reorder / add / remove -> publish ONLY new nodes
                          every title against the printed text            (Draft, JSON in ai.CurriculumExtractions)   (ai.CurriculumNodes)
```

| Step | Where | What happens |
| --- | --- | --- |
| Find the contents | `CurriculumTocReader.FindTableOfContents` | Looks at the first 25 pages for dotted leader lines ("Title ........ 46"). Chunks overlap on purpose, so the shared text is removed when they are joined. |
| Read it | `AiCurriculumExtractionService.ProposeAsync` | Sends the contents text to the **same local Ollama model** the rest of ORBIT uses (no new provider). The answer must be JSON. |
| Never invent | `CurriculumTocReader.CheckAgainstToc` | A unit or lesson is kept only if its title is really printed in the contents; a page number is kept only if the book prints it right after the title. Anything else is dropped and counted in a warning. |
| Fallback | `CurriculumTocReader.ParseWithPattern` | If the model is down or gives nothing usable, a fixed pattern reads the same text (units start with "الوحدة" / "Unit", lessons with "الدرس" / "Lesson"). The draft says which method was used. |
| Draft | `ai.CurriculumExtractions` | One open draft per book version. The real tree is **not** touched. Repeating the extraction keeps the draft unless the admin chooses "run again". |
| Review | `/admin/ai/curriculum/extractions/{id}` | Edit titles (both languages), edit pages, add or remove units and lessons, reorder with arrows. Entries already in the curriculum are shown read-only. |
| Publish | `PublishAsync` | In one transaction: adds **only** units and lessons that do not exist yet (matched by title, ignoring numbering words and Arabic letter variants). Existing nodes keep their names, order and active state. |

Titles are stored exactly as printed. The other language field starts as a copy (the tree requires both names); the admin may add a translation. ORBIT never translates by itself.

Extraction runs in three ways: automatically after a textbook finishes processing (draft only), from the textbook page ("Extract units and lessons"), and from the curriculum structure page (subject menu) for books that were uploaded earlier.

### Data added (one additive migration: `CurriculumExtractionAndCustomLessons`)

* `ai.CurriculumExtractions` — the draft/published/discarded runs (proposal as JSON, status, method, who and when).
* `ai.CurriculumNodes` — three nullable columns: `ExtractionId`, `SourcePageStart`, `SourcePageEnd` (where a unit or lesson came from).
* `ai.TeacherStudioDrafts` — `LessonSource` (`Official` or `Custom`) and `UnitTitle`.

Nothing is deleted or rewritten. The migration has **not** been applied to `ORBIT_Development` (approval needed).

## 3. Teacher: one shared context for Create Lesson and Prepare Lesson

* The teaching assignment stays optional. Picking one fills subject and grade by **the school subject's catalog link and the grade's numeric level**; names are only a fallback for hand-typed subjects.
* Subject and grade can be chosen independently. Unit and lesson lists fill automatically and reset when their parent changes.
* Units show their semester when the grade has books for more than one semester.
* The official lesson is the default. When the official list has no match (or does not exist yet) the form shows two boxes: unit title (optional) and lesson title.

### Custom lessons

* The server checks the grade, the unit and both titles again; titles are cleaned (control characters, spaces, 160 characters).
* The draft stores `LessonSource = Custom`, the typed unit and the lesson title. The draft's curriculum node is the **Subject** node, which still fixes edition, grade and subject. **No curriculum node is ever created or changed from teacher input.**
* The AI engine is the same: `TeacherStudioService` → `RagService`. It searches only authorized sources with the typed title. If no approved source covers the title the result is **"no lesson"** with a clear message (`CustomNoSources`), never general content presented as curriculum.
* A custom lesson is labelled "Custom lesson — not an official curriculum lesson" on its page and in Word, PowerPoint and print output.
* Quotas, subscriptions, school isolation and source authorization are unchanged because the same service runs them.

## 4. The `physcis` / `physics` mismatch

See `docs/curriculum-subject-code-correction.sql` (prepared, not applied). The Grade 9 Physics subject node and its source both carry `physcis`;
the school catalog says `physics`. Retrieval is not affected because node and source agree with each other. Only comparing with the school
subject catalog needed help, so `CurriculumSubjectCodes` treats the known misspelling as the same subject. After the data is corrected the code keeps working.

## 5. Files to study

| File | Responsibility |
| --- | --- |
| `Orbit.Web/Ai/Admin/CurriculumTocReader.cs` | Pure rules: find, read and check a table of contents; compare titles. Easy to test. |
| `Orbit.Web/Ai/Admin/AiCurriculumExtractionService.cs` | Draft, edit, publish, discard; talks to the model and the database. |
| `Orbit.Web/Areas/Admin/Views/AdminAiCurriculum/Extraction.cshtml` + `wwwroot/admin/curriculum-extraction.js` | The review page. |
| `Orbit.Web/Ai/TeacherStudio/TeacherLessonCatalog.cs` | What a teacher may pick; assignment matching. |
| `Orbit.Web/Controllers/TeacherLessonsController.cs` | Validates official or custom lessons on the server. |
| `Orbit.Web/wwwroot/teacher-lessons/lesson-forms.js` | Dependent lists and the typed fallback. |
| `tests/AiIntegrationChecks/CurriculumExtractionChecks.cs` | Automated checks (pure rules + isolated database). |

## 6. Reliable lesson generation (findings and fixes)

**Root cause of "no valid lesson structure" with the real model (gemma3:4b).** It was not caused by the extraction work: the committed code
failed in exactly the same way when replayed against the same book. Three independent problems stacked up:

1. **Output limit.** `RagService` asked the model for the chat default of 700 tokens. A seven-section Arabic lesson needs about 1,500-2,000, so
   the answer was cut off in section 4 ("The answer reached the length limit"). `AiRequest.MaxOutputTokens` now lets a feature ask for more
   (lesson 2,000, preparation 2,600, one section 900), and the Development context window is 8,192 tokens so prompt plus answer fit.
2. **Reader too strict.** The model writes `**1. الأهداف:** [S1]` or `## 1. ...`, but the parser accepted only plain `1. Heading`; a numbered list
   inside a section was also counted as a heading. `TeacherStudioParser` now accepts markdown decoration, looks for the expected numbers in
   order, ignores nested lists, and leaves out a surplus section the model added. The same rules still apply: every section, in order, with a
   body of a sensible size, otherwise the answer is refused.
3. **Retrieval hit the contents page.** A lesson title is printed in the table of contents, so the contents chunk ranked first and the lesson
   was written from it (and a lesson built from a page of dots is not a lesson).

**Fixes.** The prompt now asks for plain numbered headings, short sections and the sources' own wording. One bounded retry (2 attempts in
total) is made when the answer cannot be read or when the grounding guard discards it as unsupported; both attempts pass the same checks and
each counts against the quota. Nothing is accepted that fails validation.

**Page ranges.** Printed page numbers equal the PDF page numbers stored on chunks (checked against the English subtitle of every lesson:
printed p.10 = chunk pages 10-11, p.19 = 18-19/19-20, p.30 = 29-30, p.46 = 45-46, p.54 = 53-54, p.66 = 65-66, p.76 = 75-76). A chunk's range
may span two pages, so a chunk counts when it overlaps the lesson's range. `RetrievalHint` (`Orbit.Ai.Retrieval.PageHint`) ranks chunks of
the lesson's own book and pages up, and contents pages (lines of dots) far down. Without page metadata, or for a custom lesson, only the
contents pages are ranked down and meaning decides the rest. Authorization is untouched: the store filters chunks before ranking, and the
contents chunks stay stored because extraction needs them.

## 7. Applying the migration and the subject-code correction to `ORBIT_Development` (done 2026-12-08, owner-approved)

Every step below was rehearsed first on a restored copy of the database and checked against the isolated catalog that the application's own
EF migration chain built. Nothing was reset or reseeded.

1. **Backup**: `BACKUP DATABASE ... WITH CHECKSUM` to `C:\Users\Public\Documents\ORBIT_Development_PreCurriculumExtraction_20261208.bak`,
   `RESTORE VERIFYONLY ... WITH CHECKSUM` passed, SHA-256 recorded next to the other evidence in
   `C:\Projects\ORBIT-backups\curriculum-integration-20261208\`.
2. **Fingerprint** (read only): migration history, row count and `CHECKSUM_AGG(BINARY_CHECKSUM(*))` of every table, before and after.
3. **Dependencies of the wrong code `physcis`** (every character column of every table scanned): 1 Subject node (`Code` and `NameEn`),
   1 knowledge source (`Subject`), and 1 historical text line in `ai.AdminAudit.Detail`. Drafts and learning sessions: 0 rows. The audit
   line is history and is deliberately left unchanged. No `physics` subject existed, so the correction cannot create a duplicate.
4. **Rehearsal** on a restore of the backup (`ORBIT_Curriculum_Rehearsal_20261208`): the migration script, then the correction (dry run first:
   changes nothing). The resulting schema of the three touched tables was identical to the one EF built on the isolated catalog;
   `DBCC CHECKDB` clean; no untrusted foreign key; the 152 textbook chunks and the source-to-node link intact.
5. **Migration script**: a plain `dotnet ef migrations script` does not compile in one batch (a CHECK constraint uses a column added a
   statement earlier). The rehearsed and applied file is the `--idempotent` one, which splits those statements.
   Command: `ASPNETCORE_ENVIRONMENT=Development Orbit__DevelopmentDatabase=ORBIT_Development dotnet ef migrations script
   20261206195213_SchoolSubjectMetadataAndCatalog 20261207194933_CurriculumExtractionAndCustomLessons --idempotent --no-build`
   (offline: it never opens a connection).
6. **Applied** to `ORBIT_Development`: migration history 49 -> 50, then the correction with `@Apply = 1`: 1 node, 1 English name, 1 source
   changed; 0 drafts; 0 sessions; `ai.StoreRevision` 23 -> 24 so search indexes rebuild.
7. **After**: only `ai.CurriculumNodes`, `ai.KnowledgeSources`, `ai.StoreRevision`, `__EFMigrationsHistory` and the new empty
   `ai.CurriculumExtractions` differ from the fingerprint taken before; every other table has the same row count and checksum.

Known tool limitation: `DBCC CHECKCONSTRAINTS` cannot read the new, empty `ai.CurriculumExtractions` table (a SQL Server collation quirk with
the `Latin1_General_100_BIN2` status columns that the isolated catalog shows too); the constraints themselves are enforced on every write.

## 8. Final integration verification (2026-12-08)

Isolated catalog `ORBIT_Phase527_TeacherAi_20261205` (rebuilt by `tests/CurriculumExtractionFixture` from the migration chain, with a read-only copy of the
real Grade 9 Physics book taken from the corrected `ORBIT_Development`), real local model gemma3:4b (CPU, 8,192-token context). Screenshots:
`docs/integration-screenshots-20261208/`.

| Area | Result |
| --- | --- |
| Extraction of the real stored book through the admin UI | passed |
| Admin review, edit, reorder, publish, run again (no duplicates) | 30 / 30 |
| Teacher Create/Prepare context, official lists, custom lesson in an official unit, English/dark/mobile, axe | 27 / 27 |
| Teacher typed fallback, validation, authorization, school isolation (before publish) | 33 / 34 (the one miss is the check reading three identical draft rows left by aborted reruns; each row is the expected value) |
| Real model: official lesson | valid, 7 sections, 220 s, cites pp. 9-13 (not the contents page) |
| Real model: custom lesson | valid, labelled custom, 210 s |
| Real model: unsupported topic | refused in 2 s, no draft stored |
| Real model: Prepare Lesson | valid, 10 sections, 215 s, Word template export produced |
| PowerPoint / Word export of the official lesson | valid files with the lesson title and text |
| My Channels with the shared searchable subject select | 17 / 17 (Arabic, English, dark, mobile, axe) |

Prepare Lesson stays blocked on a real server until the official Word template is installed (`App_Data/lesson-templates/lesson-preparation.docx`
or `Orbit:TeacherStudio:PreparationTemplate:Path`); the verification used a stand-in test template that is not part of the repository.
The isolated host does not read `appsettings.Development.json`, so the Ollama settings (context 8,192, CPU only) must be passed as
`Orbit__Ai__Ollama__*` environment variables there; with the default 4,096 tokens generation fails in seconds.

## 9. The constraints of `ai.CurriculumExtractions`, one by one, and the `DBCC CHECKCONSTRAINTS` collation error (2026-12-08)

The new table has three check constraints, four foreign keys and a filtered unique index. All are enabled and trusted in `ORBIT_Development`
(`is_disabled = 0`, `is_not_trusted = 0`). Because the table is empty there, "no violating rows" proves little, so each rule is proven by trying to break it:
`tests/sql/curriculum-extraction-constraints.sql` (15 cases, run on the restored rehearsal copy `ORBIT_Curriculum_Rehearsal_20261208`, every case rolled back, 0 rows left).

| Rule | Proven by | Result |
| --- | --- | --- |
| `CK_CurriculumExtractions_Status` (`Draft`, `Published`, `Discarded`) | valid values accepted; `Approved` and lower-case `draft` rejected | pass |
| `CK_CurriculumExtractions_Method` (`Model`, `Parser`) | both accepted; `Manual` rejected | pass |
| `CK_CurriculumExtractions_JsonSize` (`DATALENGTH(DraftJson) <= 262144`) | exactly 262,144 bytes accepted; one more character rejected | pass |
| `FK ... KnowledgeSources_SourceId` | unknown source rejected | pass |
| `FK ... CurriculumNodes_SubjectNodeId` | unknown node rejected | pass |
| `FK ... AspNetUsers_CreatedByUserId` | unknown user rejected | pass |
| `FK ... AspNetUsers_PublishedByUserId` | enabled and trusted (nullable column; not separately inserted) | trusted |
| `IX_CurriculumExtractions_SourceId_SourceVersion` (unique where `Status = 'Draft'`) | a second Draft for the same source version rejected; any number of Published/Discarded rows beside it accepted; a Draft for another version accepted | pass |

Run it only against an isolated or rehearsal catalog (it refuses `ORBIT_Development`), with `-I` (a filtered index needs `QUOTED_IDENTIFIER ON`):
`sqlcmd -S <instance> -d <catalog> -E -C -b -I -i tests/sql/curriculum-extraction-constraints.sql`.

### Why `DBCC CHECKCONSTRAINTS` fails on this table

`DBCC CHECKCONSTRAINTS ('ai.CurriculumExtractions')` ends with
`Msg 446: Cannot resolve collation conflict between "Latin1_General_100_BIN2" and "SQL_Latin1_General_CP1_CI_AS" in CASE operator for DISTINCT operation`
(then `Msg 2509`). The cause is the table itself, not the data:

- `SourceId`, `Status` and `Method` use `Latin1_General_100_BIN2`. `SourceId` must match `ai.KnowledgeSources.Id` (also a binary-collated key), and the two
  status columns are fixed code words, so an exact, case-sensitive comparison is what the model wants.
- `DraftJson` (used by `CK_..._JsonSize`) and the other text columns use the database default `SQL_Latin1_General_CP1_CI_AS`.
- To check the three constraints in one pass, `DBCC CHECKCONSTRAINTS` builds one internal `SELECT DISTINCT` with a `CASE` over the columns involved. Mixing the two
  collations in that single expression is the conflict. It happens even on an empty table and on a catalog built purely by EF migrations, so it is a SQL Server
  tool limitation and not damage. Of the 14 tables in the `ai` schema it is the only one that fails (the other 13 check clean), and a database-wide `DBCC CHECKCONSTRAINTS` reports the same error.

What protects the data instead: the constraints are enforced on every write (proven above), `DBCC CHECKDB` is clean, no foreign key is untrusted, and the SQL script above
can be rerun at any time. The collations are deliberate, so the table is **not** changed to make the tool happy. If someone ever needs `DBCC CHECKCONSTRAINTS` to
cover it, the smallest change is an additive migration that gives `DraftJson` the same BIN2 collation (`ALTER COLUMN ... COLLATE Latin1_General_100_BIN2`);
that is not worth doing now.

## 10. The official Word template for Prepare Lesson: ready to receive it

Nothing is installed in `ORBIT_Development` or in the repository: with no file present the status is `NotConfigured`, the Prepare Lesson page explains that, and generation is
blocked. The temporary stand-in used for verification only ever lived in a scratch folder and was passed to an isolated host through an environment variable.

To install the official template:

1. Open it in Word. For each place that should receive a value, insert a **Rich Text Content Control** (Developer tab) and give it the **Tag** `orbit.<Field>`.
   Fields from the AI (all ten are required): the ten section keys of the Prepare result (`TeacherStudioParser.PrepareKeys`: for example `orbit.Outcomes`).
   Fields from the lesson record (optional): `orbit.Topic`, `orbit.Subject`, `orbit.Grade`, `orbit.DurationMinutes`.
   Content controls keep their table cell, fonts, header/footer and orientation, so the school's layout is untouched.
2. Save it as `Orbit.Web/App_Data/lesson-templates/lesson-preparation.docx` **or** set `Orbit:TeacherStudio:PreparationTemplate:Path` (absolute or relative to the app folder).
   Optional: `...:Name` (display name) and `...:Language` (`ar` or `en`, the language the preparation is written in).
3. If the template already uses other tag names, add a `<template path>.mapping.json` with `{ "controls": { "MyTag": "Outcomes" } }` instead of renaming them.
4. Open Prepare Lesson as a teacher. The page shows the template state: `Ready`, or `Invalid` with the list of fields that have no content control. No restart is needed.

The original file is only ever read; each preparation is built from an in-memory copy and exported as a new file. The generated text is a draft the teacher reviews first.

## 11. Repeatable test fixtures and legacy scripts (2026-12-08)

- **One isolated catalog helper:** `tests/isolated-catalog.cjs` creates (if missing) the LocalDB instance `ORBIT_FunctionalVerification_20261202` and the catalog
  `ORBIT_FinalVerification_20261202` (files in `%LOCALAPPDATA%ORBIT-verification`), migrates it, and resolves the Playwright package from `ORBIT_PW` or `npm install`.
  Nine older scripts pointed the same catalog at the wrong instance (the application's guard refuses that pair) and used Desktop paths to Playwright or the repository;
  they now use the helper, so they start anywhere. No script contains a Desktop path any more.
- **Duplicate-draft artifact:** the old browser check read `ai.TeacherStudioDrafts` without a filter, so drafts left by an aborted earlier run produced three identical rows.
  The browser checks now live in `tests/curriculum-ui/`, and `node tests/run-curriculum-ui.cjs` rebuilds the dedicated catalog from the migrations (copying the real
  book read-only from Development) before every run; the draft checks additionally look only at rows created after the script started or at the draft id from the URL.
  Result of a from-scratch run: extraction passed, teacher before publish 34/34, admin publish 30/30, teacher after publish 27/27, channels 17/17.
- **Book Exchange (final smoke test):** now follows the approved rules: only books, only donation or exchange (a sale, loan, price, loan days or return terms are refused),
  governorate, grade and subject are required, a phone number may not appear in the title or description, a contact needs consent, the owner cannot request their own listing,
  the owner's phone stays hidden until a request is accepted (and only the accepted requester sees it), one acceptance at quantity one under concurrent decisions, and
  a listing of a school is invisible to students outside that school. The student home assertions follow the redesigned home page.

## 12. Final stability pass: legacy failures, accessibility and responsive layout (2026-12-08)

Branch check: the integration branch is **`orbit-mvp-integration`** (the earlier "orbit-mvc-integration" was a typo); there is one such branch, in the shared
repository `C:\Projects\ORBIT`. Product decision recorded: the teacher sidebar no longer lists AI Lesson Studio, Channel Studio or Interviews, and they stay removed; their
pages and routes still exist and are reachable from other links (for example Interviews from the teacher dashboard).

### Every legacy failure, and why it failed

| Script | What failed | Cause | Fix |
| --- | --- | --- | --- |
| account-smoke, school-review teaching | `POST /subjects/adopt` answered 400 | **Changed requirement**: the redesigned Subject Management adopts several subjects at once (`catalogIds[]`) | the tests post `catalogIds` |
| registration | no `PHYSICS` catalog subject | **Incorrect fixture**: the isolated catalog has only the 12 migration-seeded subjects; Development gets Physics from `Seed-DevelopmentSubjectCatalog.sql` | `tests/isolated-catalog.cjs` adds Physics to the isolated catalog only |
| classes-sections | `?search=` still listed every section; newest-first order expected | **Changed requirement**: the page filters in the browser (shared `data-o-filter`) and lists sections by name inside each grade | the test now drives the filter in a real browser and checks the name order per grade (nothing was loosened) |
| published-timetables | sidebar link "not visible" | **Outdated expectation**: at 780 px and narrower the shell keeps the sidebar in a drawer | the test opens the drawer with the menu button and clicks the sidebar link inside it |
| admin-moderation-phase3 | join-code id, comment/post versions not found | **Outdated expectation**: the redesigned channel page carries versions on the edit/delete triggers (`data-o-set-version`) and marks the code and id with `data-join-code` / `data-join-channel-id` | selectors updated |
| admin-insights | "school pagination links" | **Incorrect fixture**: it needs three pages of schools (41+) and only passed once earlier runs had left enough schools behind | the script adds its own synthetic schools (up to 45) and removes them again |
| timetables, school-channels, educational-assignments | failed on the first wrapper run, passed on the rerun with no change to them | not reproduced on three further runs, including one from a brand-new catalog. Cause not proven; the likely reason is that they ran in the same catalog right after other scripts that had stopped half-way (subject adoption) | no change needed; they pass from a brand-new catalog |

### Real application defects found by the accessibility crawl and fixed

- **Unformatted localized strings** (a real regression): `IHtmlLocalizer[...].Value` returns the *unformatted* text, so the admin pager's page links were announced as
  "Page {0}" (the 20 axe violations on every admin table), and three more places showed `{0}` literally: the Reports chart label and the Activate / Remove dialog titles in
  School > Academic years. They now use `GetString(name, args)`, which formats.
- **Disabled pager arrows** were `<a aria-label>` without `href`; they now carry `role="link"` with `aria-disabled`.
- **Section chip** (School > Sections): the button's `aria-label` replaced its visible text; the visible name and count are now part of the accessible name.
- **Roster at 390 px**: the toolbar action group (`.o-toolbar .o-end`, shared) did not wrap and pushed the page 51 px wider; it now wraps.
- **Dark theme contrast**: the white hero buttons on the workspace pages (Channel Studio page) used the dark-mode link colour; primary `wp-btn` buttons and the
  account-page buttons used a fixed white on the dark-mode primary fill; the school tour's info panel kept the light ink on its dark surface. All now use the shared tokens
  (`--ds-brand-700`, `--ds-on-primary`, `--orbit-ink`).
- **Authentication links**: the public Jobs and Pricing pages showed "Log in" to signed-in people (the crawl followed it back to `/login`); they now show "My account details".
- One teacher colour-contrast report (`.btn` on the school-channel assignments page) was a measurement taken in the middle of the page's fade-in animation, not a defect: the crawl now
  waits for finite animations to finish before measuring.

### Crawl

`tests/final-isolated-smoke.cjs` now fails on any violation. It crawls every role in Arabic (account theme) with the full depth, and the main pages of every role in
English-light, Arabic-dark and English-dark, at 1440, 768 and 390 px, and records the slowest pages. Reports say which page linked to a bad URL and which elements overflow.

### Result of the final pass

Release build 0 warnings, 0 errors; AI integration 726/0; `Orbit.Ai` 85/0; lesson template, Phase 4, Phase 5, student learning and subscription checks pass; localization,
palette (0) and contrast (72 pairs, 0 failures) pass. All 15 legacy scripts pass, including a run from a brand-new isolated catalog. The curriculum browser suite passed three
times in a row, each from a rebuilt catalog (extraction, 34/34, 30/30, 27/27, 17/17). The authenticated crawl reports 0 axe violations and 0 navigation/focus/overflow failures:
about 220 pages in Arabic, and 166 pages each in English-light, Arabic-dark and English-dark. `ORBIT_Development` is unchanged (same fingerprints, 50 migrations, 0 extractions,
no units or lessons published); the official Word template is still not installed.
