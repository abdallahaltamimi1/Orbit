# AI Core Integration — Step 1 (engine) — 2026-12-18

Branch `ai/core-integration`, on top of verified baseline `3942128`. Nothing merged into the main checkout (`1ca3b8c`), nothing pushed.
Models unchanged (gemma3:4b, bge-m3); no model downloaded, no external provider, gemma4:12b not evaluated.

## What was integrated

| Area | Files | How |
|---|---|---|
| Claim verifier | `Rag/LessonClaimSupport.cs`, `LessonVerifier.cs`, `SourceSupport.cs`, `RagService.LessonClaims.cs` | copied from Phase 1 (new files) |
| RagService / models | `Rag/RagService.cs`, `Rag/RagModels.cs` | Phase 1 edits (optional embeddings ctor param, lesson claim check, `Evidence` on `AiAnswer`) + **adapted**: `AiRequest.RequestOwnsStructure` (default false) |
| Prompt | `Rag/PromptBuilder.cs` | **adapted, not copied** (see below) |
| Citations | `Orbit.Web/Ai/TeacherStudio/LessonCitations.cs`, `TeacherStudioModels.cs` (`Marker`, `Evidence`) | copied; additive; not yet wired into export (next step) |
| Engine tests | `LessonClaimSupportTests.cs` (23 recovered), `RetrievalAndRagTests.cs` | copied; two Phase 1 prompt tests adapted to the opt-in flag |

## Create Lesson prompt behavior is preserved
Phase 1 changed the TeacherLessonPlan prompt (Arabic rules, keyed-field wording) for every teacher request. Main's Create Lesson (seven numbered
headings) lives only in that prompt, so it was **not** taken as is. `AiRequest.RequestOwnsStructure` (default false) switches the Phase 1 wording on
only for a caller whose request names the exact structure (the future keyed Prepare contract). `PromptRegressionTests` pins SHA-256 hashes of ten
prompts captured from the unmodified engine (Create Lesson en/ar, numbered Prepare en/ar, chat, answer, practice, explain): all still identical.
Behavior change to know about: the claim verifier now also checks Create Lesson answers (unsupported definitions, formulas and numbers are refused).

## Embedding privacy review (new rule)
Finding: three call sites sent source text to the embedding provider with no `IsLocal` check (ingestion of any source, retrieval query, and the new
verifier's passages); only chat was guarded. Today the only provider is local Ollama, so nothing leaked, but a hosted provider would have.
Rule (`Security/EmbeddingPrivacy.MayEmbed`): text of non-Curriculum sources goes only to a provider with `IsLocal`.
Applied in `IngestionService` (stored without vectors + warning), `HybridRetriever` (falls back to lexical) and `RagService.LessonClaims`
(verifier compares lexically). 6 tests in `EmbeddingPrivacyTests`.

## The three baseline failures (all resolved; none by weakening a check)
1. **Lesson-planner navigation** (`ChatChecks`): stale. Approved navigation has one Lessons entry (`/teacher/lesson-workspace`); expectation updated.
2. **Teacher sidebar** (`AdminSecurityChecks`): stale after the approved Educational Channels consolidation. Expectation now: `/teacher/channels` and
   `/school-announcements` present, the two older channel links absent; `/teacher/resources` is reached from Lessons (documented in `WorkspaceNavigation`).
3. **Arabic Prepare**: cause confirmed from the returned status: `WrongLanguage`. The scripted model answered an Arabic request in English and the
   Phase 2C language guard correctly refused it. The guard is untouched; `VerificationAiSetup` now answers an Arabic preparation in Arabic.

Two further fixture problems surfaced once the Phase 1 verifier ran, both real:
- The scripted model cited a source for its own teaching sentence (`... [S1]`). The verifier rejected it (`NoRelevantSources`). Fixture now cites only
  real source sentences; its teaching sentence carries no marker (Phase 1's approach).
- **Product fix** in `LessonClaimSupport`: the numbered heading "10)" of main's ten-section Prepare contract was refused as an "invented number".
  A section ordinal at the start of a line is now ignored; every other number is still checked (test `A_numbered_section_heading_is_not_an_invented_number...`).

## Not integrated (conflicts left for later steps)
`TeacherStudioParser.cs`, `TeacherLessonOptions.cs`, `TeacherStudioService.cs`, `LessonPreparationTemplate.cs`, `TeacherAiStudioController.cs`,
`PreparationQuality.cs`, `PreparationLayout.cs`, identity-name filling for exported Word, Phase 1's `TestWorld` change, export / deck-adapter wiring of
`LessonCitations.ForExport`. The keyed Prepare contract vs main's numbered contract is the decision for the next step.

## Results
Engine tests 177/177 (145 existing + 23 recovered + 9 new). `AiIntegrationChecks` 735 passed / 0 failed (baseline 723/3; `3942128` 731/3).
`LessonCitationChecks` 6/6 (new project). Release build 0 warnings, 0 errors. Original worktree 596f7d6 still 146 dirty paths; backup checksums
102/102 OK; main checkout 1ca3b8c clean; Development database: 57 migrations, all 106 non-commercial table counts identical to before.
One run showed a transient SQL execution timeout in an unrelated section (low memory); the clean rerun passed. Logs: `C:\Projects\ORBIT-Verification\ai-core-recovery-20261218\logs\`.
