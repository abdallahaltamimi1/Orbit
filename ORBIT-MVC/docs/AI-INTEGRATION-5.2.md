# ORBIT AI integration — Phase 5.2.1 and 5.2.2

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
