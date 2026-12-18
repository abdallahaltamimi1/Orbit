# ORBIT AI Core — Phase 1 recovery, architecture review and integration plan (2026-12-18)

Branch `ai/core-integration` (worktree `C:\Projects\ORBIT-wt\ai-core-integration`) from the verified baseline `1ca3b8c`.
The original worktree `C:\Projects\ORBIT-wt\educational-ai-phase1` (146 changed paths) and the backup
`C:\Projects\ORBIT-backups\preservation-20261218` were **not modified**. Nothing here touches `ORBIT_Development`, applies a
migration, changes the model or enables production AI. Status of this document: analysis + the verified ingestion-gating fix;
the historical Phase 1 changes are **not yet integrated** (awaiting approval).

## 1. Recovery inventory (Phase 1 = 17 edited tracked files + 9 new files; 128 more staged files are the old shared baseline)

Method: three-way comparison per file — B = baseline Phase 1 started from (its staged index), P = Phase 1 version, C = current `1ca3b8c`.
Baseline files: 90 of 128 are identical in current; the 38 that differ are later commercial/UI/Phase 2C work (not AI-core).

### New files (all absent from current)
| File | What it is | Class | Note |
|---|---|---|---|
| `Orbit.Ai/Rag/SourceSupport.cs` (211) | Arabic-aware lexical + bge-m3 window check that a statement is supported by a passage | **Valuable, missing** | self-contained; compiles on current engine |
| `Orbit.Ai/Rag/LessonClaimSupport.cs` (167) | claim-by-claim sentence checks (numbers/units/formulas strict; definitions need support) | **Valuable, missing** | cue list had Arabic false positives (Phase 1 report §4) — needs recalibration |
| `Orbit.Ai/Rag/LessonVerifier.cs` (237) | verifies a teacher document: evidence block + every sentence; inline format for Create | **Valuable, missing** | the core of Phase 1 |
| `Orbit.Ai/Rag/RagService.LessonClaims.cs` (79) | wires the verifier into the engine, returns `Evidence` | **Valuable, missing** | needs `RagModels.Evidence` |
| `Orbit.Ai/tests/.../LessonClaimSupportTests.cs` (282) | 23 unit tests | **Valuable, missing** | one test uses `PromptBuilder.ArabicTeacherTask` (coupling, see §3) |
| `Orbit.Web/Ai/TeacherStudio/LessonCitations.cs` (129) | stable `[S#]` markers, strips them for Word/PPTX export | **Valuable, missing** | needs `TeacherStudioSource.Marker` |
| `Orbit.Web/Ai/TeacherStudio/PreparationQuality.cs` (55) | deterministic checks (2–3 outcomes, language, support/extension step, learner/teacher pairing) | **Requires adaptation** | overlaps Phase 2C `PreparationContentLanguage` (language part) |
| `Orbit.Web/Ai/TeacherStudio/PreparationLayout.cs` (253) | word budgets per field measured from the template's geometry so a plan fits one page | **Requires adaptation** | written for Codex's single template; main now has ar+en templates and renderer-based pagination (Phase 2D) — complementary (prevent vs detect) |
| `docs/LESSON-PREPARATION-FIELD-CONTRACT.md` (75) | the 10 AI field identifiers and budgets | **Valuable, mostly already true** | main already has the same ten identifiers (`PrepareAiKeys`) |

### Edited files
| File | Phase 1 change | Class |
|---|---|---|
| `Rag/RagService.cs`, `Rag/RagModels.cs`, `RetrievalAndRagTests.cs` | 3 small blocks + `Evidence` + a test | **Clean apply** (current unchanged since baseline) |
| `TeacherStudioModels.cs` | `Marker` + `Evidence` on sources | Clean apply |
| `TeacherStudioExport.cs`, `TeacherStudioDeckAdapter.cs` | strip `[S#]` markers on export | Clean apply |
| `VerificationAiSetup.cs` (53) | scripted teacher model for the new contract | Clean apply (re-check for Arabic replies, §4) |
| `TeacherStudioChecks.cs`, `CurriculumExtractionChecks.cs`, `LessonTemplateChecks/Program.cs` | tests for the above | Clean apply |
| `TestWorld.cs` | points checks at `ORBIT_EduAiPhase1_20261216` | **Superseded / environment-specific — do not take** (this branch uses its own catalog) |
| `PromptBuilder.cs` | structure-agnostic `TeacherLessonPlan` task string; contract lives in the request | **Conflicting** |
| `TeacherLessonOptions.cs` | `PrepareContract(minutes, language)` | **Conflicting** |
| `TeacherStudioParser.cs` | keyed-field parsing (`Outcomes: …`), merge of duplicates, Arabic-Indic numbers | **Conflicting** (6 hunks) |
| `TeacherStudioService.cs` | evidence stored with the draft; `PrepareRetryReminder(language)`; teacher-owned keys not regenerable; charge after save; `ResolveIdentityAsync` | **Conflicting** (5 hunks); *charge-after-verified-result is already in main* |
| `LessonPreparationTemplate.cs` | identity fields (teacher/school/year) + layout hooks | **Conflicting** (3 hunks) |
| `TeacherAiStudioController.cs` | export fills teacher/school/year names from the resolved identity | **Conflicting** — a real **functional gap in main**: exported plans do not carry those names |

## 2. Conflict analysis (why the six files conflict and how to resolve each)
Two designs for the Prepare Lesson contract grew in parallel from the same baseline: **main** kept numbered headings and added Phase 2C
(localized ar/en templates, `PreparationContentLanguage` guards, renderer pagination); **Phase 1** moved to keyed fields with verified
evidence. The identifiers are identical, so the templates need no change.
| File | Main changed (lines) | Phase 1 changed | Resolution |
|---|---|---|---|
| `TeacherStudioParser.cs` | 17 | 202 | take Phase 1 keyed parser; re-apply main's 17 lines; keep legacy-shape loading |
| `TeacherLessonOptions.cs` | 8 | 130 | take `PrepareContract`; keep Create's numbered wording |
| `PromptBuilder.cs` | 2 | 43 | make the `TeacherLessonPlan` task text depend on workflow: Prepare = structure-agnostic (Phase 1), Create = current numbered CREATE text; add a Create regression test. Engine dry-run with Phase 1's version: **168/168 pass** (145 current + 23 new) |
| `TeacherStudioService.cs` | 31 | 143 | keep main's `wrongLanguage` callback + `CheckField` (Phase 2C) and `AppendDefaultDurations`; add Phase 1 evidence, `PrepareRetryReminder(language)`, identity |
| `LessonPreparationTemplate.cs` | 131 | 107 | keep main's directional isolates / `ArabicNotationRuns`; add identity controls via the localized `Fill` path; wire layout budgets |
| `TeacherAiStudioController.cs` | 47 | 7 | **do not merge text**: keep main's localized export + pagination; add identity to the `Values` dictionary |

## 3. Exact integration plan (not started; each step builds, is tested and is a separate local commit on `ai/core-integration`)
0. **Done & verified here:** ingestion-worker gating fix (§6).
1. **Engine layer** (no conflicts except `PromptBuilder`): add `SourceSupport`, `LessonClaimSupport`, `LessonVerifier`, `RagService.LessonClaims`, the three clean edits and 23 tests; adapt `PromptBuilder` per §2. Gate: engine tests ≥ 168 + a Create-prompt regression.
2. **Models & export:** `TeacherStudioSource.Marker/Evidence`, `LessonCitations`, marker-free Word/PPTX export (clean files).
3. **Prepare contract:** keyed parser, `PrepareContract`, service changes, `PreparationQuality` (coexisting with Phase 2C language guards), identity filling in export.
4. **Layout budgets:** adapt `PreparationLayout` to both localized templates; keep renderer pagination as the final check.
5. **Tests:** Phase 1 checks (Teacher Studio, templates, scripted model must answer Arabic for Arabic requests — also fixes the pre-existing failing check in §7). Do **not** take the `TestWorld` change.
6. **Then** (separate approval): Arabic grounding calibration and the model strategy (§5).
Rollback of any step: `git revert` of its commit on the branch; the original worktree and backup remain the source of truth.

## 4. Existing AI architecture (verified by reading the code; see also `Orbit.Ai/docs/ARCHITECTURE.md`)
**Engine `Orbit.Ai`** (~5.5k lines, independent of MVC/EF): `IChatModelProvider` / `IEmbeddingProvider` (one implementation: Ollama, `IsLocal`
hard-coded true; static per-base-URL concurrency gate); `IKnowledgeStore` (SQLite in the engine, SQL Server in the web app); extraction
(PdfPig with column/table/region detection, Arabic visual→logical fix, optional Tesseract OCR with approval tokens); chunker (900 chars,
150 overlap, tables kept whole, page ranges, heading detection, region metadata); hybrid retrieval (BM25 with Arabic stemming + cosine,
0.45/0.55, sufficiency gates, whole-store in-memory scan); `AccessPolicy` (scope/audience/school) applied before ranking; `RagService`
(translate-for-retrieval → retrieve → **deterministic solvers** for physics questions → private-data guard → `PromptBuilder` →
model → citation validation → `ClaimSupport` → grounding score; citations mapped from retrieval metadata, never from model text).
`EducationalTask`: AnswerQuestion, Explain, PracticeQuestions, Hint, Summarize, TeacherLessonPlan, Chat.
**Web `Orbit.Web/Ai`:** master gate `AiFeatureGate` (`Orbit:Ai:Enabled`, default false) + per-feature DB switches (`ai.FeatureSwitches`:
Chatbot, StudentLearning, TeacherLessonStudio, SchoolWorkspace; disabled pages 404); `AiPrincipalResolver` (identity only from the
authenticated user); quota chain `ClosedAiQuotaPolicy` → `DevelopmentAiAccess` → opt-in `CreditAwareAiQuotaPolicy`; charge only after a
verified result (`IAiUsageConfirmation`); usage log without prompts/answers; chat (in-memory conversations, navigation suggestions limited
to the user's own sidebar); Student AI Learning (sessions in `ai.LearningSessions`, `PracticeKeyVerifier`); Teacher Studio (Create/Prepare,
parser, drafts, Word/PPTX export, localized templates, pagination); curriculum + textbook admin + extraction of units/lessons from a book's
table of contents; admin AI management; **one** AI background worker (ingestion).
**Reusable for what comes next:** principal/permission stack, quota + credit + usage-log chain, feature-gate pattern, chat service and
navigator, `RagService`/`AccessPolicy`, curriculum service, the ingestion queue as a template for async jobs.
**Actual gaps (substantiated):** no tool/function-calling and no structured (JSON) output in `ChatRequest`; chat has no access to live ORBIT data;
single provider and no per-task routing (adding a hosted provider needs DI changes; the private-data guard covers chat but **not embeddings**);
context management is character truncation (5,500 chars; no token budgeting, no unit/lesson-level processing, though curriculum nodes exist);
no streaming through `RagService`; generation is synchronous inside the web request; async jobs exist only for ingestion; admin `QuotaRules`
are CRUD-only (not enforced); credits cover four tasks; no media providers; retrieval is a full in-memory scan.

## 5. Hardware and current model (measured/recorded, not changed)
| Item | Value |
|---|---|
| CPU / RAM | Intel i7-1165G7, 4 cores / 8 threads; **15.7 GB RAM, only 0.4 GB free when inspected (2026-12-18)** |
| GPU | NVIDIA MX330, **2 GB VRAM** (685 MB in use); Intel Iris Xe (shared). Ollama 0.40.23 |
| Installed models | `gemma3:4b` (3.4 GB) — current chat model; `bge-m3` (1.2 GB) — current embeddings; `embeddinggemma`, `qwen2.5:0.5b`, **`gemma4:12b` (8.0 GB, never evaluated)** |
| Configuration (Development) | `ChatModel gemma3:4b`, `EmbeddingModel bge-m3`, `NumGpu 0` (CPU only), `ContextTokens 8192`, `MaxConcurrentRequests 1`, `Think false`; base config has AI **off** |
| Performance (recorded 2026-12-16, same hardware) | prompt evaluation of ~2,500 tokens ≈ 55–60 s; generation ≈ 7–8 tokens/s; one lesson call 114–140 s; a generation with one retry 184–299 s; bge-m3 on the MX330 crashes unless `num_gpu = 0` |
| Known Arabic failures (Phase 1 evaluation) | 0 of 12 generations accepted: 6 model output failures (mis-cited or altered evidence), 3 contract failures, 1 retrieval chunk-boundary case, 1 validator false rejection, 1 borderline educational-quality. English single-page plan accepted once (137 s). Arabic language/structure **fixed** (6/6 in Arabic); evidence reliability is the blocker. Contradiction detection catches only 1 of 4 word-preserving contradictions on this textbook's extracted text |
| Assessment | The verifier is conservative and correct; the model is the bottleneck. `gemma4:12b` cannot be judged yet: it needs ~8 GB for weights on a machine that currently has 0.4 GB free (with the desktop in use), and on CPU would be roughly 3× slower than 4B (**estimate, unmeasured**) — not interactive. A GPU with ≥ 8 GB VRAM or a hosted/stronger model is the real lever. Until then: keep gemma3:4b + verifier and shrink the work per call (unit/lesson-level retrieval, per-field generation, background jobs). |
No model was downloaded or replaced.

## 6. Ingestion-worker gating fix (implemented and verified in this branch)
**Problem (confirmed):** `AiIngestionWorker`/`AiIngestionRunner` ignored `Orbit:Ai:Enabled`; a job already `Queued` with its file was re-queued and
**ran** at startup (embedding-model call) even when AI was off. Only the curriculum-draft step checked the gate.
**Fix (`Ai/Admin/AiIngestion.cs`, no schema or architecture change):** the runner refuses to start any job while AI is off (job stays `Queued`,
upload kept); the worker still runs maintenance (stale `Running` → `Failed/Interrupted` and retryable, `FileMissing` handling, old-upload cleanup)
but does not re-queue or process anything and ends; a per-job re-check guards the loop. With AI on, behaviour is unchanged.
**Tests (`tests/AiIntegrationChecks/AdminChecks.cs`, isolated catalog `ORBIT_AiCoreIntegration_20261218`): 8 new checks pass** — AI off: zero chat/embedding
calls (a counting model that throws), waiting job stays `Queued` with its file, crash recovery and `FileMissing` maintenance still happen, the runner
itself refuses to start; AI back on: the same job completes (nothing lost). Full suite: fixed branch **731 passed / 3 failed**; untouched baseline `1ca3b8c`
**723 passed / 3 failed** — the same three (below). Engine unit tests unchanged at 145/145.

## 7. The three checks that already fail at `1ca3b8c` (not caused by this work)
1. "a teacher is pointed to the lesson planner" and 3. "the teacher sidebar keeps resources, channels, and announcements": **stale expectations** after the
   owner-approved navigation changes (Lessons entry, Educational Channels consolidation). Fix = update the checks.
2. "independent teacher prepares a standalone Arabic lesson with a manual strategy": **assumed harness limitation** (the scripted test model answers in English and
   Phase 2C's language guard correctly refuses an English answer to an Arabic request). To be confirmed when the scripted model is taught Arabic (plan step 5).

## 8. Future compatibility (design only — nothing implemented)
* **System-aware assistant:** add a server-side **tool registry** (`IAssistantTool`: name, description, required roles, `ExecuteAsync(principal, args)`), each tool a thin
  wrapper over an existing, already-authorized service method; results enter the prompt as delimited *data* (like sources), so prompt text can never act as an instruction;
  start with a deterministic intent router (extend `ChatNavigator`) so it works with gemma3:4b without native function-calling; add real tool-calling to `ChatRequest` when a
  provider supports it. Read-only by construction (no write tools). Principal always from `AiPrincipalResolver`; every call logged (tool name, status, no payloads).
* **Permission-aware, read-only application data:** tools reuse existing role/school checks (e.g. a student sees only their own timetable/assignments; school isolation as today);
  add a permission-matrix test per tool and prompt-injection tests on data fields.
* **Image / video providers:** new `IMediaGenerationProvider` (image, video) alongside the chat/embedding providers, selected by configuration per task (provider routing), local or cloud;
  results stored privately with provenance and licence flags; private school content never leaves for non-local providers (extend the existing guard to embeddings and media prompts).
* **Asynchronous media jobs:** a generic `AiJob` table + queue + gated worker following the (now correctly gated) ingestion pattern: states Queued/Running/Succeeded/Failed, retry window, progress,
  cancellation, per-user/school open-job limits. **Needs a migration — approval required.**
* **Credit accounting:** reuse `CreditAwareAiQuotaPolicy` + `ai.ServicePricing` rows for new service keys (e.g. `Assistant`, `Image`, `Video`); charge only after a successful, stored result;
  failures never charge; show the cost before execution. New keys are data, not code, except the task→key map.
* **Feature flags:** a new `AiFeature` value (e.g. `Assistant`) requires changing the `CK_FeatureSwitches_Feature` constraint → **migration**; until then the assistant can live under the existing `Chatbot` switch.

## 9. Proposed AI Core acceptance criteria
1. **Gating:** with `Orbit:Ai:Enabled=false` no model call anywhere (worker, runner, jobs, chat, studio) and every AI page 404; recovery/maintenance still works; with it on, queued jobs resume. *(met for ingestion; extend to a test per entry point)*
2. **Recovery integration:** all Phase 1 engine tests (168+) and web checks pass; no regression against the 731-pass baseline; the 3 stale checks fixed; Create Lesson behaviour unchanged.
3. **Grounding safety:** no unsupported number, unit or formula is ever saved (calibration set ≥ 100 statements, 0 false accepts for quantities); known contradiction-detection limits documented and shown to the teacher.
4. **English Prepare Lesson:** accepted on the first attempt on the real model for 3 reference lessons, fits one page, 15 credits charged once, refusals charged 0.
5. **Arabic Prepare Lesson:** ≥ 5 of 6 reference generations (3 lessons × 2 runs) accepted by the unchanged verifier, in Arabic, one page — with the current model if it can, otherwise the evaluated stronger/hosted option or per-field/per-lesson generation.
6. **Isolation:** school/role isolation unchanged; non-curriculum private data never sent to a non-local provider (chat **and** embeddings).
7. **Responsiveness:** generation does not block the teacher for minutes (background job with progress) or its worst case is explicitly accepted by the owner.
8. **Operability:** usage log (no prompts/answers), health view, model/provider swap by configuration only, documented rollback per integration step.

## 10. Shortest practical path to the ORBIT System Assistant
1. Approve and run the integration steps 1–3 above (trustworthy grounded generation; recovers all Phase 1 value).
2. **Assistant core without new infrastructure:** tool registry + deterministic intent router + data-as-context prompt, under the existing `Chatbot` feature switch and credit key `Chat` (no migration).
3. **First read-only tools** (each an existing service call): my schedule today, my channels/classes, my assignments and deadlines, my plan/credits/storage, "where do I find …" (navigation).
4. Permission-matrix + prompt-injection + audit tests; owner review of answers on real accounts (read-only).
5. Only then: provider routing (stronger/hosted model for assistant reasoning), a dedicated `Assistant` feature flag and service key (migration), and the media-job framework.
