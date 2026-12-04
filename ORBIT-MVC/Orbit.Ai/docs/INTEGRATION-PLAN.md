# ORBIT AI — Integration Plan

Preconditions: Phase 4 is merged into `orbit-mvp-integration`, and the content owner has confirmed the authorisation status of every source that will be served. Until then this branch stays isolated; **nothing below has been started**.

## 0. Ground rules for integration

1. One additive EF Core migration, created *after* Phase 4's last migration, on top of the then-current model snapshot — never in parallel with Phase 4's chain.
2. AI features ship behind a configuration flag (`Orbit:Ai:Enabled`, default `false`) and a per-role navigation check; the production navigation shows nothing until the flag is on and the user's plan/role allows it.
3. No change to shared layouts. New pages use the existing `_OrbitWorkspaceLayout`, the modal-first UI system (`orbit-ui.js`) and the localization resource pairs (both `.resx` blocks).
4. The AI project is referenced by `Orbit.Web` as a project reference (or packaged), keeping the Ollama HTTP client and PDF library out of controllers.

## 1. Work packages (in order)

| # | Package | Output | Depends on |
|---|---|---|---|
| 1 | **Host wiring** | `services.AddOrbitAi(configuration, …)` in `Program.cs`; `OllamaProvider` typed `HttpClient`; `/health` check for AI (reachable, models present) surfaced on the existing Admin Health page. | Phase 4 merged |
| 2 | **Identity mapping** | `AiPrincipalFactory : IAiPrincipalFactory` reading the existing role/school claims (Student, Teacher, SchoolAdmin, PlatformAdmin) — the only code that knows ORBIT claim names. | 1 |
| 3 | **SQL Server store** | `SqlServerKnowledgeStore : IKnowledgeStore` in schema `ai` (`Source`, `SourceVersion`, `Chunk`, `UsageLog`, `AiSetting`) + one migration; run the store conformance tests (`StoreAndPermissionTests`) against it; dual-write/import from the pilot SQLite file for the Grade 9 Physics source. | 1, migration window |
| 4 | **Usage, quota, audit** | `IAiUsageLog` (user id, school id, task, status, model, latency, source count — no prompt/answer text) and `IAiQuotaPolicy` mapped to the Free/Pro plan limits; concurrency limit per host. | 2, 3, subscriptions as merged in Phase 4 |
| 5 | **Admin AI Management** | `IAiAdministrationService` + pages under the Admin area: source list (title, scope, authorisation status, versions, chunk counts), upload & new version, retire, model/health panel, usage summary. Source authorisation status is editable only by platform admins and requires a licence note. | 3, 4 |
| 6 | **Student AI Learning** | `IStudentAiLearningService` + `/student-dashboard/ai` (ask, explain, hint, practice, summary) with citations rendered as source chips (title · page), "not found in your books" state, error states per `AnswerStatus`. Hints and practice never show the answer key before the student tries (UX rule; backend task already enforces "no final answer" for hints). | 2, 4 |
| 7 | **Teacher AI Lesson Studio** | `ITeacherLessonStudioService` + teacher page producing a lesson-plan/practice-set draft with sources; "Save to Lesson Planner" copies the draft into the existing **manual** Lesson Planner (which stays distinct and fully functional); teacher edits before saving. Teacher-private uploads (`TeacherPrivate` scope). | 2, 4 |
| 8 | **School AI Assistant** | `ISchoolAiAssistantService` restricted to `School`-scope material uploaded by that school's admin. | 3, 5 |
| 9 | **Hardening** | Prompt-injection and cross-school isolation tests against the integrated app (see §3); load test with the real concurrency limit; release checklist. | 6–8 |

Each package is a separate, reviewable branch from the integration commit; packages 6–8 can run in parallel after 4.

## 2. Contract mapping

| Surface | Contract (already in `Orbit.Ai.Contracts`) | Task enum used | Notes |
|---|---|---|---|
| Student AI Learning | `IStudentAiLearningService` | `AnswerQuestion`, `Explain`, `Hint`, `PracticeQuestions`, `Summarize` | Never `TeacherLessonPlan`; `TeacherOnly` sources invisible. |
| Teacher AI Lesson Studio | `ITeacherLessonStudioService` | `TeacherLessonPlan`, `PracticeQuestions` | Can read `TeacherOnly` guides; private uploads. |
| School AI Assistant | `ISchoolAiAssistantService` | `AnswerQuestion` | `School` scope only; school id from the principal, never from the request body. |
| Admin AI Management | `IAiAdministrationService` | — | Uses `IngestionService`, `IKnowledgeStore`, `CheckHealthAsync`. |

Request-shaping rule for every controller: **take the school id, user id and role from the authenticated identity** (via `IAiPrincipalFactory`), never from form fields or query strings.

## 3. Release gates (all must pass on the integrated build)

1. Offline suite (`Orbit.Ai.Tests`) green; store conformance suite green against SQL Server.
2. Cross-school isolation: student/teacher of school B cannot retrieve, cite or see in a prompt any chunk owned by school A (automated, with two seeded schools).
3. Student cannot reach teacher-only sources or the lesson-plan task via any route (including direct POST).
4. Citation accuracy: on the labelled question set (≥ 50 questions per ingested subject) cited pages overlap the true page range for ≥ 90% of answered questions; unanswerable questions are declined ≥ 95% of the time. (Current pilot numbers: see BENCHMARKS.md.)
5. Failure drill: stop Ollama, remove the model, force a timeout, cancel — every page shows its localised state and no stack trace.
6. Accessibility/responsive checks of the new pages at 390 px and 1440 px (existing `tests/*.cjs` patterns), Arabic RTL and English.
7. Privacy: usage log contains no prompt/answer text; prompts contain no user identifiers (inspect via a test provider).
8. Content: every served source has `Authorization = Authorized` with a recorded licence note.

## 4. Capacity and operations

* CPU-only inference on the development laptop gives roughly one answer per 30–90 s with a 4B model. A production server needs a GPU (or a much smaller model) for classroom concurrency; the provider's `MaxConcurrentRequests` serialises requests and queue wait counts against the timeout, so users get a clear "try again" instead of a hang.
* Plan the model update procedure: pull model → run `bench models` and the labelled QA set → switch `Orbit:Ai:Ollama:ChatModel`. Re-embedding is required when the embedding model changes (the store records the embedding model per version; ingestion re-embeds when it differs).
* Back up the `ai` schema with the main database; keep original source PDFs in the school-logo-style private file storage, not in `wwwroot`.

## 5. Open decisions for the product owner

1. Who authorises curriculum PDFs, and where is that approval recorded? (The pilot textbook is loaded **unverified**; the production gate rejects it until a licence note is set.)
2. Final chat model and server hardware (see BENCHMARKS.md recommendation and its limits).
3. Quotas per plan (Free/Pro) for student questions and teacher drafts.
4. Whether students may upload their own notes (currently not supported; `TeacherPrivate`/`School` are the only upload scopes).
5. Arabic OCR for scanned books (currently flagged, not processed).
