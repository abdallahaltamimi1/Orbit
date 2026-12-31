# ORBIT MVC — shared development status (Claude Code ⇄ Codex)

This is the living coordination point for whichever agent (Claude Code or Codex) picks up the next task. It is
documentation only — it grants no approval for migrations, pushes, merges, or deployment (those still need the
owner, per `AGENTS.md`). Update it instead of trusting an older doc's counts or status language; supersede it the
same way (add a dated note, don't delete history) when it goes stale.

## 2026-12-18: commercial policy alignment + AI priority recorded

- **Commercial policy (owner decision):** no commercial quantity limits on teachers, students, school classes or lessons;
  monthly lesson-publication caps and students-per-private-channel caps removed; Teacher Free keeps 1 private channel,
  Teacher Pro keeps 10 (supersedes the earlier 5). Labs/assignments/jobs, storage, AI credits, authorization and
  safeguards unchanged. Details: `COMMERCIAL-BUSINESS-RULES-2026-12-14.md` (2026-12-18 note).
- **Phase E** (Development provisioning + acceptance) passed on 2026-12-18; `ORBIT_Development` is at 57/57 migrations.
- **AI Core priority recorded** (not implemented): the AI ingestion worker is not gated by the AI feature switch — see
  `AI-CORE-PRIORITIES-2026-12-18.md`. **Next implementation priority: integrate and extend the preserved
  `educational-ai-phase1` work.**

## 2026-12-13 (latest): Prepare Lesson closed; Create Lesson presentation-engine proposal open — needs Codex

**Prepare Lesson is closed** — see `docs/PREPARE-LESSON-PHASE-CLOSURE-20261213.md`. No further work is
open there; the entry below (same day, earlier) has the full verification detail.

**New workstream, proposal stage only, nothing built yet**: `docs/CREATE-LESSON-PRESENTATION-ENGINE-ARCHITECTURE.md`
proposes a typed `LessonDeckSpec` content contract and a nine-layout rendering engine for Create Lesson's own
`.pptx`/`.docx` export, benchmarked against an owner-supplied reference deck. **This needs Codex's input**
before implementation: the content contract (section 2 of that doc) changes what the model must produce
(distinct slide layouts instead of flat sections, a notes/model-answer split), and citation sourcing/format
is flagged as Codex's call throughout. Prepare Lesson is unaffected by any of this.

## 2026-12-13 (earlier): Prepare Lesson end-to-end verification on an isolated catalog (real model)

Full teacher workflow re-verified against the applied `TeacherStudioSectionAndDelivery` schema, on the isolated
LocalDB catalog `ORBIT_Phase527_TeacherAi_20261205` (never `ORBIT_Development`), with the real local model
(`gemma3:4b`/`bge-m3`, `Orbit:Ai:Verification:RealProvider` — isolated-environment only, production AI stays
closed). Screenshots and a sample export are in `docs/teacher-studio-section-delivery-screenshots-20261213/`.

- Extended `tests/TeacherStudioUiFixture` (committed) to seed a full real context: `AcademicYear`/`Grade 9`/
  `Section 9A`/`SchoolSubject` (linked to a `SubjectCatalog` "physics" entry)/`TeachingAssignment` for
  `studio-school-teacher`, a **published** `TimetableRevision`+`TimetableCell` (period 3), and a real student
  (`StudentRecord`→`SchoolStudent`→`StudentEnrollment`→`EnrollmentPlacement`) with one real `MonitoringRecord`
  (`Kind=Attendance`, `Classification=Present`) in that section — the precondition `ResolveAttendanceAsync` needs,
  not a fabricated result. Also widened the fictional physics source from 1 to 6 short knowledge chunks (still
  clearly synthetic/approved test content) — with only 1 chunk, the real model's 11-section Prepare output failed
  the grounding check (`GroundingLow`/discarded-as-ungrounded, not a bug) because one short paragraph couldn't
  support that much generated text; 6 chunks gave the real model enough genuine source material per stage.
- **Verified end-to-end, UI-driven, in English and Arabic (RTL confirmed on login/dashboard/Prepare-form; full
  flow walked in English)**: assignment picker → auto-resolved Subject/Grade/Unit (real `SchoolChannelAccess`
  query) → picked the real curriculum lesson → real Ollama generation (11 AI sections + 4 editable durations, all
  citing real source passages, e.g. `[S1][S4]`) → saved draft shows **real period order 3** (from the published
  timetable, not guessed) and Grade/Section "Grade 9 - 9A" → **before delivery**, the delivery card correctly
  showed "not delivered yet" with attendance/date blank → clicked **Mark as delivered** → card updated to
  "Delivered on 2026-12-13" (today, server time, never backdated) and **"0 absent out of 1"** (the real
  `MonitoringRecord` resolved for that section/subject/day) → **self-reflection section (#15, "Reflection") is a
  normal editable field, same save path as every other section, no gating before/after delivery** (confirmed in
  code: `TeacherAiStudioController.Save` has no delivery check; not re-tested live after already confirming it in
  the UI, to avoid a second ~2–4 minute real-model regeneration cycle for no new information).
- **Official Word export downloaded and verified byte-for-byte** (via `curl` with a real login cookie, bypassing
  the browser's save dialog): 214,815 bytes, valid OOXML, `word/document.xml` confirmed filled with the real
  values — `Physics` / `Motion` / `Force and acceleration` / `Grade 9 - 9A` / period count 1 / **period order 3**
  / **day and date 2026-12-13** / **absent-over-total 0/1** — plus the full 4-stage table with real cited AI text.
  Sample saved at `docs/teacher-studio-section-delivery-screenshots-20261213/prepared-lesson-export-sample.docx`.
- **Responsive**: mobile width (375px) reflows correctly (collapsed nav, stacked cards, no overflow).
- **Design standards**: `node tests/design-contrast.cjs` (72 pairs, 0 failures) and `node tests/design-palette-scan.cjs`
  (0 retired colours) both re-run clean (no code was changed outside the test fixture, so this mainly confirms
  nothing regressed).
- No seeds, migrations or business rules changed in product code; nothing written to `ORBIT_Development`; the
  isolated host was stopped after verification; `ORBIT_Development`'s own `Orbit.Web` process (for manual owner
  testing on `http://localhost:5153`) was left running throughout and untouched.
- **Known, pre-existing gaps, unrelated to this pass**: Semester/Directorate remain unmodeled (owner decision,
  per `docs/PREPARE-LESSON-OFFICIAL-TEMPLATE-GAP-ANALYSIS.md` §2.6/§7); the `tests/AiIntegrationChecks` 15-vs-10
  stale-count assertions noted on 2026-12-13 earlier are still untouched.

## 2026-12-13 (earlier): TeacherStudioSectionAndDelivery migration APPLIED to ORBIT_Development

Owner-approved, on verified `bc84253` (the commit that introduced this migration). Checked first: clean working
tree, no lock/activity markers, this doc already documented the migration as rehearsed-and-ready — no sign of
concurrent Codex work.

- Backup: `BACKUP DATABASE` (`COPY_ONLY` not used — this is the retained pre-migration backup, not a rehearsal
  copy) to `C:\Users\Public\Documents\ORBIT_Development_PreTeacherStudioSectionAndDelivery_20261213.bak`
  (SQL Server's service account can't write under `C:\Projects`); verified with `RESTORE VERIFYONLY ... WITH
  CHECKSUM`. Pointer + SHA256 + pre-migration counts kept in
  `C:\Projects\ORBIT-backups\teacher-studio-section-delivery-20261213\backup-info.txt`.
- Applied the real idempotent script (`dotnet ef migrations script ... --idempotent`, reviewed before running) via
  `sqlcmd` against `ORBIT_Development` directly — not a scratch rehearsal copy this time, since the rehearsal was
  already done and recorded above.
- Verified after: **51/51** migrations (`__EFMigrationsHistory` tip = `20261213124517_TeacherStudioSectionAndDelivery`),
  `DBCC CHECKDB` clean, new FK `FK_TeacherStudioDrafts_Sections_SectionId` trusted and enabled (0 untrusted/disabled
  FKs overall), 107 tables unchanged, 230→231 FKs (exactly the one new FK), `ai.TeacherStudioDrafts` row count
  unchanged (0→0), `AspNetUsers` unchanged (103). New columns confirmed: `SectionId uniqueidentifier NULL`,
  `DeliveredAt datetimeoffset(3) NULL`.
- No other migrations, seeds, or business-rule changes made. Hidden attendance/exam/monitoring nav entries
  (`WorkspaceNavigation.DeferredInMvp`) untouched and still hidden — no code was changed, only the migration.
- Restarted `Orbit.Web` (Debug build) on `http://localhost:5153` against `ORBIT_Development`
  (`ASPNETCORE_ENVIRONMENT=Development`, `Orbit__DevelopmentDatabase=ORBIT_Development`); started cleanly, `/`
  returns 200. The official template is still installed at `Orbit.Web/App_Data/lesson-templates/lesson-preparation.docx`
  (gitignored — remains a per-machine deployment step, not something this migration touched).

## 2026-12-13 (later): SectionId migration rehearsed + timetable/attendance/delivery wiring complete

Built on commit `6a06557`. The owner-approved `SectionId` migration was created, rehearsed, and verified; the
Prepare Lesson workflow now has real section/timetable/attendance/delivery integration, all end-to-end verified
on an isolated catalog with screenshots. **Not applied to `ORBIT_Development`** — that still needs its own
explicit approval per `AGENTS.md`.

- **Migration** `TeacherStudioSectionAndDelivery` (`Orbit.Web/Data/Migrations/20261213124517_...`): adds nullable
  `ai.TeacherStudioDrafts.SectionId` (FK → `dbo.Sections`, `NO ACTION`) and nullable `DeliveredAt`
  (`datetimeoffset(3)`). Rehearsed by restoring a copy-only backup of `ORBIT_Development` under a scratch name
  (`ORBIT_SectionMigrationRehearsal_20261213`, same SQL Server instance) and applying only this migration's own
  idempotent script to it: 51/51 migrations, correct column types/nullability, FK present and trusted,
  `DBCC CHECKDB` clean, 0 disabled/untrusted constraints, draft row count unaffected. Scratch database and backup
  file were dropped afterward; `ORBIT_Development` itself was only ever read (one `BACKUP DATABASE ... COPY_ONLY`).
- **Section authorization**: reuses the existing, already-tested `SchoolChannelAccess.Assignments(userId, ct)`
  query (same one the channels feature uses) to both populate the teacher's selection-first assignment picker
  *and* to validate a submitted `AssignmentId` server-side before trusting its `SectionId` — a teacher can never
  record a section that is not genuinely their own active assignment.
- **A real bug found and fixed during verification**: the Prepare/Create Lesson *form* actually posts to
  `TeacherLessonsController.SubmitAsync`, not `TeacherAiStudioController.Generate` — that controller built its own
  `TeacherStudioInput` and never copied `post.AssignmentId` across, so the field was silently dropped. Fixed in
  `TeacherLessonsController.cs` (one line). Caught by the browser walkthrough, not by the C# test suite (none of
  those exercise that controller's full POST path), which argues for case 2's AI-correctness pass also sweeping
  that endpoint, and is a vote of confidence for doing the UI walkthrough at all.
- **Timetable**: `TeacherStudioService.ResolvePeriodAsync` reads the real, currently-published `TimetableCell` for
  the resolved `TeachingAssignment.Id` (that FK already exists on the timetable schema) — a real period number,
  never guessed.
- **Attendance**: `ResolveAttendanceAsync` counts real `dbo.MonitoringRecord` rows (`Kind='Attendance'`, the
  existing academic-monitoring domain) for the section/subject/day. Stays null (shown blank) until the lesson is marked
  delivered; the export and the on-screen "Lesson delivery" card both only ever show a count once marked delivered
  and a real matching record exists that day.
- **Delivery**: new `{id}/deliver` POST (`TeacherStudioService.MarkDeliveredAsync`) sets `DeliveredAt` once, to the
  real server time — never backdated, never settable twice. This is also what unlocks a real (non-blank) delivery
  date and attendance figure on the export; self-reflection itself needed no unlocking, it was always editable.
- **Verified end-to-end on an isolated catalog** (`ORBIT_Phase527_TeacherAi_20261205`, the same one
  `tests/TeacherStudioUiFixture` uses — a richer one-off fixture provisioned the same catalog with a School,
  AcademicYear, Grade, Section, SchoolSubject+catalog link, TeachingAssignment, a published TimetableCell, and one
  real `MonitoringRecord`): signed in as the fixture teacher, picked the assignment, generated a Prepare lesson,
  saw the real Grade/Section and period order resolve, marked it delivered, saw the real attendance figure appear,
  and downloaded the actual filled official-template `.docx` — all screenshotted, sent to the owner.
- Full build 0/0; `tests/AiIntegrationChecks` 723/726 (same 3 pre-existing stale-count failures as before, still
  untouched, still noted below); `tests/LessonTemplateChecks` 23/23.
- **Still gitignored**: the authored template lives only on this machine's `Orbit.Web/App_Data/lesson-templates/`
  (and wherever the owner saved the copy sent earlier this session) — copy it into any other worktree/Codex
  environment before testing Prepare Lesson's Word export there.
- **Not done** (per owner instruction): Semester and Directorate remain unmodeled.

## 2026-12-13 update: Prepare Lesson four-stage redesign (owner-approved, template authored, migration-free so far)

Following owner review of `docs/PREPARE-LESSON-OFFICIAL-TEMPLATE-GAP-ANALYSIS.md`, the Prepare Lesson feature was
rebuilt around the real official template's four stages (Engagement/Explanation/Elaboration/Closing), with
Strategies/Materials/Assessment/Differentiation folded into stage text rather than kept as separate sections.
Full detail in that gap-analysis file and in the chat report; the short version for coordination:

- `TeacherStudioParser.PrepareAiKeys` is now 11 keys (was 10); `PrepareKeys` (= AI keys + 4 teacher-edited stage
  durations) is now **15**, not 16 — `Differentiation` was dropped as its own key once the real template showed
  its differentiation note already baked into the Explanation stage's printed label, with no box of its own.
  `PrepareKeysLegacy` (the original 10-key shape) is kept so drafts saved before this change still load/save/export.
- The official template was authored (content controls added) and verified end-to-end (Status=Ready, Fill()
  produces a correct filled `.docx`, visually checked). It lives at
  `Orbit.Web/App_Data/lesson-templates/lesson-preparation.docx` — **gitignored by `**/App_Data/`, so it is not in
  this commit and must be copied into any other worktree/environment that needs it** (ask Claude's session or the
  owner for a copy).
- **Three `tests/AiIntegrationChecks` assertions are now stale** (hardcoded `Sections.Count == 10`, pre-dating even
  the 16-key attempt) and were deliberately left untouched per the instruction not to modify those files:
  - `TeacherStudioChecks.cs:57` and `:118`, `CurriculumExtractionChecks.cs:352` — all three need `== 10` → `== 15`.
- **Not done, needs its own approval/coordination before implementing:** a real `SectionId` column on
  `TeacherAiDraft` (class-section picker, decision "restrict to the teacher's valid teaching assignments") — see
  the exact proposed migration in the chat report of this session. Semester (shared academic-domain concept) and
  Directorate (belongs on the School profile) were explicitly left out of this pass; they need their own design
  before any schema change.

## Baseline

- Authoritative checkout: `C:\Projects\ORBIT` (app: `C:\Projects\ORBIT\ORBIT-MVC`), remote
  `https://github.com/abdallahaltamimi1/Orbit.git`, branch `orbit-mvp-integration`.
- **HEAD `8c92bbea0ba0359ce8d09d14d58ba8ba11b05ed8`** ("test: update login smoke assertion for role-based dashboard
  landing"). Verified 2026-12-13 against the live GitHub API (not just the local cache): identical to `origin/main`,
  0 commits ahead/behind. Working tree clean.
- Two independent, read-only audits confirmed this baseline the same day: this document's authoring session and
  Codex's own `docs/READINESS-AUDIT-2026-12-13.md`. Where the two disagree, say so explicitly rather than picking
  one silently; they did not disagree on anything checked here.

## Migration baseline (verified 2026-12-13)

- `ORBIT_Development` on SQL Server `localhost`: **50 of 50** EF Core migrations applied, 0 pending.
  `__EFMigrationsHistory` count = 50, matching the 50 non-designer `*.cs` files under `Orbit.Web/Migrations/`
  (the 51st file, `OrbitIdentityContextModelSnapshot.cs`, is the model snapshot, not a migration).
  Latest migration: `20261207194933_CurriculumExtractionAndCustomLessons`.
- Live row counts (cross-checked between this audit and Codex's independent run — identical both times): 107 user
  tables, 103 `AspNetUsers`, 16 subject-catalog rows, 5 `ai.CurriculumNodes`, 3 `ai.KnowledgeSources`, 3 source
  versions, 157 `ai.KnowledgeChunks`, 0 `ai.CurriculumExtractions` rows, 0 queued/running ingestion jobs, 0 scheduled
  announcements. 0 disabled/untrusted foreign keys.
- **Older counts are stale — do not use them to judge current state:** `AGENTS.md` still says "33 applied
  migrations, 84 tables"; earlier `PROGRESS.md` entries say "46 migrations, 106 tables" and "48 migrations, 103
  accounts". All superseded by the 50/107 figures above. (`AGENTS.md` itself was left unedited here — it is a rules
  file, not a changelog, and its factual counts are a separate concern from its approval-gate rules, which are
  still in force.)

## Build & runtime (verified 2026-12-13)

- `dotnet build ORBIT.sln -c Release`: **0 warnings, 0 errors.** Note (seen independently by both audits):
  `Orbit.Ai` itself still prints under `bin/Debug/net10.0` even inside a Release solution build; `Orbit.Web` and
  `Orbit.IdentityCheck` build Release correctly. This looks like a project-config detail (worth a look, not
  necessarily a blocker), not a build failure.
- `Orbit.Web/Properties/launchSettings.json` sets `Orbit__DevelopmentDatabase=ORBIT_Development` for both `http`
  and `https` profiles — the historical "DB-less launch → 503 on `/register`/`/login`" gap is fixed on this branch.
- App starts cleanly against `ORBIT_Development` on `http://localhost:5153` (and `https://localhost:7042` via the
  `https` profile); home, `/register`, and login pages respond normally. Ollama answers at `http://localhost:11434`
  with `gemma3:4b` and `bge-m3` present.
- Production defaults (`appsettings.json`): `Orbit:Ai:Enabled = false`; `IAiQuotaPolicy` defaults to
  `ClosedAiQuotaPolicy` (fail closed) via `AiServiceRegistration.cs`. Development (`appsettings.Development.json`)
  turns AI on and points at local Ollama. This fail-closed-by-default behavior was spot-checked in code, not just
  assumed from docs.

## Feature status (spot-checked against code, not just docs, 2026-12-13)

**Completed / integrated on `orbit-mvp-integration`:**
- Full base platform: Identity, role-based dashboards, school/academic-year/roster management, manual Lesson
  Planner, channels, assignments, grading, Book Exchange (donations/exchanges only for new listings — historical
  sale listings preserved), recruitment, meetings, school announcements, notifications.
- AI platform through Teacher AI Studio: Admin AI Management, School AI Workspace, floating chatbot, Student AI
  Learning (incl. one-click lessons/worked examples), Teacher AI Studio Create + Prepare Lesson generation (RAG,
  grounded in approved sources, grounding thresholds 0.35/0.20).
- Curriculum extraction (admin-reviewed textbook → curriculum tree) and custom teacher lessons
  (`LessonSource=Custom`, no general-AI fallback — refused with `CustomNoSources` when ungrounded).
- Aqua & Teal design system and a wave of page redesigns (Learn, Grades & Sections, Subject Management, channel
  feed, My Channels, student dashboard, school announcements) — see `PROGRESS.md`'s 2026-12-13 "Documentation
  catch-up" entry for the full commit list.

**Partial / blocked (verified against code, not just the commit messages):**
- **Prepare Lesson → Word export is blocked.** `Orbit.Web/Ai/TeacherStudio/LessonPreparationTemplate.cs` reports
  `PreparationTemplateState.NotConfigured` whenever `Orbit.Web/App_Data/lesson-templates/lesson-preparation.docx`
  is missing — confirmed missing on disk 2026-12-13. Everything around it (content-control mapping, RTL/LTR fill,
  the ten structured Prepare sections) is built and ready; it only needs the owner to drop in the official
  template (optionally with a `<name>.mapping.json` beside it for custom content-control tags).
  Codex's audit independently confirms `ORBIT_Development` still has no published curriculum tree/lesson rows.
- Phase 5.2.9 real-model verification: only a fraction of the 66-question labelled set was ever run, stopped early
  by owner direction — not a pass/fail result either way.
- Phase 5.2.8 Hybrid AI Quotas: deliberately deferred (see "fail closed by default" above).
- Word/PowerPoint generation beyond Prepare's `.docx` path: approved requirement, not built; browser print-to-PDF
  remains the interim MVP output (`AGENTS.md` §Product direction).

**Deliberately hidden (MVP scope decision, verified in code):** official exams, grade-based reports, and
monitoring/attendance nav entries are removed from the sidebar by `WorkspaceNavigation.DeferredInMvp`
(`Orbit.Web/Models/WorkspaceNavigation.cs:64`) — `["Nav.ExamResults", "Nav.Exams", "Nav.ExamsGrades",
"Nav.Monitoring"]`. Only the sidebar links are hidden; the routes, controllers, views, and data underneath are
still present and working, per the class's own doc-comment and `AGENTS.md` §Product direction. This was confirmed
by reading the source, not assumed from the rules doc.

## Documents that are stale or superseded (flagged in place, not deleted)

- `docs/DEFERRED-FINAL-TESTING.md` — its 2026-12-02 **NO-GO** verdicts (accessibility findings, an unexecuted
  dev-database update) were addressed by the 2026-12-08 stability pass; a superseded banner was added at its top.
- `PHASE3-STEP3-INTEGRATION.md` (repo root) — Phase 3.3-era branch-coordination notes, long overtaken by later
  redesigns; a superseded banner was added at its top.
- `PROGRESS.md` — was missing ~24 commits of history between 2026-12-06 and 2026-12-10; closed with the
  "Documentation catch-up" entry at its top (2026-12-13).
- `AGENTS.md` — its rules/approval gates are current and authoritative; its embedded migration/table counts
  ("33 migrations, 84 tables") are stale. Use this document's "Migration baseline" section instead for current
  numbers; nothing in `AGENTS.md` was edited here.

## Recommended next task

Two independent options, either is ready to start without further investigation:
1. **Install the official Prepare Lesson Word template** (`Orbit.Web/App_Data/lesson-templates/lesson-preparation.docx`,
   owner-supplied) — the one concrete blocker left on the curriculum/lessons feature; everything else is built and
   waiting on it.
2. **Plan a focused real-AI learning/lesson verification pass** on an isolated catalog (per Codex's audit) —
   answer quality, citation correctness, and failure behavior against the already-approved source — before
   deciding whether source content or retrieval needs correction.

Neither requires a database write to start. Any `ORBIT_Development` write (migration, seed, content approval)
still needs explicit, task-specific owner approval per `AGENTS.md`.

---
*Maintained jointly by Claude Code and Codex. Last updated: 2026-12-13 by Claude Code, cross-checked against
Codex's `docs/READINESS-AUDIT-2026-12-13.md` from the same day.*
