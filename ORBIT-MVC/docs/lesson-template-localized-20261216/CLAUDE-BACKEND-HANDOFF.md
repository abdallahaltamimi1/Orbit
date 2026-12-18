# Backend handoff — localized lesson preparation templates

> **2026-12-16 isolated integration update:** The generalized mixed-script correction and Windows export/rendering replay are complete. See [BACKEND-ISOLATED-INTEGRATION-REPORT.md](BACKEND-ISOLATED-INTEGRATION-REPORT.md) and [ISOLATED-BACKEND-VALIDATION-MATRIX.csv](ISOLATED-BACKEND-VALIDATION-MATRIX.csv). The historical findings below describe the state before that correction. Production integration remains blocked by unverified Linux parity and the missing renderer-backed overflow contract. `FillLocalized(values, language)` is available in the shared exporter but is not called by the production controller. The installed template and original Ministry reference remain unchanged.

> **Phase 2C superseding status:** Linux/WSL work is suspended until the production environment is known. The current candidates have zero OpenXML validator errors, matching the original. All 40 final DOCX fixtures were reconverted in Microsoft Word and Windows LibreOffice with matching page counts; see [PHASE2C-RECHECK-MATRIX.csv](PHASE2C-RECHECK-MATRIX.csv). The shared exporter retains `FillLocalized(values, language)` with an exact 23-control contract and no language fallback. The inactive `LessonPreparationPagination.VerifyAsync(byte[], CancellationToken)` returns `PreparationPaginationResult(State, Pages, Detail)` with states `Ready`, `Overflow`, `VerificationUnavailable`, `InvalidContent`, and `ExportFailure`. Configure `Orbit:TeacherStudio:PreparationTemplate:Renderer:SofficePath` and `:PdfInfoPath` only in an approved environment. It validates the input DOCX, renders with an isolated profile, verifies PDF signature/A4 landscape/page count, and deletes temporary files. The controller is **not** wired to these methods. No draft, credit, AI, or production template behavior has changed. Production route wiring and overflow UX require final approval and their own integration verification.

**Integration status: blocked by final validation FAIL.** These paths are candidate assets only. Do not copy them into `Orbit.Web/App_Data` or configure production export yet.

## Candidate files

- Arabic: `docs/lesson-template-localized-20261216/lesson-preparation-ar.docx`
- English: `docs/lesson-template-localized-20261216/lesson-preparation-en.docx`
- Unchanged original Ministry reference and rollback: `docs/lesson-template-proposal-20261216/lesson-preparation-single-page.docx`
- Detailed evidence: `docs/lesson-template-localized-20261216/LOCALIZED-TEMPLATE-EVALUATION.md`
- 18-case matrix: `docs/lesson-template-localized-20261216/pagination-matrix.csv`
- Recovered frozen 16-case replay: `docs/lesson-template-localized-20261216/frozen-replay/pagination-matrix.csv`

## Existing backend contract to reuse

`TeacherAiDraft.Language` already persists `ar` or `en`; `TeacherStudioInput.Language` and `TeacherStudioService` already validate/persist it. No new migration is justified solely for template selection. The existing `TeacherAiStudioController.ExportTemplateAsync` calls one `LessonPreparationTemplate.Fill` engine and currently configures one path through `Orbit:TeacherStudio:PreparationTemplate:Path`. Keep that engine shared. Select a validated path from the **saved draft language**, not the current page language at export time. A newly created preparation may default from the current page/interface locale; an explicit teacher choice overrides that default. Changing the interface locale must not change an existing draft's saved language.

The two templates contain exactly the same 23 unique content-control tags:

`orbit.Subject`, `orbit.UnitTitle`, `orbit.Topic`, `orbit.PeriodCount`, `orbit.PriorKnowledge`, `orbit.GradeSection`, `orbit.Outcomes`, `orbit.AttendanceSummary`, `orbit.PeriodOrder`, `orbit.DeliveryDate`, `orbit.EngagementTeacher`, `orbit.EngagementLearner`, `orbit.EngagementDuration`, `orbit.ExplanationTeacher`, `orbit.ExplanationLearner`, `orbit.ExplanationDuration`, `orbit.ElaborationTeacher`, `orbit.ElaborationLearner`, `orbit.ElaborationDuration`, `orbit.ClosingTeacher`, `orbit.ClosingLearner`, `orbit.ClosingDuration`, `orbit.Reflection`.

`orbit.Reflection` remains optional and teacher-owned. Do not generate or translate it automatically. Preserve teacher-entered content and legitimate names, equations, SI units, and scientific terms. Keep the existing authorization, grounding, educational validation, and credit policy unchanged.

## Content fit and overflow

The upper `PriorKnowledge` field drives most vertical expansion. `GradeSection`, `Outcomes`, four teacher actions, four learner actions, and optional `Reflection` also contribute. Character counts are not reliable limits across Arabic/English fonts and mathematical notation. Use field-specific **soft line budgets** and a final actual renderer check; do not truncate or shrink typography. Suggested starting review targets, to be calibrated from measured PDF line boxes: `GradeSection` one line, `PriorKnowledge` two to three lines, `Outcomes` three lines, each stage action two lines, `Reflection` one line. These are guidance for concise generation, not acceptance gates or data-loss rules.

For an overflow result, preserve the saved draft and return field identifiers only when a diagnostic rerender reliably attributes the growth. Offer a concise revision as a proposal, require explicit teacher approval, then rerun educational validation and pagination. Repeated export checks do not consume generation credits; actual AI revision follows the existing credit policy. Renderer failure must return verification unavailable, never a false one-page claim.

## Validation evidence and blockers

- Word 365 and Windows LibreOffice 26.8.3.1 matched page counts on 18 localized deterministic cases: 16 realistic one-page and two deliberate two-page overflows.
- The recovered 16 frozen documents were replayed with zero tagged field-value differences. Word and Windows LibreOffice matched 16/16 page counts; the long English case remains two pages.
- Two additional notation cases rendered one page each in both Windows renderers. English punctuation, fractions, decimals, negative values, parentheses, exponents, and SI units were readable. Arabic mixed Latin notation has a sentence-final punctuation wrap issue requiring a general directionality solution.
- Linux LibreOffice parity was not run because this machine has no WSL distribution, Docker, or Podman. A pinned Linux renderer and font package must pass before installing these candidates.

## Targeted correction requirement for the exporter

`orbit.PriorKnowledge` can contain Arabic text followed by Latin scientific notation. The current `LessonPreparationTemplate.Fill` writes the entire value as one RTL run under an RTL paragraph and RTL content control. When the Latin segment wraps, neutral terminal punctuation can move to the start of the next line. In an isolated DOCX, splitting the Latin span into a run with `w:rtl=0` and `w:lang=en-US` corrected Word but **not** LibreOffice; `w:dir ltr` and a control-level LTR setting also failed in LibreOffice. Setting the whole paragraph LTR disrupted Arabic order. Thus no template-only property change has passed both renderers.

Please design a generalized, model-independent mixed-script insertion approach in the **existing shared exporter**. It must identify Arabic and Latin/scientific spans without changing field text; retain numbers, signs, decimals, fractions, exponents, parentheses, operators, and SI units as an ordered expression; keep Arabic prose RTL; and assign direction at an appropriate semantic span boundary. Do not use question-specific rules, string reversal, arbitrary invisible marks, or manual line breaks. Test the precise focused fixture `sample-ar-bidi-math.docx` and broader teacher-entered mixed-language text in Word and LibreOffice. If both renderers cannot agree, return an explicit verification limitation rather than claiming a safe export. This is a handoff requirement only; no production backend source was edited here.

No backend source file was modified for this handoff.
