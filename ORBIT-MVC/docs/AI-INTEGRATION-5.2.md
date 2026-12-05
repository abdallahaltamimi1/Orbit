# ORBIT AI integration — Phase 5.2.1 and 5.2.2

## Audience-based knowledge access (replaces the "kind decides who reads" rule of Step 5.2.4)

**Two separate ideas.** *Classification* (`SchoolSourceKind`: Policy, Instruction, CurriculumResource, EducationalMaterial) says what a school
document IS and whether it belongs in the curriculum. *Audience* (`SourceAudience` flags: Management 1, Teachers 2, Students 4) says WHO in
the owning school may use it. Older text in this file that says students "never see" policies or that the kind decides readers describes
Step 5.2.4; since this change only the audience decides. New sources default by kind (policy/instruction -> management + teachers;
resource/material -> all three) and the manager may change it at creation and later.

**Where it is enforced.** `AccessPolicy.CanRead` -> `CanReadSchoolSource`: same school, then `IsInAudience(role, source.Audience)`. The SQL
store narrows by authorization/active version/school first and lets `AccessPolicy` decide, so the audience applies before retrieval and
ranking for every AI entry point (chat, Student learning, Teacher Studio, school workspace). An audience of 0 reads nothing, and the
database refuses a school source without an audience (`CK_KnowledgeSources_Audience_Scope`). Platform-admin access to school sources is
unchanged. Authorization, approval, active version, revocation, retirement, school and curriculum-edition isolation are separate filters that
still apply on top.

**Changing it.** `AiSourceAdminService.ChangeAudienceAsync` (manager of the owning school only; `POST /schools/{id}/ai/knowledge/{source}/audience`)
validates (at least one, only the three known values), saves the change, an `AudienceChanged` audit row and a knowledge-revision bump in
one transaction. Nothing is cached, so the next request follows. `ChatConversation.KnowledgeRevision` ties each chat conversation to the
revision it started under: after any change its transcript is no longer returned and its earlier answers are not sent to the model.
Saved Student sessions and Teacher drafts already re-check readability (`SourcesReadableAsync`) and so follow the same rule.

**Migration.** `Phase53AudienceKnowledgeAccess` (additive, with `docs/migrations/Phase53AudienceKnowledgeAccess.sql` and `.rollback.sql`):
existing school sources keep exactly their previous readers (learning material 7, everything else 3). Rehearsed on a restored copy of
ORBIT_Development; the live database is not changed until the owner approves.

## Local operational readiness: three separate quota policies

| Where | Setting | Quota policy | Model |
|---|---|---|---|
| Production / default | `Orbit:Ai:Enabled=false` | `ClosedAiQuotaPolicy` (refuses everything) | n/a |
| Owner's local Development run | `Orbit:Ai:DevelopmentAccess:Enabled=true` (only accepted in the `Development` environment) | `DevelopmentAiAccess`: any authenticated student, teacher, school admin or ORBIT admin; anonymous refused | real Ollama |
| Isolated verification catalogs | `Orbit:Ai:Verification:RealProvider=true` (only `AreaMigrationTest`) | `BoundedVerificationQuotaPolicy` (fixed counts) | real Ollama |
| Isolated scripted tests | `Orbit:Ai:Verification:Enabled=true` (only `AreaMigrationTest`) | allow-all | scripted stand-in |

None of them is a commercial quota (deferred until before public launch). Authorization, rate limiting, provider concurrency, feature
switches, cancellation and usage logging apply in all of them. See `PROGRESS.md` for the database status and daily startup steps.

## Phase 5.2.9: real-model verification (stopped early; reusable parts kept)

**Execution order now:** local operational readiness first; Phase 5.2.8 (quotas) is deferred until after real-AI verification,
full functional verification and the final UI/UX reconstruction, and commercial quotas are only needed before public launch.

**How to verify with the real model.** Start the web host in the `AreaMigrationTest` environment against an exactly approved
isolated catalog with `Orbit__Ai__Enabled=true`, `Orbit__Ai__Verification__RealProvider=true`, the Ollama model and
`Orbit__Ai__Ollama__NumGpu=0` on CPU-only machines (optionally `Orbit__Ai__Verification__Quota__MaxRequestsPerUser` /
`MaxRequestsInTotal`). Only the quota policy changes (`BoundedVerificationQuotaPolicy`, in memory, reset on restart); the model,
retrieval, authorization, rate limits, concurrency limit, cancellation and feature switches are the production ones. The mode
refuses to start outside `AreaMigrationTest` or together with the scripted model (`Orbit:Ai:Verification:Enabled`). It is a
verification aid, not a product quota. The isolated catalog `ORBIT_Phase529_RealAi_20261205` is built by `tests/RealAiFixture`;
scripts are in `tests/real-ai/` (see their header comments). Book files, raw answers and logs stay outside Git.

**Known issues found (for focused follow-up, none fixed here):**
1. Retrieval/answer failures on worked-example questions that the book answers: Q04 (54 km/h → m/s) was refused by the retrieval
   gate (no model call, 14 s); Q05 (2 h → s) and Q07 (5.6 g → kg) were refused after generation (model declined or the
   grounding guard discarded the answer). Suspects: numbers/units/Latin tokens counting as "distinctive question terms" in the
   term-coverage gate, and garbled table/example text from two-column PDF extraction.
2. A citation pointed at the glossary page instead of the table page for the seven SI base quantities, and the answer contained
   a mistranslated Arabic term; the lexical grounding guard cannot detect either.
3. PDF extraction: two-column layout and tables are interleaved, headings are mislabelled, page 4 has no text layer (OCR).
4. Chat latency with `gemma3:4b` on the CPU-only laptop was 14–74 s per answer (first call after a cold start about 76 s).
5. The hosts' integration-check instance `ORBIT_Phase527_Checks_20261205` had orphaned database files; they were removed
   and the instance re-created so the suite could run (576/576).

## Phase 5.2.6: Student AI Learning (task branch)

### Focused live verification

The separate Phase 5.2.6 verification branch ran the real MVC host with fictional students, a guard-compatible
isolated LocalDB catalog, private test storage, scripted AI and the isolated verification quota. The normal closed
quota was also checked in a second host configuration. The learning flow passed 94 focused browser checks across
English/Arabic, desktop/mobile and light/Deep Space. Screenshots and their index are in
`docs/screenshots/phase526/`. The AI integration checks passed 544/544 after the fixes, and the Release build and
localization contract passed.

Browser review found and fixed four presentation/workflow defects. `_StudentAiCitations.cshtml` now renders the
source version value correctly. `StudentAiLearningController` rate-limits only actions that call the model, so normal
page reads and practice answers do not exhaust the existing 20-per-minute model-call limit. Both learning Razor
views load the established appearance script, so theme choice survives POST redirects. Session forms now show a
localized status and cancel link while a model request is pending. This does not change the AI engine, quota rules,
source authorization or official school records.

`StudentAiLearningController` owns the student-only `/student/ai-learning` routes. It checks the master and Student
Learning feature switches, resolves the signed-in student and delegates to `StudentAiLearningService`. The dashboard
entry point is also gated. The normal quota policy remains closed; only the isolated verification container replaces
the quota and provider with scripted stand-ins.

The student selects a real curriculum Subject, Unit or Lesson. `AiCurriculumService` resolves its Country → Curriculum →
Edition → Grade → Subject ancestry. The service stores the exact edition ID and current school ID in a new
`ai.LearningSessions` row. It checks a verified active school placement grade when one exists; independent students
choose their own curriculum. The row holds bounded server-side JSON for generated explanations, citations, practice
questions, answer keys, attempts and summary. The browser model omits answer keys. A rowversion rejects simultaneous
updates, and the migration refuses to drop a nonempty session table during downgrade.

For an AI action the request goes through the shared quota, edition-aware retrieval, source authorization, local model,
citation validation and usage log. A task-specific retrieval query keeps generation instructions out of source search.
Practice questions must follow a strict two-line format with one multiple-choice and one short-answer question;
malformed output is discarded. Objective answers are checked by the server and recorded as formative practice, never
school marks. The student may retry after a hint. Experiment links are fixed existing ORBIT lab routes; no model can
invent a URL. Master records a cited summary and transparent correct/attempt counts, not an AI judgment of mastery.

Each session read and write checks owner, current school context, curriculum identity and grade. Every saved cited
source/version is checked against the current permission-filtered knowledge store. A revoked, retired or inaccessible
version immediately hides previously generated content and blocks further actions. History is filtered to the current
school context. The floating chatbot's temporary browser conversation store is unrelated.

Study these files in order: `Orbit.Web/Controllers/StudentAiLearningController.cs` (routes and gate),
`Orbit.Web/Ai/StudentLearning/StudentAiLearningService.cs` (workflow),
`Orbit.Web/Ai/StudentLearning/LearningState.cs` (bounded state and question parser),
`Orbit.Web/Data/AiLearningSession.cs` and `Data/Migrations/*_Phase526StudentAiLearning.cs` (storage), then
`Orbit.Ai/src/Orbit.Ai/Rag/RagService.cs` (shared retrieval). `tests/AiIntegrationChecks/StudentAiLearningChecks.cs`
shows the isolated lifecycle and security checks.

Limits: the normal quota still blocks ordinary model use until quota policy work. Free-form short answers receive
deterministic exact-match feedback rather than AI grading. Real-model educational quality remains a Phase 5.2.9
release check. The scripted model may return English source text while the surrounding interface is Arabic; real-model
Arabic educational quality is not established by these screenshots. No migration was run on `ORBIT_Development`.

Status: **registered and stored, not exposed.** There are no AI controllers, pages, menu items or widgets yet, and the
master switch `Orbit:Ai:Enabled` is `false`. Later steps (5.2.3 onwards) build the visible features on top of this.

This note is written for the project owner. It explains what exists, how a request will travel through it, and which
files to read first.

## 1. What was built

| Step | What | Where |
|---|---|---|
| 5.2.1 | The AI engine (`Orbit.Ai`) is plugged into ASP.NET Core through dependency injection. | `Orbit.Web/Ai/AiServiceRegistration.cs`, one call in `Program.cs` |
| 5.2.1 | The signed-in user is translated into the engine's `AiPrincipal` (role + school). | `Orbit.Web/Ai/AiPrincipalResolver.cs` |
| 5.2.1 | A master switch, start-up validation of AI settings, and a fail-closed quota. | `AiFeatureGate`, `AiOptionsValidator`, `ClosedAiQuotaPolicy` |
| 5.2.2 | Documents (sources, versions, chunks) live in ORBIT's SQL Server database, schema `ai`. | `Orbit.Web/Data/AiStorageModels.cs`, `Orbit.Web/Ai/SqlServerKnowledgeStore.cs` |
| 5.2.2 | One additive migration creating five tables. | `Orbit.Web/Data/Migrations/*_Phase52AiStorage.cs` |
| 5.2.2 | A usage log that stores who/when/what kind, never the question or answer. | `Orbit.Web/Ai/SqlServerAiUsageLog.cs` |

## 2. Why it is built this way

* **One engine, many doors.** `Orbit.Ai` knows nothing about ORBIT's web app or database. The web app adapts to it
  (`Orbit.Web/Ai`), so the chatbot, student, teacher, school and admin surfaces will all share one engine.
* **Security lives in the data layer, not in prompts.** The store only returns chunks the caller may read, and the
  decision is made by the single `AccessPolicy` class. A student of school B can never receive text from school A, so that
  text can never reach a prompt. The database also refuses impossible data (a School source with no school, an
  "Authorized" source with no licence note, two active versions).
* **Fail closed.** Anything doubtful (unknown role, two roles, two schools, unapproved school) gives the user *less* access.
* **A resolver, not the planned `IAiPrincipalFactory`.** The engine's contract is synchronous and claims-only, but a
  student's school is not in the login cookie and needs a database lookup. The contract is left untouched (and unused for
  now); the host-side `IAiPrincipalResolver` is async. `INTEGRATION-PLAN.md` still names the factory.
* **Additive only.** The migration only creates new tables in a new schema. No existing table is changed.

## 3. Request lifecycle (what will happen once a feature uses this)

```
Browser (signed-in user)
  -> ASP.NET Core controller           checks AiFeatureGate (closed => 404) and the user's role
  -> IAiPrincipalResolver              role claim + school from the database  => AiPrincipal   (never from the form)
  -> IAiQuotaPolicy                    may this user ask now?                                    (closed until 5.2.8)
  -> RagService (Orbit.Ai)             validate -> retrieve -> generate -> check -> cite
       -> HybridRetriever              asks the store for readable chunks, ranks them
            -> SqlServerKnowledgeStore opens a short scope, gets OrbitIdentityContext, queries schema "ai",
                                        then AccessPolicy decides what the caller may see
       -> OllamaProvider               sends ONLY the question + permitted source text to the local model
  -> IAiUsageLog                       one row: user, school, task, status, model, time  (no text)
  <- answer with citations (source title, version, pages)
```

## 4. Files to study, in this order

1. `Orbit.Ai/docs/ARCHITECTURE.md` — the engine's design (read once).
2. `Orbit.Web/Ai/AiServiceRegistration.cs` — what is registered and why (start here for dependency injection).
3. `Orbit.Web/Ai/AiPrincipalResolver.cs` — how a login becomes an AI identity.
4. `Orbit.Ai/src/Orbit.Ai/Security/AccessPolicy.cs` — the permission rules, 40 lines.
5. `Orbit.Web/Data/AiStorageModels.cs` — the tables and their safety constraints.
6. `Orbit.Web/Ai/SqlServerKnowledgeStore.cs` — how documents are saved (one transaction) and read (permission first).
7. `tests/AiIntegrationChecks/` — what is proven, written as plain sentences.

## 5. Concepts and patterns used

| Concept | Where | Why |
|---|---|---|
| Dependency injection | `AddOrbitAiIntegration` | Classes receive what they need instead of creating it; easy to swap and test. |
| Interface / Dependency inversion | `IKnowledgeStore`, `IAiPrincipalResolver`, `IAiUsageLog`, `IAiQuotaPolicy` | The engine depends on small interfaces; SQL Server, SQLite or a fake can sit behind them. |
| Adapter | `SqlServerKnowledgeStore` | Translates the engine's types to ORBIT's tables and back. |
| Single source of truth | `AccessPolicy` | One definition of "who can read what" for every store. |
| Fail-closed defaults | `ClosedAiQuotaPolicy`, resolver, feature gate | A mistake denies access instead of granting it. |
| Options pattern + validation | `AiOptionsValidator` | A wrong setting stops start-up with a clear message. |
| Unit of work / transaction | `AddVersionAsync` | A new document version is stored completely or not at all. |
| Append-only audit | `AiUsageRecord` | History cannot be edited or deleted. |
| Scope per operation | store opens its own scope | A singleton cannot hold a per-request DbContext; each call gets a fresh one. |

## 6. Decisions that are still open (need the product owner)

1. **Source authorization.** Who authorizes curriculum PDFs, school uploads and teacher uploads, where is the licence
   note recorded, and may a *new version* of an authorized source inherit the authorization? (Today it inherits; only an
   explicit administrator action, built in 5.2.3, may change it.)
2. **Quotas.** Free/Pro limits per role (questions per day, teacher drafts per month). The subscription catalog has no AI
   feature yet. Until decided, every request is refused by `ClosedAiQuotaPolicy`.
3. **Users with several schools.** A teacher or student on two rosters gets no school (school-scoped sources are hidden).
   Should they choose an active school instead?
4. **SQL Server storage.** Embeddings are stored as `varbinary(max)` and compared in memory (fine for thousands of chunks
   per school). The native `vector` type or an external vector store is a later scale decision. Original files are
   stored privately on disk, with their version metadata in SQL Server.
5. **Production capacity.** Ollama concurrency is 1 by default; classroom load needs a GPU host or a smaller model.
6. **Usage-log retention** and who may read it (admin screen arrives in 5.2.3).

---

# Step 5.2.3 — Admin AI Management

Status: **admin-only.** The pages live under `/admin/ai` and are linked only from the Admin sidebar. No student, teacher or
school page, controller or menu entry can reach the AI engine (a check in `tests/AiIntegrationChecks` enforces this).

## What was built

| Area | Page / route | Main files |
|---|---|---|
| Overview: read-only service settings, health check, feature switches, usage, recent changes | `/admin/ai` | `AdminAiController`, `AiFeatureService`, `AiHealthService`, `AiUsageReportService` |
| Global curriculum tree (Country › Curriculum › Edition › Grade › Subject › Unit › Lesson) | `/admin/ai/curriculum` | `AdminAiCurriculumController`, `AiCurriculumService` |
| Knowledge sources: upload, ingestion status, details, versions, authorization | `/admin/ai/sources` | `AdminAiSourcesController`, `AiSourceAdminService`, `AiIngestion.cs` (queue, runner, worker) |
| Quota rules (stored, no numbers shipped, safe default = no access) | `/admin/ai/quotas` | `AiQuotaService` |
| Audit of every change | shown on the overview | `AiAdminAudit`, table `ai.AdminAudit` |

New tables (migration `Phase523AdminAiManagement`, additive): `ai.CurriculumNodes`, `ai.IngestionJobs`, `ai.FeatureSwitches`,
`ai.QuotaRules`, `ai.AdminAudit`, plus approval columns on `ai.SourceVersions` and a curriculum link on `ai.KnowledgeSources`.
The additive `Phase523CurriculumAndOriginals` migration adds edition identity to sources and `ai.OriginalDocuments`.
Existing Grade-rooted trees move beneath an **Unassigned › Legacy curriculum › Legacy edition** path; their IDs and
source links remain intact. This label avoids guessing which country or edition an older record belongs to.

## How the owner's decisions are applied

1. **Global sources are authorized by an ORBIT Admin.** Only platform admins can create, approve, reject, revoke or retire
   global (Curriculum / TeacherOnly) sources. The shared `AccessPolicy.CanManage` rule decides, so it is the same rule the
   AI engine uses. School and teacher-private sources are deliberately **not** managed here (Step 5.2.4 onward).
2. **New versions need fresh authorization.** `SqlServerKnowledgeStore.AddVersionAsync` now always stores a *pending*,
   inactive version. A database rule (`CK_SourceVersions_ActiveIsApproved`) makes it impossible for a pending version to be
   served. The previous approved version keeps being served until an admin approves the new one with a licence note.
3. **Quotas are configurable, never invented.** Admins enter every number. With no rule, nothing is allowed. Enforcement is
   Step 5.2.8; until then `ClosedAiQuotaPolicy` still refuses everything.
4. **Multi-school users stay fail-closed** (unchanged from 5.2.2).
5. **SQL Server only.** No new database technology.

## Request lifecycle: uploading a book

```
Admin browser (modal form, multipart)
  -> AdminAiSourcesController.Create         [Authorize(Roles = "Admin")] + anti-forgery + ActiveAdminAsync (database check)
  -> AiSourceAdminService.CreateAsync        validates title, scope, curriculum node, file type/size/%PDF- marker, open-job limit
        saves the file under a random name (AiUploadStorage), inserts source (Unverified) + job (Queued) + audit row, queues the job id
  <- redirect to the source page ("processing started")
Background: AiIngestionWorker (one job at a time)
  -> AiIngestionRunner                       re-checks the requester is still an admin, runs IngestionService (extract, chunk, embed)
        stores a PENDING version via SqlServerKnowledgeStore, retains the verified original privately, records
        chunks/warnings/safe error on the job, then deletes the temporary upload
Admin opens the source page, sees "Succeeded", presses Approve + writes the licence note
  -> AiSourceAdminService.ApproveVersionAsync   one transaction: old version off, new version on, source Authorized, revision +1, audit
  Now (and only now) the AI engine can retrieve that text.
```

## Original files and authorization

Successful uploads are retained under `App_Data/ai-originals` outside `wwwroot`, or under the configured
`Orbit:Ai:Ingestion:OriginalDirectory`. The storage class rejects a path inside `wwwroot`. Each file has a generated GUID
name ending in `.original`; the database holds its SHA-256 hash, byte length, extension, source ID and version number.
The temporary upload is removed after processing. The Admin download route rechecks active Admin status and global source
visibility for every request. There is no public static-file route, and user-supplied file names never form disk paths.

Back up the SQL database and this directory as one set. To restore, restore both to matching points in time and preserve
the configured directory path. Originals remain after source revocation or retirement so history can be re-embedded later.
There is no automatic age-based purge or end-user deletion in the MVP. If an operator must remove an original, first
establish the applicable retention decision and remove its database metadata and generated file together; leaving only
one side breaks reprocessing or creates an orphan. Failed metadata saves remove the newly copied file.

The 5.2.3 upgrade backfills `Approved` only for a previously active version of an `Authorized` source with a nonblank
licence note. All other historical versions become pending and inactive. Restoring source authorization requires an
already approved active version, checked within the same revision transaction. A new version always needs explicit review.

Retrieval accepts the stable curriculum edition ID in addition to grade and subject. New sources inherit that ID from
their selected tree node, so two editions using the same Grade 9 Physics codes can be filtered separately. Older records
without a tree link remain unclassified and should be assigned by an Admin after checking their actual curriculum.

## Files to study, in this order

1. `Orbit.Web/Ai/Admin/AiSourceAdminService.cs` — the authorization workflow and every rule around it.
2. `Orbit.Web/Ai/Admin/AiIngestion.cs` — queue, runner and worker (how slow work leaves the web request safely).
3. `Orbit.Web/Areas/Admin/Controllers/AdminAiControllerBase.cs` and `AdminAiSourcesController.cs` — how a controller stays thin.
4. `Orbit.Web/Data/AiAdminModels.cs` and the migration — the tables and their database-level rules.
5. `Orbit.Web/Areas/Admin/Views/AdminAiSources/Details.cshtml` — the modal-first pattern (`data-o-open`, `data-o-async`).
6. `tests/AiIntegrationChecks/AdminChecks.cs` and `AdminSecurityChecks.cs` — what is proven.

## Concepts and patterns used

| Concept | Where | Why |
|---|---|---|
| Thin controller / service layer | controllers vs `Ai/Admin/*Service` | Controllers only check identity and translate results; rules live in services that are easy to test. |
| Result object instead of exceptions | `AiAdminResult` | An expected failure ("licence note required") is a normal return value carrying a resource key, so the message is localized in one place. |
| Producer / consumer queue | `AiIngestionQueue` (Channel) + `AiIngestionWorker` | The web request stays fast; one worker gives a natural resource limit. The job row, not the queue, is the source of truth, so a restart loses nothing. |
| State machine | version `Pending → Approved / Rejected`, job `Queued → Running → Succeeded / Failed` | Each state has one meaning and the database refuses impossible combinations. |
| Template method (small) | `AdminAiControllerBase` | Every admin AI controller gets the same four protections without repeating them. |
| Append-only audit | `AiAdminAudit`, `ai.AdminAudit` | History of who changed what cannot be rewritten. |
| Defence in depth | attribute + database admin check + `CanManage` + DB constraints | A mistake in one layer does not open the door. |

## Remaining limitations and open decisions

* The remediation was checked in a live isolated browser session, including the Arabic Deep Space mobile Source Details
  page. Broader visual review of the other Admin AI pages remains covered by the previous focused review.
* Service settings (model, endpoint, limits) are displayed, not edited. Changing them stays a deployment decision.
* Quota rules are stored and audited but not enforced until Step 5.2.8, and they do not yet read the subscription plan.
* Existing uploads made before this migration have no retained original and still need re-uploading for re-embedding.
* A PDF is parsed in-process (`PdfPig`). Size, time and queue limits bound the cost, but a hostile PDF is a residual risk;
  uploads are admin-only for this reason. Scanned PDFs without a text layer fail with a clear message (no OCR).
* Re-uploading the same content while an older identical *pending* version exists creates another pending version.
* Whether a new version of an authorized source may ever skip review (for example a typo fix) remains a product decision;
  today it never does.

---

# Step 5.2.4 — School AI Workspace

Status: **school admins only, behind two switches.** The page `/schools/{schoolId}/ai/knowledge` exists only while the
deployment master switch (`Orbit:Ai:Enabled`) AND the admin's `SchoolWorkspace` feature switch are on; otherwise it answers 404
and the sidebar link is absent. Students and teachers have no page here: they only benefit later, through retrieval.
No chatbot, student AI Learning, teacher studio or quota enforcement was added.

## What a school admin can do

Upload documents (PDF/txt) into their school's **private** knowledge base, classify them, link learning material to the curriculum
(Country › Curriculum › Edition › Grade › Subject › Unit › Lesson), watch processing, review each version (approve with a note, or
reject with a reason), revoke / restore the authorization of a source, retire a source, download retained originals, retry jobs that
failed for a temporary reason, and see the source's recent activity.

## Decisions applied (approved by the owner for the MVP)

1. **Classification decides who in the school may read a source** (enforced in `AccessPolicy`, the single permission rule):
   *School policies* and *Instructions* are staff-only (teachers and school admins); *Curriculum resources* and *Educational
   materials* are also readable by the school's students. A School source with no classification is treated as staff-only.
2. **Policies/instructions are not linked to the curriculum** (they get the neutral filter value `General`, no edition). Learning
   material **must** pick a Subject/Unit/Lesson, which supplies grade, subject and the edition id, so editions never mix.
3. **Classification and scope cannot change after creation** (that would widen who can read it). Mis-classified? Create a new
   source and retire the old one. The edition cannot change once a source has versions (as for global sources).
4. **The approval note** (stored in the existing `LicenseNote` column) is the school's statement that it may use the document.
5. **Retry** is offered only for temporary failures (interrupted by a restart, or timed out) whose upload is still kept (7 days);
   an unreadable file would fail again and must be re-uploaded.
6. **One school per manager.** A manager of several schools gets no school from `IAiPrincipalResolver`, so the workspace answers
   403 (fail closed) until an "active school" choice exists. The route's school id is only a request: it must equal that school.
7. **Per-school queue limit** (`Orbit:Ai:Ingestion:MaxOpenJobsPerSchool`, default 3) so one school cannot block the others.

## Database change (one additive migration `Phase524SchoolKnowledgeBase`)

`ai.KnowledgeSources.SchoolKind` (nullable `varchar(20)`) plus two CHECK constraints: the value must be one of the four kinds, and
only `School` sources may have one. No table is created or altered otherwise; existing rows keep `NULL` (staff-only). Not applied to
`ORBIT_Development`.

## Request lifecycle

```
Browser (modal form, multipart)  ->  SchoolAiKnowledgeController (Area School, [Authorize(Roles="School")], anti-forgery)
  EnterAsync: AiFeatureService (feature on?)  ->  SchoolAiAccess (IAiPrincipalResolver + DB: active manager of THIS single school?)
  -> AiSourceAdminService (the same workflow the Admin pages use)
       ManagedSources(actor): the tenant boundary - only this school's School sources are ever reachable
       validate kind / curriculum / file (type, size, %PDF- marker) / per-school queue limit
       save upload under a random name (AiUploadStorage) + source (Unverified) + job (Queued) + audit row, queue the job id
  Background AiIngestionWorker -> AiIngestionRunner: re-checks the requester still manages the source's school,
       IngestionService (extract, chunk, embed) -> SqlServerKnowledgeStore stores a PENDING version,
       original retained privately (outside wwwroot), temporary upload deleted (kept only for retryable failures)
  School admin approves (note) -> one transaction: single active version, source Authorized, audit, revision +1
  Retrieval: SqlServerKnowledgeStore narrows candidates, AccessPolicy decides (school, role, kind) BEFORE any text is ranked
```

## Files to study, in this order

1. `Orbit.Ai/src/Orbit.Ai/Security/AccessPolicy.cs` — the school/role/kind read rule (`SchoolSourceKind` is in `Knowledge/Models.cs`).
2. `Orbit.Web/Ai/Admin/AiSourceAdminService.cs` — one workflow for admins and schools; read `ManagedSources` first.
3. `Orbit.Web/Ai/SchoolAiAccess.cs` — "may this person manage THIS school?".
4. `Orbit.Web/Areas/School/Controllers/SchoolAiKnowledgeController.cs` — a thin controller with one guard (`EnterAsync`).
5. `Orbit.Web/Ai/Admin/AiIngestion.cs` — runner re-check, retry rules (`AiIngestionFailure`).
6. `Areas/School/Views/SchoolAiKnowledge/*`, `wwwroot/school-ai/*` — the modal-first pages.
7. `tests/AiIntegrationChecks/SchoolChecks.cs`, `tests/school-ai-phase524.cjs`, `tests/school-ai-ui-phase524.cjs`.

## Concepts and patterns used

| Concept | Where | Why |
|---|---|---|
| One shared workflow, actor as parameter | `AiSourceAdminService` | Admin and school pages cannot drift apart; the actor decides the tenant. |
| Single tenant boundary query | `ManagedSources` | Isolation is one query, not a check scattered over methods. |
| Defence in depth | `[FromRoute]`, `EnterAsync`, `ManagedSources`, `AccessPolicy.CanManage`, DB constraints | A mistake in one layer does not open the door. |
| Untrusted input | `PromptBuilder.NeutralizeSourceMarkup` | A document cannot close its `<source>` block and speak as the system. |
| Fail closed | no kind = staff-only; several schools = no school; flag off = 404 | Doubt gives less access. |

## Limitations

* Teachers and students have no page; school material reaches them only through future AI features (retrieval is verified).
* No OCR: scanned PDFs fail clearly. A hostile PDF is still parsed in-process (size/time/queue limits bound it).
* Engine messages in job results (for example "No embedding model configured…") are English only.
* Classification cannot be edited after creation (decision 3). Quotas are still not enforced (Step 5.2.8).
* Prompt tag neutralization is one hardening step, not complete protection against prompt injection. The real protection is that
  authorization and retrieval boundaries are enforced in code and the database, whatever the model does.

## Future improvements (not requirements now)

Explicit source audience configuration; a validated active-school context for multi-school managers; localization of engine
processing messages; stronger document-processing isolation before production deployment.

---

# Step 5.2.5 — Floating AI chatbot

Status: **one shared widget in all four workspaces, behind two switches and the closed quota.** A Messenger-style launcher in
the bottom corner (bottom-left in Arabic) opens a compact chat panel in the Student, Teacher, School Admin and ORBIT Admin
workspaces. It is mounted once by the shared layout (`_OrbitLayout` -> view component `AiChatbot`). It renders nothing - no button,
no script - unless the master switch (`Orbit:Ai:Enabled`) AND the admin's **Chatbot** feature switch are on. Even then, every
message goes through the existing `IAiQuotaPolicy`, which is still `ClosedAiQuotaPolicy`: ordinary users get "not available for
your account yet" until the quota step (5.2.8). Nothing here enables AI for ordinary users.

## What was built

| Part | File |
|---|---|
| Widget markup, styles, behaviour | `Views/Shared/Components/AiChatbot/Default.cshtml`, `wwwroot/shared/ai-chatbot.css`, `ai-chatbot.js`, `ViewComponents/AiChatbotViewComponent.cs` |
| JSON endpoints (thin) | `Controllers/AiChatController.cs` (`/ai/chat/messages`, `/ai/chat/conversations/{id}`, `.../delete`) |
| Conversation logic | `Ai/Chat/AiChatService.cs` (quota, engine call, citations, usage row) |
| Bounded in-memory conversations | `Ai/Chat/ChatConversationStore.cs` (+ `ChatCapacity`, `ChatOptions`) |
| Verified page suggestions | `Ai/Chat/ChatNavigator.cs` (only entries of the person's own sidebar, `WorkspaceNavigation`) |
| Engine additions | `EducationalTask.Chat`, `AiRequest.History / GlobalOnly / SingleEdition`, `RetrievalFilter.GlobalOnly` |
| Verification-only stand-ins | `Ai/VerificationAiSetup.cs` (allow-all quota + scripted model; only in the isolated `AreaMigrationTest` environment) |
| Texts | `Resources/ChatResource.resx` (Arabic) and `.en.resx` |

No database change and no migration. The chat reuses the shared engine, retrieval, `AccessPolicy`, principal resolver, quota
policy and usage log; there is no second engine.

## Request flow

```
Browser widget (fetch, JSON, anti-forgery header, X-Requested-With)
  -> AiChatController  [Authorize, AutoValidateAntiforgeryToken, per-person rate limit, 16 KB body limit]
       EnterAsync: AiFeatureService (master + Chatbot switch, else 404) -> IAiPrincipalResolver (role + school from the server's
                   records; several roles or schools => Anonymous => 403). The browser sends only {conversationId, message}.
  -> AiChatService
       bounds (1-1000 chars) -> conversation owned by this person (else a new one) -> one message at a time per conversation
       -> server capacity slot -> IAiQuotaPolicy (closed => QuotaClosed, the model is never reached)
       -> RagService (Task=Chat): retrieve with AccessPolicy BEFORE ranking, GlobalOnly for the ORBIT admin, one edition per answer,
          bounded history -> model (local provider) -> citations validated against retrieval metadata
       -> ChatNavigator adds links to real pages of the person's sidebar -> usage row (no text) -> turn stored in memory
  <- JSON {conversationId, status, text, citations, links}; the widget draws it with textContent only
```

## Conversation retention (approved for the MVP)

* Conversations live **only in server memory** - nothing is written to the database or to disk, and the usage log still has no
  column for prompts or answers.
* A conversation belongs to the person (user, **role and school**) it was started with; anybody else, or the same account after a
  role/school change, gets "not found" (the widget then simply starts a new conversation).
* Forgotten after **30 idle minutes**, **4 hours at most**, on **New conversation**, and on application restart.
  At most **3 conversations per person**, **24 messages** per conversation, and only the last **6 messages** (answered pairs
  only) go to the model with a new question.
* The browser keeps only the open/minimized state and an opaque conversation id in `sessionStorage` - never the messages. After a
  page change the widget fetches the transcript from the server; signing in as someone else in the same tab shows nothing of the
  previous person.
* Limitation: memory is per web server. Running several servers needs a shared store (future step).

## Role behaviour

* **Student** - sources visible to students of their school + global curriculum; never TeacherOnly guides/answer keys or
  staff-only school documents; the prompt tells the model not to give final answers to exam/graded questions.
* **Teacher** - plus TeacherOnly material and their school's staff documents. **School admin** - their school's policies and
  instructions + global. **ORBIT admin** - **global sources only** (the chat never shows a school's private material, even though
  platform admins may read it elsewhere).
* The chat is **read-only**: no tool calls, no actions. Page suggestions are links to existing sidebar entries; the destination
  page still checks permissions itself.
* Platform-administration guidance needs content: the ORBIT admin chat can only quote what an admin uploaded as global knowledge,
  and can point to admin pages. No guidance text is built in.

## Security controls

Identity/role/school from the server; anti-forgery; per-person rate limit (limiter runs after authentication, 20/min default);
bounded input and body (clean 413); per-conversation busy lock (409 on duplicates); server-wide capacity; request cancellation
reaches the model; model output and sources are untrusted data (neutralized `<source>` tags, rendered with `textContent` only,
links limited to same-site paths); provider messages are never shown to people; authorization and retrieval limits do not depend
on model behaviour. The verification stand-ins refuse to start outside the isolated test environment.

## Remaining limitations / future

* Quota is closed until 5.2.8 - the widget is visible only when an admin switches the feature on, and then says "not available yet".
* Edition boundary is "one edition per answer" (the best match). Choosing an edition from the student's grade or an
  "active edition" needs a product decision.
* In-memory conversations (see above); no conversation export; no streaming (the whole answer arrives at once).
* Quality of answers with the real model (gemma3) was not re-benchmarked (out of scope); end-to-end checks use a scripted model.

Screenshots of the widget (real browser, isolated catalog) are in `docs/screenshots/phase525/`: student (EN dark, desktop),
student (AR light, phone), teacher (EN light), school admin (AR dark) and ORBIT admin (EN dark).

## Step 5.2.5 integration notes (approved retention policy and future requirements)

The retention policy above was approved unchanged. All limits are enforced on the server in `ChatConversationStore` /
`AiChatService` (the browser cannot change them) and are configurable only through `Orbit:Ai:Chat` (validated at start-up).
Cleanup: every start or lookup of any conversation first removes ALL expired conversations (idle > 30 min or older than 4 h), and a
person's surplus conversations are dropped when they start a fourth, so memory is bounded by (people active within 4 hours) x 3
conversations x 24 messages. There is no background timer: if nobody uses the chat at all, expired entries stay until the next chat
request or restart (a checked, deliberate simplicity trade-off; entries are small and capped).
The shared rate limiter now runs after authentication (a limit per signed-in person; checked: one person's flood does not limit
another); oversized request bodies on the chat endpoint answer 413 before MVC reads them.

**Future requirements (not part of Phase 5.2.5):**
* Student AI Learning will have its own persistent learning history and progress tracking, separate from this temporary chat store.
* Student curriculum retrieval must use an explicitly selected or server-validated curriculum edition, not the current
  "best-ranked edition" rule used by the chat.
* Real-model educational quality and performance must be verified during Phase 5.2.9 (the chat was verified with a scripted model).
* Multi-server deployments need a shared conversation store (the in-memory store is correct for one server only).

---

## Phase 5.2.6 integration record

Integrated into orbit-mvp-integration by fast-forward (see PROGRESS.md). Final checks on the committed state: Release build clean,
544/544 AI integration checks (45 migrations), localization contract OK, and tests/student-ai-limits-phase526.cjs against the isolated
host. Rate limiting: the "ai-chat" per-person limit is attached only to the model-calling learning actions (explain, follow-up,
practice, simpler, complete); reading pages, starting a session, saving practice answers and the experiment step are not counted.
Authorization (Student role), anti-forgery, input size limits, the feature switches and the closed quota policy are unchanged.
## Phase 5.2.7 Teacher AI Studio (implementation branch)

The teacher Studio offers two related workflows at `/teacher/ai-studio`: Create Lesson (seven editable sections) and Prepare Lesson (ten editable preparation fields). The former can create a preparation draft, and the latter can populate an existing manual Lesson Planner draft. The old Channel Studio remains a separate route and feature. The teacher sidebar entry is conditional on the Teacher Studio feature switch.

The controller requires an authenticated active teacher, anti-forgery for writes, model-call rate limiting, and the existing feature and quota gates. The service resolves the teacher and school context server-side, uses the selected curriculum edition and authorized source versions, and rechecks source visibility on later draft reads. It refuses generation without verified citations. Drafts live in `ai.TeacherStudioDrafts`, with owner and school IDs, edition and curriculum node IDs, editable section and citation JSON, and an optimistic concurrency token. Only the owner in the same school context can read or change a draft. The migration is additive and refuses to drop nonempty drafts on rollback.

Each generation or section regeneration uses the shared RAG pipeline and records usage. The scripted model and permissive quota are allowed only in the isolated `AreaMigrationTest` environment. General users remain blocked by the production quota until Phase 5.2.8. `DocumentFormat.OpenXml` creates real DOCX and PPTX files from the latest saved edits. PowerPoint includes a structured outline table, source citations and paginated section slides. PDF is an explicit print-ready HTML page for the browser's Save as PDF. Original curriculum and source authorization rules remain unchanged.

Verification: 572/572 AI integration checks, 75/75 offline AI tests, localization contract, Release build, and 23/23 browser checks with school and independent teacher accounts. The browser verified editable drafts, regeneration, resume, exports, preparation handoff, My Resources, RTL/dark/mobile, curriculum modal, and cross-school denial. See `docs/screenshots/phase527/` for real-page screenshots. The isolated catalog is `ORBIT_Phase527_TeacherAi_20261205` on a matching named LocalDB instance; no development catalog is permitted by the guard.

Limits: real-model educational accuracy and Arabic quality await Phase 5.2.9; the PDF is produced by browser printing; presentation images are omitted because the authorized source pipeline does not yet expose approved image assets. Manual Lesson Planner reflection remains the teacher's own entry. The production quota remains closed.

### Phase 5.2.7 local integration record

The approved Teacher AI Studio implementation was fast-forwarded from `phase5.2.7-teacher-ai-studio` at `b7f1f12` onto the canonical `orbit-mvp-integration` branch after focused review. Its request path is: teacher sidebar → `TeacherAiStudioController` (identity, feature gate, anti-forgery and rate limiting) → `TeacherStudioService` (curriculum edition, quota, RAG, source visibility, owner/school checks) → `ai.TeacherStudioDrafts`. Saved edits feed DOCX and PPTX exports; a print-ready page supports browser Save as PDF. Prepare Lesson can copy into the existing manual Lesson Planner, and My Resources lists owned drafts.

Final integration gate: clean Release solution build; 572/572 AI integration checks; 75/75 offline tests; localization contract passed. The migration suite applied 46 migrations to its exact isolated catalog, matched the EF snapshot, and verified the new draft table without changing previous tables. The source's 23/23 browser checks and screenshots remain under `docs/screenshots/phase527/`. Fixture logins in the separate UI catalog were locked out after verification. The external credential file could not be removed because automatic execution approval blocked deletion; its location and manual cleanup requirement are recorded in `PROGRESS.md`.

Production quota remains closed until Phase 5.2.8. PDF uses the browser print workflow. Educational presentation images await an authorized image pipeline, and real-model educational quality and performance remain Phase 5.2.9 work.
