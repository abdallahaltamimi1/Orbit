# ORBIT MVC migration progress

## Documentation catch-up: Dec 6–10 2026 integrations, HEAD `8c92bbe` (written 2026-12-13, read-only audit)

The entries below this one stopped being updated after Migration 48 (2026-12-06), even though 24 more commits landed on
`orbit-mvp-integration` through 2026-12-10. This entry closes that gap from the commit history, each branch's own commit
message, and `docs/curriculum-extraction.md`; it does **not** re-run any test suite — see `docs/curriculum-extraction.md`
for the verification evidence each item already recorded at integration time. Cross-checked against the live
`ORBIT_Development` database and current code on 2026-12-13 (see "Migration baseline" below and
`docs/DEVELOPMENT-STATUS.md` for the full shared status). Current HEAD is confirmed identical to `origin/main` on GitHub
(0 ahead/0 behind); nothing here changed the database, business rules, or was pushed.

**Curriculum extraction, custom lessons, Create/Prepare Lesson (`a10ec2c`, 2026-12-08; Migration 50
`CurriculumExtractionAndCustomLessons`).** Admin can extract a reviewed curriculum tree from an uploaded textbook; teachers get
Create Lesson (grounded in approved curriculum sources, grounding threshold 0.35) and Prepare Lesson (threshold 0.20) with a
mandatory teacher-review notice. Custom lessons (`LessonSource=Custom`) are supported with no general-AI fallback — refused
with `CustomNoSources` when nothing grounds them. **Prepare Lesson's Word export stays blocked**: `LessonPreparationTemplate.cs`
reports `NotConfigured` because `Orbit.Web/App_Data/lesson-templates/lesson-preparation.docx` is not present (verified
2026-12-13: file is absent); the owner needs to supply the official template before this can produce a `.docx`.

**Final stability pass (`9ab701f`, `c5e218b`, `67fd53b`, `974f170`, `df15861`, 2026-12-08).** Fixed accessibility and
responsive-layout regressions and repaired legacy tests; made the final smoke test self-provisioning with no hard-coded
Desktop paths; moved the smoke-test catalog into its own folder; clarified that new Book Exchange listings are donations
only (historical sale listings are preserved, per `AGENTS.md`); recorded the database integration and final verification
for curriculum extraction and lessons. This pass is what superseded the 2026-12-02 NO-GO in
`docs/DEFERRED-FINAL-TESTING.md` (see the notice added to that file).

**UI redesigns on the Aqua & Teal design system (2026-12-06 to 2026-12-08).** Learn page rebuilt as a monochrome interactive
scene with refined satellite/planet colours (`bb0b1a0`, `61c95b0`). Grades & Sections and Subject Management redesigned
(`4ede3cc`, Migration 49 `SchoolSubjectMetadataAndCatalog`). Channel feed page redesigned with a shared attachment picker and
post card (`56fd249`, merged via `a890f57`). My Channels redesigned with filters, search, cards and a create modal that uses
the shared searchable subject select (`36d88fa`, `c8e614e`; screenshots in `docs/teacher-channels-screenshots/`). Student
dashboard home redesigned (`799165f`). School announcements redesigned with a shared form, image preview and unread state
(`e4a99a3`). Teaching-opportunity details, announcements list and shared stat/fact components added for schools (`2c6130f`).
Student AI Learning gained one-click lessons and worked examples, alongside a repaired AI integration test suite (`130a4bb`).
A shared skip-link landmark fixed an accessibility issue across pages (`6dc092b`). `AGENTS.md` gained its "project skills and
automatic skill selection" rules section (`ff11be6`).

**Housekeeping (2026-12-10).** Merged `fix-role-dashboard-landing` so each role lands on its own dashboard (`3396fc0`);
merged the Phase 3 localization branch's registration-unavailable findings doc (`769b108`, see `PHASE5-REGISTRATION-FINDINGS.md`);
removed committed `debugout` build artifacts and ignored them going forward (`298648c`); merged `origin/main` to keep a
remote `ORBIT-Database` README update (`1476bab`); updated the login smoke test's assertion for role-based dashboard
landing (`8c92bbe`, current HEAD).

**Migration baseline (verified 2026-12-13, read-only).** `ORBIT_Development` on `localhost` has **50 of 50** EF Core
migrations applied (`__EFMigrationsHistory` count = 50, matching the 50 non-designer files under
`Orbit.Web/Migrations/`), 0 pending, latest `20261207194933_CurriculumExtractionAndCustomLessons`. Live counts: 107 user
tables, 103 `AspNetUsers`, 5 `ai.CurriculumNodes`, 3 `ai.KnowledgeSources`, 157 `ai.KnowledgeChunks` (cross-checked against
Codex's independent `docs/READINESS-AUDIT-2026-12-13.md` run the same day — identical counts). The older "33 migrations /
84 tables" and "46 migrations / 106 tables" figures still written into `AGENTS.md` and earlier entries below are now
superseded by this baseline; do not use them to judge current state. `dotnet build ORBIT.sln -c Release` is 0
warnings/0 errors; note `Orbit.Ai` itself still builds under `bin/Debug` even in a Release solution build (a project-config
detail, not a build failure) — both this audit and Codex's independent one observed it.

## Admin textbook workspace integrated; Migration 48 applied (2026-12-06, owner-approved)

The Aqua & Teal textbook workspace was fast-forwarded into `orbit-mvp-integration` from `admin-curriculum-textbook-ux` at `6d5629c`. It uses shared page, statistics, form, modal, menu and wizard components. The canonical Release build passed with 0 warnings and 0 errors. A focused browser run against the isolated Phase 5.2.7 catalog passed for library, filters, wizard, structure, Arabic RTL, Deep Space and mobile. It did not upload, seed or approve RAG content.

Before the protected change, a fresh copy-only backup with `CHECKSUM` was written to `C:\Users\Public\Documents\ORBIT_Development_PreMigration48_20261206_Integration.bak`; `RESTORE VERIFYONLY WITH CHECKSUM` passed. The previously rehearsed, additive `AdminTextbookMetadata` migration was applied to `ORBIT_Development`. The migration count is now 48; the 103 accounts, 1 curriculum node, 2 knowledge sources and 2 source versions match the pre-migration counts. Both new nullable metadata columns and their trusted check constraints exist. Historical sources remain unclassified (`NULL` in both new columns), and `DBCC CHECKDB` passed. Existing AI configuration, source permissions, approval states and source content were not changed by this integration. Earlier progress entries describing Migration 48 as pending are historical.

## ORBIT_Development: audience migration applied (2026-12-05, owner-approved)

`Phase53AudienceKnowledgeAccess` was applied to `ORBIT_Development` with the rehearsed script `docs/migrations/Phase53AudienceKnowledgeAccess.sql` after a
verified copy-only backup (`C:UsersPublicDocumentsORBIT_Development_PreAudienceApply_20261205.bak`). Result: 47 migrations applied, EF reports 0
pending, 103 accounts and 106 tables unchanged, `DBCC CHECKDB` clean, the existing school policy source kept its readers (audience 3 =
management + teachers), both audience check rules exist, and the 4 chunks, version and usage rows are untouched. The rollback script is
`docs/migrations/Phase53AudienceKnowledgeAccess.rollback.sql`. The earlier note in this file that the migration "was not applied" is now out of date.

## Fix: Teacher AI Studio "Create lesson" returned HTTP 400 (branch `fix-teacher-studio-create-400`, from `a8f580c`)

**Root cause (reproduced, then fixed).** `TeacherAiStudioController.Generate` answered `BadRequest()` (an empty HTTP 400 page) whenever model
binding failed. The form's chosen lesson is a *hidden* field, and a browser never checks a hidden field, so a teacher who had not chosen a
lesson (or could not: ORBIT_Development has no curriculum lessons yet) sent `NodeId=""`, which cannot become a `Guid` and produced the 400
before the AI service was ever called. A valid request (lesson chosen) always reached the service normally. No antiforgery, authentication,
authorization, school or source-approval rule was involved or changed.

**Fix.** The controller now checks the fields itself and, when something is wrong, redirects back to the form (so a refresh cannot re-send
the request) carrying what the teacher typed and one message key per wrong field in TempData (`TeacherStudioFormState`). The form shows
the localized (Arabic/English) message next to the field, keeps every typed value (a wrong number stays as typed), and shows the reason
for a request that reached the service but made no draft (no approved source covers the topic, provider unavailable, time-out, ...) at
the top of the form. The page script also stops a submission with no lesson and explains it, and the Cancel button now also stops a
request that has not left the page yet. With no curriculum lessons at all the form says so and disables Generate. The two "no source"
messages now say what is missing and what to do. Antiforgery is unchanged (a request without its token is still rejected with 400).

**Verification** (isolated catalog + scripted model; nothing in ORBIT_Development was touched; no RAG content added): Release build 0
warnings/0 errors; AI integration suite 621/621; localization contract OK; new live script `tests/teacher-studio-create-form.cjs`
57/57 (HTTPS + Edge): no lesson, short/empty topic, wrong duration, invalid choices, non-lesson/unknown lesson ids, values kept; Create
and Prepare in English and Arabic start real drafts; no-approved-source, provider-down and time-out messages; no-lessons state; loading
status and Cancel (no draft created); missing token still 400; visitor sent to sign in. Screenshots in `docs/screenshots/teacher-create-form/`.

## Audience-based knowledge access (branch `audience-knowledge-access`, from `dc19927`; not integrated, not applied to ORBIT_Development)

School knowledge sources now have an explicit, manager-chosen **audience** (School management, Teachers, Students; at least one),
separate from the document **classification** (Policy, Instruction, Curriculum resource, Educational material). The classification only
suggests a default (policies/instructions: management + teachers; learning material: all three) and still decides whether a curriculum
item is required. `AccessPolicy` reads `KnowledgeSource.Audience`, so the rule is applied by the store before anything is ranked.
Additive migration `Phase53AudienceKnowledgeAccess` adds `ai.KnowledgeSources.Audience` (bit flags 1/2/4) with two check rules and
keeps every existing permission exactly: learning material -> 7, policies/instructions/unclassified -> 3 (students are never added to
a staff-only document); other scopes stay 0. School managers set the audience in the add form and in a new "Who can access" dialog on
the source page (`POST .../audience`, manager of that school only, saved with its audit row and a knowledge-revision bump in one
transaction, so the next AI request already follows it). Chat conversations now remember the knowledge revision they started under:
after any change the old conversation is no longer shown and its answers are not sent to the model as history. Saved Student sessions
and Teacher drafts already re-check readability through the same rule.

Verification (focused, isolated catalogs only): Release build 0 warnings/0 errors; Orbit.Ai tests 85/85 (10 new); AI integration suite
621/621 (all seven audience combinations x eight kinds of reader, other schools, pending/revoked/retired sources, audit, migration
backfill and database rules, controller guards, chat history forgetting); 43 live HTTPS checks (`tests/school-audience.cjs`);
46 browser checks in Edge (`tests/school-audience-ui.cjs`: English LTR/Arabic RTL, light/dark, desktop/phone; screenshots in
`docs/screenshots/audience/`); the existing school AI HTTPS (78) and browser (25) scripts still pass; localization contract OK.
The browser run found and fixed one layout bug (three buttons made the source page 40 px too wide on a phone).
**Migration rehearsal:** the script `docs/migrations/Phase53AudienceKnowledgeAccess.sql` (and its rollback) was applied, rolled back and
re-applied to a restored copy of a fresh backup of ORBIT_Development (103 accounts; the one school policy source became audience 3;
`DBCC CHECKDB` clean); the copy was dropped. **ORBIT_Development itself was not changed and still needs explicit approval.**
Known limits: the audit text shows the English audience names; any knowledge change (including an upload by anybody) ends open chat
conversations (conservative, in-memory); unselecting "School management" keeps the manager able to manage the source but not to
receive it in AI answers; platform-admin access to school sources is unchanged.

## Final Local Operational Readiness (branch `local-operational-readiness`)

**Database (`ORBIT_Development`, SQL Server `localhost`).** The approved migration from 33 to 46 had been fully applied before the
previous agent stopped: `__EFMigrationsHistory` has 46 rows ending in `Phase527TeacherAiStudio`, EF reports 0 pending
migrations, 106 tables (93 `dbo` + 13 `ai`, same as a fresh migration chain), `DBCC CHECKDB` clean, no untrusted/disabled
foreign keys, no orphaned role rows. Nothing was re-run or restored. The pre-migration backup
`C:\Users\Public\Documents\ORBIT_Development_Operational_20261205.bak` (copy-only, 33 migrations) passes `RESTORE VERIFYONLY`;
it was restored under a scratch name and compared table by table with the live database: all 84 original tables keep every row
(103 accounts, same roles, passwords, e-mails and security stamps). The only differences are the intended migration effects:
+11 school channels and sections (Phase 4 automatic school channels) and new profile/exchange columns on `Teachers`/`ExchangeListings`.
The scratch database was dropped. A post-migration copy-only backup was taken as
`C:\Users\Public\Documents\ORBIT_Development_PostMigration_20261205.bak` (verified).

**AI activation.** The previous agent's Development-only access policy (`DevelopmentAiAccess`, enabled only by
`Orbit:Ai:DevelopmentAccess:Enabled` in `appsettings.Development.json`, refused outside Development, anonymous callers refused) is kept
unchanged, with its checks. The four AI feature switches (Chatbot, Student Learning, School Workspace, Teacher Lesson Studio) were
switched on in `ORBIT_Development` through the application's own audited `AiFeatureService`. `appsettings.Development.json` points at the
local Ollama (`http://localhost:11434`, chat `gemma3:4b`, embeddings `bge-m3`, CPU-only, one request at a time). Production
(`appsettings.json`: AI off, `ClosedAiQuotaPolicy`) is unchanged and still fails closed. The Phase 5.2.9 isolated real-provider mode
and its verification scripts were added alongside; they only start in the isolated `AreaMigrationTest` environment and are separate
from the Development policy. **No knowledge content, curriculum tree, chunk or embedding was added to `ORBIT_Development`**
(`ai.KnowledgeSources`, `KnowledgeChunks`, `CurriculumNodes` are all empty); the pilot book exists only in the isolated catalog.

**Verified** (focused): Release build 0 warnings/0 errors; AI integration suite 579/579; the `https` launch profile starts in
Development against `ORBIT_Development`; anonymous requests to every AI page and the chat endpoint are redirected to sign-in;
the real Ollama provider is reachable with the Development settings (models `gemma3:4b`, `bge-m3` present). Signed-in checks (four
roles, home pages, Student AI Learning, Teacher Studio, Admin AI Sources, School knowledge pages: 200 with the chat widget; one real
answer with a citation after 63 s) ran with fictional accounts on the isolated catalog because no sign-in credentials for the
Development accounts are available to the agent.

**Daily local use.** Open `C:\Projects\ORBIT\ORBIT-MVC\ORBIT.sln` in Visual Studio, make `Orbit.Web` the startup project, choose the
`https` profile (Development, `https://localhost:7042`, database `ORBIT_Development`). Needs: SQL Server on `localhost`, Ollama running
with `gemma3:4b` and `bge-m3` pulled. Sign in as an ORBIT admin, then in Admin AI create the curriculum tree and upload and approve your
sources (a new version is pending until you approve it with a licence note). Until a source is approved every AI answer is the honest
"not found in the approved sources" message. Expect 15-75 s per answer on a CPU-only laptop. Known open issues are listed in the
Phase 5.2.9 section below (three refused worked-example questions, one citation-relevance case, PDF column/table extraction).

## Phase 5.2.9 real-model verification — stopped early by owner direction (task branch)

**Revised execution order (owner decision).** Phase 5.2.8 Hybrid Quotas is deferred until after real-AI verification, full
functional verification and the final UI/UX reconstruction; commercial quotas are needed only before public launch. The
immediate priority is a **working local ORBIT application** usable through Visual Studio and Ollama; comprehensive AI
benchmarking, extra RAG content and larger models are paused. The owner manages all educational sources personally.

What was done before the stop (branch `phase5.2.9-real-ai-verification`, nothing merged, pushed or deployed):

- A bounded real-provider verification mode: `Orbit:Ai:Verification:RealProvider=true` keeps the real Ollama provider and
  replaces only the quota policy with `BoundedVerificationQuotaPolicy` (defaults 150 per person / 600 in total; the test host
  used 300 / 1200). It only starts in the `AreaMigrationTest` environment and cannot be combined with the scripted model.
  Production keeps `ClosedAiQuotaPolicy`. Four new checks cover it (integration suite 576/576, Release build 0 warnings/0 errors).
- A guard entry for the isolated catalog `ORBIT_Phase529_RealAi_20261205` (exact name + `(localdb)\ORBIT_Phase529_RealAi_20261205`)
  and `tests/RealAiFixture` (fictional accounts, two schools, Grade 9 Physics tree with two editions).
- Reusable verification scripts in `tests/real-ai/` (dataset of 66 labelled questions, chatbot runner, resource sampler,
  Student learning, Teacher Studio, roles/security, capacity, scoring). Only the first ones were exercised (see below).
- The pilot book was uploaded through the real Admin workflow into the isolated catalog only (152 chunks, all embedded,
  approved with a "verification copy, distribution authorization unconfirmed" note). The book, answers and raw logs are
  stored outside Git in `C:\Projects\ORBIT-Verification\phase529\`. It was never loaded into `ORBIT_Development`.

Partial result (9 of 66 questions completed with `gemma3:4b`, CPU-only, 14–74 s each; **not labelled, not a quality score**):
6 answered, 3 returned "not found in sources". Two of the refusals are the confirmed retrieval failures to investigate later:
the unit-conversion questions Q04 (54 km/h to m/s, refused after 14 s, i.e. by the retrieval gate) and Q05 (2 h to seconds,
refused after 62 s, i.e. after generation); Q07 (5.6 g in kg, scientific notation) behaved the same way. All three have worked
examples in the book. Also seen: a citation of the glossary page for the SI base units, and a mistranslated Arabic term in
that answer; the extractor garbles two-column tables and reports page 4 as having no text layer (needs OCR).

Not done (deferred by the owner): the other 57 questions, `gemma4:12b`, Student/Teacher/role/security/capacity runs,
screenshots and the release verdicts. No Phase 5.2.9 GO/NO-GO is issued. Production AI readiness is **not** claimed.

## Phase 5.2.6 focused live verification (verification branch)

The Student AI Learning pages were exercised in a separate `phase5.2.6-student-ai-verification` worktree against a
guard-compatible isolated LocalDB catalog with fictional accounts and the scripted model. Both independent and
school-affiliated students completed the Discover → Learn → Practice → Understand → Experiment → Master journey.
The browser checks covered all four modes, edition selection, citations, answer-key exclusion, wrong and correct
answers, retries, summaries, history/resume, the existing chatbot, loading/cancel and insufficient-source states,
cross-student denial, feature-off behavior and the normal closed quota. English LTR and Arabic RTL were checked at
1440px and 390px in light and Deep Space themes. Representative live screenshots are under
`docs/screenshots/phase526/`.

Four focused defects were corrected: citation versions now render as numbers; model-call rate limiting no longer
counts page reads and practice answers; both learning views restore the saved theme on navigation; and slow AI
requests show localized loading and cancel controls. The per-user model-call limit, authorization and quota policy
remain in force. After the fixes, 94 focused browser checks, 15 of them basic accessibility/theme checks, passed.
The isolated AI integration suite passed 544/544, the Release solution build had zero warnings/errors, and the
localization contract passed. Real-model educational quality remains a Phase 5.2.9 release requirement.

## Phase 5.2.6 task branch — Student AI Learning

The `phase5.2.6-student-ai-learning` branch adds an owned, persistent Student AI Learning session. The Student dashboard
shows an entry point only when both the master AI switch and Student Learning switch are on. The new flow includes a
curriculum explorer, Discover, Learn, Practice, Understand, Experiment and Master stages, history and transparent
practice/completion counts. Independent and school-affiliated students are supported. Existing labs are linked only
when a topic matches a verified route. This work is not yet integrated.

The additive `Phase526StudentAiLearning` migration creates `ai.LearningSessions`. Generated content and attempts are
bounded in server-side state; answer keys are excluded from the Razor model. Every resumed session rechecks its owner,
school context, curriculum identity, verified grade where available, and cited source versions. Revoked sources hide
stored generated content. AI calls use the existing RAG, quota and usage services; the normal quota remains closed.
No official exam, grade or mastery claim is created.

On a dedicated isolated LocalDB instance, 543 AI integration checks passed, including the new lifecycle and the
existing Chat, School and Admin AI checks. The offline engine tests passed (75/75), and the localization contract passed.
The Release web build passed. Browser verification of the new pages is still pending: an isolated, guard-compatible
host database was prepared, but automatic approval review rejected launching the local web host. Do not integrate
until real desktop/mobile review is completed. See `docs/AI-INTEGRATION-5.2.md` for the request and storage flow.

## Current integration checkpoint — Phase 5.2.3 Admin AI Management

Integrated the approved Admin AI Management work and focused security remediation into `orbit-mvp-integration`.
The Admin pages manage curriculum, global knowledge sources, version approval, feature switches and quota rules.
General-user AI features remain disabled. The curriculum tree now records Country → Curriculum → Edition → Grade →
Subject → Unit → Lesson. Original documents from new successful uploads are retained privately outside `wwwroot`,
with a hash and source/version link for later reprocessing.

The additive migrations create the Admin AI tables and extend curriculum identity. The upgrade from the 5.2.2 schema
approves only a previously active version of an authorized source with a recorded licence note. Revoked, unverified and
pending historical versions remain inactive. Restoring source authorization requires an explicitly approved active
version. Existing Grade-rooted trees move beneath an **Unassigned / Legacy** edition without changing their IDs.

Integration verification used a dedicated isolated LocalDB catalog: the Release solution build passed with zero
warnings and errors; 228 focused AI integration checks, 61 offline AI tests and the localization contract passed.
The EF model matches the latest migration snapshot. No migration was applied to `ORBIT_Development`.

Remaining limits for Step 5.2.4: callers must provide the stable edition ID when retrieval must separate curricula with
the same grade and subject codes; older sources without a curriculum link remain unclassified until reviewed. Originals
uploaded before this change were not retained and require re-uploading for future re-embedding. The Admin source page
manages global sources only; school-specific source authorization belongs to Step 5.2.4. See `docs/AI-INTEGRATION-5.2.md`
for storage, backup, retention and deletion behavior.

## Phase 2 in progress

Separate .NET 10 MVC workspace created. Original application, verified backup, SQL source and Figma files are read-only references. No Git commit or push. Local test database work is deferred until the Identity phase.

### Phase 2 checkpoint

Foundation verified. ORBIT.sln targets .NET 10; the PublicController serves Landing at the root and the legacy URL, with the imported Razor layout preserving the original document attributes and asset paths. Build passed with zero warnings/errors. Edge at 1440px and 390px loaded RTL and Three.js without page errors or failed local requests.

### Phase 3 checkpoint

Migrated public Landing, About, Contact, Plans, Lessons/lesson, Labs/car lab, Channels/channel and Jobs to Razor views. Clean aliases redirect to legacy URLs where original scripts require the folder path, retaining query parameters. The authenticated school tour remains a Phase 4 dependency. Other routes still depend on later modules.

Edge passed all 11 routes at 1440px and 390px, RTL, theme switching, and no browser exceptions or failed local requests. A contact POST with an antiforgery token stored a synthetic submission in the private development inbox and returned 204. A POST without the token returned 400. Production contact delivery is unconfigured and returns 503. The first Phase 3 smoke test exposed an alias/session-path mismatch, now fixed and retested. One alternate-output build produced a solution-level output warning; use the standard solution build to resume.

### Phase 4 in progress

Next: verify ASP.NET Core Identity and EF Core against a separately named development database using the unchanged ORBIT schema. Do not run EnsureCreated, automatic migrations, or seed credentials against ORBIT. Preserve student, teacher and school registration semantics, and test server-side authorization before enabling protected pages.
Isolated SQL Server database: ORBIT_MVC_Dev_7d4d79ac. Source script executed with the target database name changed; 80 tables and 246 foreign keys verified. Existing ORBIT database untouched.
 
Identity persistence checkpoint: added EF Core SQL Server and ASP.NET Core Identity EF 10.0.14. Pinned System.Security.Cryptography.Pkcs 10.0.14 after NuGet reported vulnerable transitive 9.0.11; the final solution build had zero warnings/errors. Added OrbitIdentityContext with the existing Guid Identity entities, ORBIT account fields and rowversion. No automatic EF schema creation or migrations.

The Orbit.IdentityCheck console project connected to the isolated database using Windows authentication and rolled back its synthetic transaction. Verified Identity user creation, password acceptance/rejection, role persistence, account status, rowversion and rollback. The MVC app itself is not yet connected to a database and browser-based auth is not used for server authorization. No existing browser credentials were imported.

Resume from ORBIT.sln in Visual Studio Community 2026:
1. Run dotnet build ORBIT.sln and dotnet run --project Orbit.IdentityCheck -- ORBIT_MVC_Dev_7d4d79ac.
2. Wire the isolated connection via local development configuration. Add server-backed login/logout, registration and account-status policy, then school-scoped claims/authorization and forced password change. Verify roles, cross-school denials and cookie invalidation before enabling the student tour or protected dashboards.
3. Continue phases 5–9 only after phase 4 is verified. No MVC academic, channel, recruitment or remaining workflow implementation has started.
4. Figma Part B remains gated. Last user-reported design inventory was 19 wireframes and 38 mockups, with 298 actions before the Landing theme repair. No new Figma access, changes, or prototype verification occurred in this session.

### Phase 4 implementation and verification

The MVC app now connects to the isolated SQL Server catalog when Development and Orbit__DevelopmentDatabase are set. The catalog guard rejects other names and non-Development activation. No production SQL was used. Added Identity-backed registration, login/logout, forced password change, profile, secure host-only cookies, antiforgery, server-backed school authorization, and an Admin-only approval workflow. Login reuses the original visual shell and password reveal; registration and profile currently use simpler RTL Razor forms. Public registration cannot assign Admin. The smoke test provisions a synthetic Admin only inside the isolated catalog.

Verified through HTTPS and SQL Server: Student/Teacher/School registration; Admin authorization; password rejection and change; secure cookie; missing antiforgery token rejection; external return URL rejection; pending school denial; school approval; two-school access isolation; logout; active-session suspension. Edge verified the reused login shell, RTL and password reveal at 1440px and 390px. Initial test fixture issues with sqlcmd QUOTED_IDENTIFIER and converting rowversion to hex were corrected and the suite reran successfully. Synthetic records are retained for audit and their test accounts suspended.

Remaining Phase 4 parity: original registration role fields and richer profile workflows, administrator provisioning outside the smoke test, Google sign-in/recovery configuration, and the protected tour's private classroom mapping. No legacy password or browser account import occurred.

### Phase 5 first verified slice

Implemented tenant-scoped academic-year list, creation, edit and confirmed activation in AcademicYearsController and its RTL view. Account profile links approved managers to their own years. SchoolAccess is shared by the access probe and years controller. Serializable transactions, per-school locks, rowversion checks and the existing filtered index protect state. Smoke tests verified create, overlap rejection, explicit confirmation, stale writes, one active year, archived immutability and access denial between two real test schools. Remaining: grades, sections, roster, subjects, teaching assignments, enrollments, timetable, monitoring, promotions and full dashboards.

### Resume

1. Open ORBIT.sln. Set ASPNETCORE_ENVIRONMENT=Development and Orbit__DevelopmentDatabase=ORBIT_MVC_Dev_7d4d79ac for the web host. Run Orbit.Web on https://localhost:5199.
2. Set the same database variable for tests and ORBIT_PLAYWRIGHT to the original project's node_modules/playwright path, or resolve Playwright from an installed dependency. Run node tests/account-smoke.cjs.
3. Finish registration/profile parity and the tour, then migrate school grades and sections against the verified year/authorization foundation. Phases 6–9 and Figma remain pending.

### Phase 5 grade/section checkpoint

Added year-scoped grade and section list plus confirmed batch creation. Supports an existing school-owned grade or standard grades 1–12, and distinct A–Z section codes with Arabic alias duplicate detection. Archived years are read-only; repeat requests do not add duplicate sections. Added links from academic-year screens. Final smoke suite passed two-tenant denial, archived/duplicate/confirmation guards and persisted counts. Fixed a Razor keyword collision and a smoke fixture that attempted to read a form token from the intentionally read-only archived view.

Next: finish registration/profile parity and authenticated tour; then add safe section rename/archive and roster/enrollment flows using the existing scoped keys. Preserve the current academic-year and section smoke checks. Later modules and Figma remain unstarted.

### Teacher registration checkpoint
Added role-specific qualification, experience, and city inputs mapped to Teachers and UserProfiles. Full HTTPS/SQL smoke suite passed with direct assertions for persisted values. Remaining Phase 4: teaching subject catalog selection, school level fields, account profile editing, recovery/external sign-in, and tour.

### Registration and profile checkpoint
Teacher registration selects an active SubjectCatalog record. School registration persists normalized, deduplicated education levels. Authenticated users can view and update address, contact and location with rowversion checks. Build and HTTPS/SQL smoke suite passed, including direct persistence and stale-profile assertions.

### Protected tour checkpoint
Imported the original tour markup and scene assets. MVC enforces the Student role, and browser storage controls display preferences only. HTTPS/Edge checks confirmed teacher denial and authenticated RTL simple-mode initialization. Private classroom deep linking waits for server-backed enrollment/channel membership. No Google or SMTP configuration was found in application settings or environment variable names. Google sign-in and recovery delivery remain unavailable; no fallback credential or token exposure was added.

### Annual roster read checkpoint
Added manager-scoped annual roster with effective placement snapshots and a link from academic years. Verified an empty roster, a persisted enrollment, and a cross-school denial over HTTPS against the isolated SQL database. Next: implement confirmed enrollment/placement writes, then section maintenance and teaching assignments. Recovery still needs secure mail delivery configuration; Google requires OAuth configuration. Phases 6–9 and Figma are not started.

### Phase 5 enrollment and placement write checkpoint

The RTL annual roster now creates annual enrollments for existing enrolled school-student records and changes their grade/section placement. Every write requires a school manager, confirmation, and an active grade and section that match the selected non-archived school year. The existing serializable school lock and SQL uniqueness constraints protect atomic writes and duplicates. Placement updates require the enrollment rowversion and a reason. The enrollment ID remains stable; a move closes the prior placement and appends a linked snapshot with actor and reason. The roster and placement history show newest records first.

Changed AcademicYearsController.cs, Roster.cshtml, the shared _PlacementFields.cshtml partial, and tests/account-smoke.cjs. The .NET solution built with zero warnings and errors. The expanded HTTPS smoke suite passed against ORBIT_MVC_Dev_7d4d79ac. It verified creation, movement, duplicate and stale-write rejection, cross-school denial, mismatched grade/section and year, archived-year protection, exact history linkage and timestamps, and retention of an existing enrollment. An initial smoke assertion expected a direct 403 and was corrected to check the existing cookie-auth access-denied redirect.

Enrollment status transitions and student onboarding are outside this slice. Next checkpoint: safe section maintenance (rename and archive), preserving historical placement snapshots and preventing changes that would invalidate dependent records. Phases 6–9 and Figma remain untouched.

### Phase 5 safe section maintenance checkpoint

School managers can rename and explicitly archive active sections through the existing Arabic RTL section list. Rows remain visible newest-first, including archived sections. The write path checks tenant, academic year, section rowversion, and grade/year name uniqueness (including Arabic section aliases). Archives are rejected while a placement is open or scheduled; no students are moved. Rename and archive keep section IDs, enrollment rows, and historical placement snapshots intact. Existing placement validation excludes archived sections.

Changed AcademicYearsController.cs, Sections.cshtml, and tests/account-smoke.cjs. Build passed with zero warnings/errors. The full HTTPS suite against ORBIT_MVC_Dev_7d4d79ac passed rename, alias collision, stale write, cross-school denial, archived-year rejection, active-placement archive rejection, explicit archive confirmation, archived-target rejection for create and move, and SQL checks for unchanged enrollment and placement history counts. No database reset or schema changes.

Next checkpoint: school-scoped teaching assignments and subject adoption, including roster eligibility and year/section ownership validation. Enrollment status transitions and onboarding remain separate. Phases 6–9 and Figma were untouched.

### Phase 5 subject adoption and teaching assignment checkpoint

Added a standalone school Subjects page for catalog adoption, archive and reactivation. Catalog and adoption IDs remain intact. Teacher list and details are scoped to a selected year and school; managers create, replace and retire primary teaching assignments from teacher details. Replacement retires the previous row and creates a linked replacement with a reason and actor in the same transaction. Assignments remain readable in archived years. Active assignments block section archive and block subject archive in writable years. Existing timetable cell references block assignment replacement/retirement here; timetable functionality was not changed.

Changed AcademicYearsController.cs and AcademicYearsController.Teaching.cs, AcademicYears Index/Subjects/Teachers/TeacherDetails/_TeachingFields views, Account/Profile.cshtml, and tests/account-smoke.cjs. Final build passed with zero warnings/errors after stopping the previous development host and fixing Razor markup. Full HTTPS smoke suite passed against ORBIT_MVC_Dev_7d4d79ac. Verified adoption, duplicate adoption, assignment, invalid teacher/catalog/grade/section/year, tenant denial, duplicate and different-teacher primary conflicts, stale updates, linked replacement, retirement, archive/reactivation, and history preserved after year rollover. No schema changes or database reset.

The UI uses existing school-teacher roster records; creating or linking roster records remains a separate workflow. Next checkpoint: school teacher roster and account-link lifecycle, using the existing school-scoped schema and approval rules. Timetables, channels, monitoring, Phases 6–9 and Figma were not advanced.

Current Code First work targets ORBIT_Development. See CODE-FIRST-CONTINUATION.md for the partial creation state and recovery decision. Earlier catalog references are historical.

### Phase 11 educational assignments

Added teacher drafts, publication and closure within eligible school channels, with exact section targeting and an Amman deadline. Students see published work only when their verified placement matches the target. Archived reads follow Phase 10 history rules. Added two tables through the additive EducationalAssignmentsFoundation migration in ORBIT_Development. Release built with zero warnings and errors. Authenticated HTTPS and Edge passed for assignments. The Phase 10 channel suite and Phase 9 manager timetable suite also passed on the Phase 11 host. See CODE-FIRST-CONTINUATION.md for verification and the modified files.

### Phase 12 student assignment submissions

Students with verified placement can submit text and optional PDF, JPEG, PNG or WebP files while an assignment is published in an active year. The first submission may be late. Edits require a matching version and must arrive before the deadline. Eligible owners and currently authorized teachers can review submissions and download attachments privately. Closure and year archival block writes.

Applied 20261111161313_StudentAssignmentSubmissions to verified local ORBIT_Development. Release built with zero warnings and errors. The Phase 12 HTTPS and Edge suite, targeted Phase 10 and 11 regressions, exact deadline comparison, and isolated fixture cleanup passed. See CODE-FIRST-CONTINUATION.md for limits and verification scope.

### Phase 13 assignment grading and evaluation release

Teachers set an assignment maximum while it is a draft, save private evaluations, and explicitly release grades and corrections. Students see only the latest release while eligible. Approved school managers have a read-only, filtered overview of their school. Every grade change appends an audit revision in the same transaction.

Applied 20261111164400_AssignmentEvaluationRelease to verified local ORBIT_Development. All four existing assignments received the 100-point default. Release built with zero warnings and errors. Phase 13 HTTPS, Edge, authorization, release privacy and audit checks passed alongside targeted Phase 11 and 12 regressions and isolated fixture cleanup.

### Phase 14 academic monitoring

Approved school managers and currently assigned teachers can record attendance, behavior, descriptive academic performance and general notes against verified student placements. Records have private, append-only history and row-version concurrency. Archived contexts are read-only. The school- and teacher-scoped overview adds filters, pagination and live assignment submission, late submission and released evaluation statistics.

Applied 20261111172341_AcademicMonitoring to verified local ORBIT_Development. Release built with zero warnings and errors. Phase 14 HTTPS and Edge, targeted Phase 11–13 regressions and isolated fixture cleanup passed.

### Phase 15 student promotion and graduation

Approved school managers can preview and execute Promote, Repeat, Exclude and Graduate decisions for an active-to-upcoming year transition. Grade 12 defaults to graduation. Promote and Repeat require explicit destination sections. Execution preserves source history. A reasoned correction can withdraw an untouched upcoming placement or revoke a graduation while retaining the original decision. Later dependencies and year activation block automatic corrections.

Applied 20261111174254_StudentPromotionAndGraduation to verified local ORBIT_Development. Release built with zero warnings and errors. Phase 15 HTTPS and Edge, academic-year and enrollment workflows, targeted Phase 14 regression and isolated fixture cleanup passed.

### Phase 16 recruitment, applications, interviews and meetings

Approved school managers can create, edit, publish and close opportunities, review teacher applications, and manage interviews. Teachers apply with consent and can follow their own applications and interviews. Multiple scheduled interviews per application are allowed. A final decision requires no interview and cancels scheduled interviews transactionally with audit entries.

Applied 20261111184457_RecruitmentAndInterviews to verified local ORBIT_Development. Release built with zero warnings and errors. Phase 16 HTTPS and Edge, account and navigation checks, targeted Phase 10–12 regressions and isolated fixture cleanup passed.

### Phase 17 accounts, profiles and notifications

Added role-scoped profile settings, Identity password recovery and confirmed email change. Credential changes revoke stale sessions and add essential security notifications. The shared bell and history support per-user read state, pagination and optional category preferences. Assignment, submission, release and recruitment events write scoped notifications in the same transaction as their domain changes.

Applied 20261111192259_AccountSecurityAndNotifications to verified local ORBIT_Development. Release built with zero warnings and errors. HTTPS, Edge, pending-school registration, isolated mail pickup, disabled delivery and targeted Phase 10–13 and 16 regressions passed. Live SMTP remains unconfigured.

### Phase 18 final audit and targeted fixes

Replaced the browser-local Settings shell with authenticated account navigation and retained browser appearance and language preferences. Fixed learning-meeting lookups on the current schema to show a localized unavailable page. Updated teacher navigation to expose school channels and show planner availability. School review now checks the current Admin grant, including inside the decision transaction.

Release passed with zero warnings and errors. The guarded Phase 18 HTTPS/Edge suite passed role and school isolation, settings, meeting fallback, RTL Light/Dark and fixture cleanup. No migration was needed. Production readiness remains gated by the deployment checks in CODE-FIRST-CONTINUATION.md.

### Step 5.2.4 School AI Workspace (branch `phase5.2.4-school-ai-workspace`, from `edae2d7`)

School admins manage their own school's private AI knowledge base at `/schools/{id}/ai/knowledge` (modal-first, Arabic/English,
light/dark, responsive), behind the master switch plus the `SchoolWorkspace` feature switch. It reuses the Admin AI workflow
(`AiSourceAdminService`, now actor-based), ingestion queue, private original storage and `AccessPolicy`; no second engine.
Added: school-source classification (policy, instruction, curriculum resource, educational material) that decides student
visibility; curriculum/edition linkage; per-school queue limit; retry of temporarily failed jobs; prompt-injection hardening of
`<source>` blocks. One additive migration (`ai.KnowledgeSources.SchoolKind`, not applied to `ORBIT_Development`).

Verification (isolated catalogs only): Orbit.Ai tests 68/68; AI integration checks 409/409 (including all Phase 5.2.3 checks);
78 HTTPS checks and 25 real-browser checks (Edge, 1440px and 390px, AR/EN, light/dark); localization contract OK; Release solution
build with 0 warnings and 0 errors. See `docs/AI-INTEGRATION-5.2.md` (Step 5.2.4) for decisions that need owner confirmation.

### Step 5.2.4 integrated (local, `orbit-mvp-integration`)

Integrated by fast-forward from `phase5.2.4-school-ai-workspace` (approved commit `70f83ee`, baseline `edae2d7`). The Admin AI sidebar
entry now uses the supported `learn` icon (it used an unknown name and fell back to the home icon); a check keeps both AI links on
supported icons. The isolated test catalog entry added to `OrbitAuthentication` is an exact name + exact instance pair, active only in
the `AreaMigrationTest` environment, exactly like the earlier entries; it does not widen the guard and never touches `ORBIT_Development`.

**Product decisions approved for the MVP:**
1. School policies and instructions are staff-only; curriculum resources and educational materials are also readable by the school's students. A School source with no classification is staff-only.
2. Policies and instructions are not linked to the curriculum; learning material must be, so the edition, grade and subject always come from a curriculum item.
3. A source's classification and scope cannot change after creation (mis-classified: create a new source and retire the old one).
4. Retry is offered only for temporary failures (interrupted or timed out) whose upload is still kept (7 days); other failures need a new upload.
5. One school per manager: a manager of several schools gets no school (403) until a validated active-school choice exists.

**Remaining limitations:** teachers and students have no page (school material reaches them through later AI features); no OCR; a hostile
PDF is still parsed inside the web process, bounded by size, time and queue limits; quotas are not enforced until Step 5.2.8.
Prompt tag neutralization is only one hardening step, NOT complete protection against prompt injection. Authorization and retrieval
boundaries (school, role, classification, approved version) are enforced in code and the database, independently of model behaviour.

**Future improvements (not current requirements):**
* Explicit source audience configuration (today the audience is derived from the classification).
* Validated active-school context for managers (and members) of several schools.
* Localization of engine processing messages (they are English only).
* Stronger document-processing isolation (a separate process or sandbox) before production deployment.

### Step 5.2.5 Floating AI chatbot (branch `phase5.2.5-floating-chatbot`, from `c334f3b`)

One shared, Messenger-style assistant for Student, Teacher, School Admin and ORBIT Admin, mounted by the shared layout and rendered
only while the master switch and the Chatbot feature switch are on; every message still passes the closed quota policy. Reuses the
shared engine (new Chat task, bounded history, global-only reads for the ORBIT admin, one edition per answer). Conversations are
in-memory, owned per user/role/school, bounded and forgotten (see docs/AI-INTEGRATION-5.2.md). Page suggestions come only from
the person's own sidebar routes. No migration. Verified on isolated catalogs with a scripted model (allow-all quota + scripted model
exist only in the AreaMigrationTest environment).

### Step 5.2.5 integrated (local, `orbit-mvp-integration`)

Integrated by fast-forward from `phase5.2.5-floating-chatbot` (approved commit `d273dbe`, baseline `c334f3b`). The in-memory chatbot
retention policy is approved: server memory only; 30-minute idle expiry; 4-hour maximum life; 3 conversations per user; 24 messages
per conversation; last 6 messages as model context; strict user + role + school ownership (all enforced server-side; expired
conversations are swept on every chat start/lookup, so memory is bounded). The allow-all quota and scripted model exist only in the
isolated AreaMigrationTest environment (start-up fails anywhere else); the production quota policy is still the closed one.
Screenshots of the widget are kept in ORBIT-MVC/docs/screenshots/phase525/.

**Future requirements:** Student AI Learning gets its own persistent history and progress tracking (separate from the chat store);
student curriculum retrieval must use an explicitly selected or server-validated edition, not ranking; real-model quality and
performance are verified in Phase 5.2.9; multi-server deployments need a shared conversation store.
**Remaining limitations:** quota closed until 5.2.8; no streaming; admin guidance only from uploaded global knowledge.

### Phase 5.2.6 integrated (local, orbit-mvp-integration)

Student AI Learning (implementation commit d2c53c8 plus verification commit 98b5d01 and the integration notes) was integrated by
fast-forward onto e3cdefb after the final focused checks on the committed state: Release build with 0 warnings and 0 errors;
Orbit.Ai tests 75/75; AI integration checks 544/544 (45 migrations, Phase526StudentAiLearning is the newest, the EF model matches
the snapshot); localization contract OK; and a live focused check (tests/student-ai-limits-phase526.cjs, 14 checks) of the fixes:
80 page reads are never rate limited while repeated model-calling actions still answer 429, practice answers are not counted,
anti-forgery is still enforced, citation versions render as v1, the theme script is loaded, and another student gets 404 for
someone else's session. The allow-all quota and scripted model stay limited to the isolated AreaMigrationTest environment; the
production quota policy is still the closed one. No migration was applied to ORBIT_Development. Screenshots: docs/screenshots/phase526/.

Remaining limitations: the closed quota blocks ordinary model use until Step 5.2.8; real-model educational quality (especially
Arabic) and performance are verified in Phase 5.2.9; the scripted model returns English source text, so the Arabic screenshots show
the interface and RTL layout, not answer quality; the earlier chatbot future requirements (shared conversation store, validated
curriculum edition) still apply.
### Phase 5.2.7 Teacher AI Studio (task branch; awaiting integration)

Create Lesson and Prepare Lesson now share the existing AI engine, authorized RAG sources, explicit curriculum edition, teacher identity, feature gates and quota checks. Teachers can edit, reorder, regenerate, duplicate and resume private drafts. Create drafts can become preparation drafts; preparation drafts can be copied into the existing manual Lesson Planner. My Resources lists the teacher's AI drafts alongside existing resources. Word and PowerPoint exports use the saved edits; the PDF action opens a print-ready view for browser Save as PDF. The feature remains gated and the production quota remains closed.

Focused verification on an isolated Phase 5.2.7 LocalDB catalog: 572/572 AI integration checks, 75/75 offline AI tests, localization contract, clean Release builds, and 23/23 live browser checks across school and independent teacher accounts. Screenshots: `docs/screenshots/phase527/`. No ORBIT_Development data was used. Real-model educational quality remains a Phase 5.2.9 check; production quota opening belongs to Phase 5.2.8.

### Phase 5.2.7 integrated locally (`orbit-mvp-integration`)

Fast-forwarded the approved Teacher AI Studio commit `b7f1f12` from `phase5.2.7-teacher-ai-studio` onto the `1bd9aca` baseline. The final focused gate passed: Release solution build (0 warnings, 0 errors), AI integration checks (572/572), offline AI tests (75/75), and localization contract. The isolated migration check applied all 46 migrations, confirmed the EF snapshot and 13 AI tables, and retained the existing source-authorization upgrade rules. The implementation's 23/23 live browser checks and 13 real-page screenshots are retained in `docs/screenshots/phase527/`. No migration was applied to `ORBIT_Development`.

Temporary fixture credentials were invalidated by locking all four fictional accounts in the dedicated Phase 5.2.7 LocalDB catalog. Automatic execution approval blocked deletion of the external password file; it remains at `C:\Projects\ORBIT-Verification\phase527\password.txt` for manual cleanup. It is outside Git and was never printed or committed. PDF remains browser print-to-PDF, presentation images require an authorized image source, real-model educational quality awaits Phase 5.2.9, and ordinary-user AI quota opening belongs to Phase 5.2.8.

### Design system: Aqua & Teal identity and shared component showcase (task branch `design-system-aqua-teal`; awaiting approval)

The Emerald identity is replaced platform-wide by the approved Aqua & Teal palette (Primary `#4FA3A5`, Accent `#85CED1`, Light `#DCE8EB`, Deep navy `#121A24`, White). `orbit-tokens.css` is the single source of truth (palette, semantic light/dark tokens, shape and motion); the legacy `--orbit-*`/`--identity-*` variables are aliases of it and about 140 hardcoded emerald/cyan colour literals in CSS, views and scripts were moved to tokens. Accessible darker steps carry text and button fills (WCAG checked in both themes by `tests/design-contrast.cjs`); `tests/design-palette-scan.cjs` blocks retired colours. Retired `footer-identity-boundary.css` and the duplicate palette-preview page (`/palette-preview` now redirects to the new admin-only component showcase `/design-system`). New shared partials `_PageHeader`, `_StatCard`, `_EmptyState`, button busy/active states and tooltips; AGENTS.md and `docs/ORBIT-UI.md` hold the permanent design rules. `tests/design-system-screenshots.cjs` checks the four workspaces and showcase in light/dark, English/Arabic, desktop/phone and proves that changing one token recolours every workspace. No business logic, database data or RAG content changed.
