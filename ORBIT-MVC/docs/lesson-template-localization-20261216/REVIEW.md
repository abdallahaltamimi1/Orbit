# Phase 2C: localized lesson-preparation export (Arabic / English) — integration report

**Status: implemented and verified locally, awaiting the owner's review.** Nothing is committed, merged, pushed or deployed.

The owner approved the candidates and the integration on 2026-12-16, with conditions. This report covers:
- what was implemented against those conditions;
- the measured results;
- the changed files;
- the outstanding risks;
- the rollback procedure.

The original candidate review (design rationale, A/B/C/D notation comparison) is kept in §9.

## 1. Results at a glance

| Requirement | Result |
| --- | --- |
| Arabic and English templates: 23 field identifiers, approved layout, reflection field, signature row | Kept. Contract identical to the approved candidate (automated check). |
| Teacher reflection text regular weight, label bold | Done in both templates. Checked automatically and visible in `previews/*-reflection.png`. |
| English ORBIT adaptation disclaimer | Kept: footer and document properties. Also shown on the Prepare page under the English template. |
| English Ministry terminology flagged for final human review | Flagged (§6, risk R1). |
| Arabic notation: LTR runs + U+200E, only in Arabic DOCX export | Implemented in `ArabicNotationRuns`, called only from `LocalizedPreparationTemplates.Fill(…, "ar")`. |
| Saved drafts and teacher input never modified | Verified live: the saved draft has no U+200E (binary-collation search). |
| Normalization removes only export-injected marks | Verified: a U+200E typed by the teacher survives the round trip. |
| Deterministic and idempotent | Verified: same draft gives byte-identical files; re-applying the step gives byte-identical files. |
| Reuse the existing export engine | Yes. `LessonPreparationTemplate` was not edited by Phase 2C (see §5 for another agent's pending edit to it). |
| Template chosen by the persisted draft language; explicit choice beats interface language | Implemented and verified live (§3). |
| No fallback to the bilingual template or the other language | Verified by unit checks and live (English file missing → English blocked, Arabic works). |
| Wrong-language AI output rejected before saving or charging | Implemented inside `AskAsync`, before the credit confirmation. Verified live: refused, no draft, no credit transaction. |
| Authorization, grounding, credit rules preserved | Unchanged code paths. Only an additional refusal was added before the existing credit confirmation. |
| No database migration | None. `TeacherAiDraft.Language` already existed. |
| Functional checks | **51/51 pass.** The original suite was **40 checks, not 41**: my earlier count included the "ALL CHECKS PASSED" line. 11 checks were added. |
| 18 frozen fixtures + 2 overflow fixtures | 20/20 PASS in Word 365 **and** LibreOffice 26.8.3.1. Page counts match in 20/20. Both overflows detected (2 pages, signature on page 2). |
| Arabic notation and English punctuation | Correct in both renderers (`previews/ar-bidi-stress.png`, `ar-symbols.png`, `en-*.png`). |
| Linux rendering and font licensing | **Not testable on this machine** (no WSL distribution, Docker or Podman). Font dependencies and licensing are documented in §6, R2. **Production deployment remains blocked on this gate.** |
| Approved Ministry original and installed template byte-identical | Verified by automated check:<br>original `56BBC128…6B7EDE`<br>installed `lesson-preparation.docx` `8F5CB154…D4C7B8E` |

## 2. What was implemented

**Templates.** These were the approved candidates, with one change: the `orbit.Reflection` control's run properties lose bold, and in English its size matches the 12 pt label. The installed copies are in
`Orbit.Web/App_Data/lesson-templates/`. That folder is gitignored and per-machine, and the existing `lesson-preparation.docx` there is untouched.

| File | SHA-256 |
| --- | --- |
| `lesson-preparation-ar.docx` | `796bb49cfeee6770dec6b3fe2765e6bf3243539be63d1e25d456aad1e6ab70de` |
| `lesson-preparation-en.docx` | `48598c58b41f436a362508ed3b87a9fe2952f11d9c32889b54c211d4aa624034` |

Identical copies are in `templates/`.

**Backend** (`Orbit.Web/Ai/TeacherStudio/`, five new files):
- `PreparationLanguage`: the language rule. The teacher's explicit choice wins; otherwise the interface language.
- `LocalizedPreparationTemplates`: picks `lesson-preparation-{ar|en}.docx`. The defaults can be overridden with `Orbit:TeacherStudio:PreparationTemplate:Paths:ar|en`.
  - It always passes an explicit path to the **unchanged** `LessonPreparationTemplate` engine, so the engine can never fall back to the bilingual file.
  - A missing file gives `FileMissing` for that language only.
  - Arabic output then goes through `ArabicNotationRuns`.
- `ArabicNotationRuns`: the approved export step.
  - Notation islands become `w:rtl="0"` / `en-US` runs enclosed in U+200E.
  - A run that is already a notation run is skipped, which makes the step idempotent.
  - `TextWithoutInjectedMarks` strips exactly the two marks of each notation run and nothing else.
  - Bare numbers are left alone.
- `PreparationContentLanguage`: field-level language verdicts (Neutral / Matches / MixedAllowed / Mismatch), ignoring equations, SI units and short symbols. `PrepareAnswerIsWrongLanguage` judges a fresh AI answer.
- `PreparationTemplateContract`: reads and compares content-control contracts.

**Service** (`TeacherStudioService`):
- `AskAsync` takes an optional `wrongLanguage` check. Prepare generation and Prepare section regeneration pass one.
- A Mismatch returns the new status `WrongLanguage` **before** `ConfirmSuccessfulUseAsync`, which is the only credit debit, and before anything is saved.
- A wrong-language answer is **not retried**, for two reasons:
  - the existing retry reminder is about unreadable structure, not language;
  - live testing showed the reminder pushes the request past the engine's 2,000-character input limit. That limit is pre-existing; see R5.
- Low-grounding retries are unchanged.

**Controllers:**
- `TeacherLessonsController`:
  - both forms start in the interface language;
  - the posted language goes through `PreparationLanguage.Choose`;
  - Prepare is blocked by the *chosen* language's template status;
  - the page receives the status of both languages.
- `TeacherAiStudioController`:
  - the draft page shows the template status for the draft's saved language;
  - "continue as preparation" checks the source draft's language;
  - export calls `templates.Fill(values, page.Draft.Language)`.
- `AiServiceRegistration` registers `LocalizedPreparationTemplates`.

**UI** (selection-first, minimal):
- The Prepare page's hidden `Language` input became the same `o-chipbar` language control the Create page already uses, with one template block per language.
  - Switching language is one click.
  - The template badge, the English-adaptation note and the submit button follow the chosen language. The server re-checks.
  - Export never asks for a language.
- `_LessonSubmit` gained one `data-tl-has-grades` attribute so the script can re-enable the button correctly.
- Four new resource strings in Arabic and English: `Lesson.Prepare.Language`, `Lesson.Prepare.LanguageHint`, `Lesson.Template.EnglishAdaptation`, `Status.WrongLanguage`.
- Screenshots: `live-verification/prepare-language-card-*.png`.

**Tests.** New `tests/LocalizedTemplateChecks`: 51 checks.
- The original 40 contract, label, direction, selection, language and fixture checks.
- New:
  - reflection weight;
  - 3 wrong-language answer checks;
  - 5 notation checks: idempotent, deterministic, teacher U+200E preserved, only where needed, engine unchanged;
  - 2 overflow fixtures;
  - 2 reference-asset hash checks.

## 3. Verification evidence

| Check | Evidence | Result |
| --- | --- | --- |
| Functional suite | `regression/localized-template-checks.log` | 51/51 PASS |
| Fill round trip (20 fixtures) | `regression/fill-regression.csv` | Exact for all 20. 0 language mismatches. Notation islands: ar-bidi-stress 4, ar-symbols 2, all others 0. |
| Word 365 pagination | `regression/word-pages.csv`, `pdf/word/` | 18 frozen fixtures: 1 page, signature and reflection on page 1. 2 overflow fixtures: 2 pages. |
| LibreOffice 26.8.3.1 pagination (Windows) | `regression/page-matrix.csv`, `pdf/libreoffice/` | Page count matches Word 20/20 |
| Visual: Arabic notation, English punctuation, reflection, signatures, borders, clipping | `previews/*.png` (Word left, LibreOffice right) | Correct. No clipping. Overflow rows split across pages with no lost text. |
| OOXML validation | validator run over all 20 samples | Only the 12 `tblLook` findings inherited from the approved source |
| Release build `Orbit.Web` | build output | 0 warnings, 0 errors |
| Live, isolated host `https://localhost:5541`, catalog `ORBIT_Phase527_TeacherAi_20261205`, scripted model | `live-verification/live-e2e.log` | 20/20 PASS (see below) |
| Live, English template file deliberately missing | `live-verification/live-missing-en.log` | 12/12 PASS |

The live run covered:
- Language defaults from the interface: English UI → English, Arabic UI → Arabic.
- One-click switching; submit follows the chosen language's template readiness.
- An English preparation was generated and saved with `Language = en`. **Exported from the Arabic interface, it uses the English template.**
- An Arabic-language request answered in English was refused with `Status.WrongLanguage`: no draft and no credit transaction.
  - Caveat: the verification host has no credit-aware policy, so credit transactions were 0 throughout. The no-charge guarantee rests on the code order (refusal before `ConfirmSuccessfulUseAsync`) and the log line "Teacher lesson answer refused".
- A draft saved as `ar` and exported from the English interface uses the Arabic template.
  - The notation runs are present in the file.
  - The saved draft contains no U+200E.
  - This draft's Arabic content was written into the isolated catalog by SQL, because the scripted model only writes English.

The missing-template run (English path pointing at a non-existent file):
- the English block shows "Not available";
- submitting in English returns to the form with `TemplateMissing` and creates no draft;
- Arabic stays available.

**Existing regression `LessonTemplateChecks`: 20 PASS, then 1 FAIL and an exception.** The failure is not caused by Phase 2C (see R4):
- the check "a multi-line value becomes one paragraph per line" fails because another session's uncommitted change to `LessonPreparationTemplate.cs` now writes line breaks inside one paragraph;
- Phase 2C did not touch that file or that test.

## 4. Changed files (Phase 2C only)

The exact diff is `phase2c-integration.diff` (17 files). It was produced against byte-exact baseline copies taken immediately before editing, in
`C:\Projects\ORBIT-Verification\localized-templates\integration-baseline\` with `SHA256SUMS.txt`. Every hunk was reviewed; none belongs to another session.

| File | Change | Lines (+/−) |
| --- | --- | --- |
| `Orbit.Web/Ai/TeacherStudio/ArabicNotationRuns.cs` | new | +156 |
| `Orbit.Web/Ai/TeacherStudio/LocalizedPreparationTemplates.cs` | new | +56 |
| `Orbit.Web/Ai/TeacherStudio/PreparationContentLanguage.cs` | new | +72 |
| `Orbit.Web/Ai/TeacherStudio/PreparationLanguage.cs` | new | +25 |
| `Orbit.Web/Ai/TeacherStudio/PreparationTemplateContract.cs` | new | +37 |
| `Orbit.Web/Ai/TeacherStudio/TeacherStudioService.cs` | language refusal before credit confirmation | +22 / −3 |
| `Orbit.Web/Ai/TeacherStudio/TeacherLessonPages.cs` | optional `TemplatesByLanguage` | +4 / −2 |
| `Orbit.Web/Controllers/TeacherLessonsController.cs` | language choice and per-language template gate | +11 / −6 |
| `Orbit.Web/Controllers/TeacherAiStudioController.cs` | export and status by saved language | +10 / −5 |
| `Orbit.Web/Ai/AiServiceRegistration.cs` | register the selector | +2 |
| `Orbit.Web/Views/TeacherLessons/Prepare.cshtml` | language chips and per-language template blocks | +34 / −13 |
| `Orbit.Web/Views/TeacherLessons/_LessonSubmit.cshtml` | `data-tl-has-grades` | +1 / −1 |
| `Orbit.Web/wwwroot/teacher-lessons/lesson-forms.js` | `showTemplateFor` | +15 |
| `Orbit.Web/Resources/TeacherAiResource.resx`, `.en.resx` | four strings each | +4 / +4 |
| `tests/LocalizedTemplateChecks/*` | new check program | +210 |

Not in the diff (gitignored, per-machine): the two installed templates in `Orbit.Web/App_Data/lesson-templates/`.

Not changed:
- `LessonPreparationTemplate.cs`;
- `TeacherAiDraft` and every migration;
- `ORBIT_Development`;
- AI and payment settings;
- the installed `lesson-preparation.docx`;
- the Ministry original.

## 5. Coordination: a parallel Codex implementation exists

While Phase 2C was in progress, Codex produced:
- `docs/lesson-template-localized-20261216/`: its own candidate templates and reports;
- an uncommitted `FillLocalized(values, language)` method in the shared `LessonPreparationTemplate.cs`, configured by `Orbit:TeacherStudio:PreparationTemplate:Localized:ArPath|EnPath`.

That method:
- is not called by any controller;
- uses Unicode isolates (LRI/PDI) rather than the approved LTR runs + U+200E.

I did not edit or remove another agent's pending work. Phase 2C does not use `FillLocalized`.

**Owner decision needed:** remove `FillLocalized` (recommended), so there is one localized path and one directionality method. In my measurements, isolates alone drew visible gaps in Word for per-island wrapping, while Codex's broader-span samples looked acceptable; the approved method passes in both renderers.

## 6. Outstanding risks

| # | Risk | Status / next step |
| --- | --- | --- |
| R1 | **English Ministry terminology** is an ORBIT adaptation, not an official translation. Flagged for final human review: "Consolidating learning (Closing)", "Elaboration and support for excellence", "with attention to learners' levels (differentiated instruction)", "Stage time", "Period order", "Absent/Total". | Owner or Ministry-fluent reviewer |
| R2 | **Linux rendering untested.** No WSL distribution, Docker or Podman on this machine; installing WSL needs elevation. See the font table below. | **Blocks production deployment**, not local use |
| R3 | **Credit no-charge evidence on a credit-aware host.** It is proven by code order and an isolated host without the credit policy, not on a host with real credit ledgers. | Re-check on a credit-aware isolated host before release |
| R4 | **Pre-existing `LessonTemplateChecks` failure** (multi-line paragraph expectation). It is caused by another session's uncommitted `LessonPreparationTemplate.cs` change, not Phase 2C. | That change's owner should update the check or the engine |
| R5 | **Pre-existing retry limitation.** For long Prepare requests, the retry reminder can exceed the engine's 2,000-character input limit and end as `Rejected`. Phase 2C avoids it for language refusals. | Separate fix, outside Phase 2C |
| R6 | **Content-language threshold (40%)** is calibrated on the 20 fixtures and synthetic answers, not on real Arabic model output. A heavily bilingual but legitimate field could be refused at generation. Saved drafts are never blocked at export. | Calibrate on real model output when a stronger model is approved |
| R7 | Pagination uses Word/LibreOffice locally; there is no production page-count service and no `Overflow` result contract yet. | Unchanged from earlier phases |
| R8 | The `Create` workflow is not language-validated (out of Phase 2C scope). | Possible follow-up |
| R9 | Codex's `FillLocalized` duplicate path (§5). | Owner decision |

The Linux font dependencies for R2:

| Font | Where it is used | Linux substitute | Licensing note |
| --- | --- | --- | --- |
| Traditional Arabic | Arabic labels | No metric-compatible free equivalent. Amiri or Noto Naskh Arabic would need a new visual and pagination baseline. | Microsoft/Windows font; copying it to a Linux server is generally not permitted (Microsoft font FAQ) |
| Times New Roman | English labels | Liberation Serif, metric-compatible | Microsoft font; Liberation is under the SIL Open Font License (OFL) |
| Calibri / Calibri Light | Values via the theme, English footer | Carlito, metric-compatible | Microsoft font; Carlito is under the SIL OFL |
| Arial | Theme / complex-script fallback | Liberation Sans, metric-compatible | Microsoft font; Liberation is under the SIL OFL |

## 7. Rollback procedure

1. **Code.** The diff is relative to the pre-edit baselines, and its reverse was dry-run checked (`git apply -R --check`: OK). From `C:\Projects\ORBIT`, run:
   `git apply -R -p1 ORBIT-MVC/docs/lesson-template-localization-20261216/phase2c-integration.diff`
   - This reverts the 10 modified files and deletes the 7 new files: the five `Ai/TeacherStudio` classes and `tests/LocalizedTemplateChecks`.
   - If another session has since edited one of those files, revert only the affected hunks, or restore from `integration-baseline/` after merging their newer changes.
2. **Installed templates.** Delete `Orbit.Web/App_Data/lesson-templates/lesson-preparation-ar.docx` and `-en.docx`. `lesson-preparation.docx` was never touched.
3. **Rebuild** `Orbit.Web` and restart any running host. There is nothing to roll back in any database: there was no migration and no write to `ORBIT_Development`.
4. The disposable isolated catalog `ORBIT_Phase527_TeacherAi_20261205` was recreated by its own fixture; its LocalDB instance is stopped.

## 8. Beginner-friendly explanation

1. **What was implemented?** A teacher now picks the preparation language, Arabic or English, with one click on the Prepare page. The default is the interface language. ORBIT saves that choice with the preparation:
   - generation rejects AI text in the wrong language before it is saved or charged;
   - the Word export always uses the matching official template.
   For Arabic, formulas like `2.5 kJ` are protected so they read correctly.
2. **Why this way?**
   - One exporter and one set of 23 field tags serve both languages. Only the file changes, as a strategy chosen by configuration.
   - There is no fallback, because a wrong-language document is worse than a clear "not available".
   - Checking the language inside `AskAsync`, just before the credit confirmation, is the only place that guarantees "no charge for a refused answer".
   - The notation fix is applied to the exported file only, so the teacher's saved text never changes.
3. **Files to study:**
   - `PreparationLanguage.cs` (the rule);
   - `LocalizedPreparationTemplates.cs` (which file);
   - `ArabicNotationRuns.cs` (formula direction);
   - `PreparationContentLanguage.cs` (language check);
   - `TeacherStudioService.AskAsync` (where refusal happens before charging);
   - `TeacherLessonsController` and `TeacherAiStudioController` (where the choice is read and used);
   - `Prepare.cshtml` with `lesson-forms.js` (the chips);
   - `tests/LocalizedTemplateChecks/Program.cs` (how everything is proven).
4. **Request flow:**
   1. Prepare page.
   2. The chip sets the hidden `Language` field.
   3. POST `/teacher/lessons/prepare`.
   4. `PreparationLanguage.Choose`, then the template-status check, then `TeacherStudioService.GenerateAsync`.
   5. In `AskAsync`: retrieval and the model answer, then the language check, then the credit confirmation.
   6. The draft is saved with `Language` in SQL Server.
   7. Later, GET `/teacher/ai-studio/{id}/export/template`.
   8. `LocalizedPreparationTemplates.Fill(values, draft.Language)`.
   9. The engine fills the controls; for Arabic, the notation runs are added.
   10. A `.docx` download.
5. **Concepts:**
   - the Strategy pattern (template by language);
   - fail-closed behaviour (no fallback);
   - idempotence (applying twice equals applying once);
   - the Unicode bidirectional algorithm and directional marks;
   - checks before side effects (validate before charging or saving);
   - byte-exact baselines and reverse diffs for safe rollback.

## 9. Design record from the candidate review (approved 2026-12-16)

**Arabic template.**
- The Ministry's Arabic wording is kept. Only the English fragments are removed:
  - "Teacher Action" and "Learner Action";
  - the "Engagement" and "Closing" lines;
  - "Explanation" and "Elaboration";
  - "Self-Reflection on Learning and Teaching".
- Word's empty-control placeholder for the reflection is localized.

**English template.**
- All labels are translated (table in the candidate review, unchanged).
- Everything is left to right, with the table columns mirrored.
- Labels use Times New Roman bold at 12 pt; values use Calibri, as before.
- The signature line uses tab stops.
- A footer disclaimer states it is an adaptation, not an official Ministry document.

**Arabic notation variants measured** (`notation-evidence/*-variants.png`):

| Variant | Word | LibreOffice |
| --- | --- | --- |
| A. No fix | wrong | wrong |
| B. LTR runs only | correct | wrong |
| C. Isolates only | gaps | correct |
| **D. LTR runs + U+200E** | **correct** | **correct** |

D was approved and implemented.

Tooling outside the repository, in `C:\Projects\ORBIT-Verification\localized-templates\`:
- `builder/`: template derivation, including the reflection-weight change;
- `scripts/word-render.ps1`: Word COM through its own `/Automation` instance; PDF export uses `SaveAs2`, because `ExportAsFixedFormat` hangs in a hidden instance on this machine;
- `scripts/libre-render.ps1`;
- `pdfpng/`;
- `validator/`;
- `integration-baseline/`.
