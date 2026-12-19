# AI Core Integration — Step 2 (citations, export, keyed Prepare) — 2026-12-18

Branch `ai/core-integration`, on top of the verified Step 1 commit `2eef122`. Nothing merged into the main checkout (`1ca3b8c`), nothing pushed.
Models unchanged (gemma3:4b, bge-m3); no model downloaded, no external provider. No database change, no migration.
Credits, subscriptions, quotas, privacy policies and access permissions unchanged. The original Phase 1 worktree is untouched.

**Scripted vs real generation.** Every AI answer in the checks below comes from the scripted verification provider
(`VerificationAiSetup.ScriptedChatProvider`). The checks prove ORBIT's request, parsing, validation, charging, citation and export paths.
They do **not** show how well gemma3:4b (or any real model) writes a preparation; that is still unmeasured for the keyed contract
(the Phase 1 measurement — Arabic 0/12 accepted with gemma3:4b, mainly evidence mis-citation — remains the latest real-model data).

## Architecture decisions
1. **Lesson Planner and Lesson Studio stay separate.** Nothing in this step touches the planner hand-off (`SaveToPlannerAsync`) or the
   student-facing studio content; only the teacher's private Prepare/Create drafts and their exports change.
2. **Keyed Prepare contract.** A preparation is now requested and read as ten keyed fields (`Outcomes: ...`, stable identifiers equal to
   the template's content-control tags) plus a separate `Evidence:` list of `[S#]` facts. No numbered headings, no positional parsing.
   The request opts in to the engine's caller-owned-structure prompt (`AiRequest.RequestOwnsStructure = true`, Prepare only).
3. **Backward compatibility.** If an answer has no complete set of keyed fields, the earlier NUMBERED preparation shape is still read
   (`TeacherStudioParser.Parse` falls back; `PrepareShape` reports which). Saved drafts in the current and the pre-redesign shapes still load.
4. **Create Lesson unchanged.** The Create request is byte-identical to `2eef122` (7 pinned SHA-256 hashes), its seven numbered sections
   are parsed as before, and the engine prompt for it is unchanged (Step 1 prompt-regression hashes still pass).
5. **Stable citations.** Every saved answer is renumbered into the draft's own `S1, S2, ...` list (`LessonCitations.Merge/Renumber`); each
   stored source carries its marker; markers the engine did not verify are removed; a draft that would cite more than 20 passages is
   refused (`Limit`) instead of silently dropping sources.
6. **Export policy.** Official template: no markers (the form has no source list). Create Lesson Word file: a marker is printed only
   when it names an entry of the printed, numbered Sources list. Legacy drafts (sources without markers) cannot be matched with certainty,
   so their markers are removed and the list is still printed — nothing is re-pointed by guess. Slides: clean text plus the Sources slide.
7. **Teacher name.** Printed after the approved template's own label in the exported copy only (the template files have no control for
   it and stay byte-identical). Source: the authenticated teacher's own `TeacherRecord.FullName`, else the account's display name; only
   for the signed-in teacher's own draft; blank when unknown or longer than 60 characters (never shortened, never guessed).
8. **No silent truncation.** Fields are never cut to fit a page. Over-long keyed fields (>600 chars) are refused at generation; content
   that needs a second page is exported whole (the existing pagination/overflow flow decides, as before).

## Conflicts resolved, file by file
| File | Phase 1 | Main (Phase 2C etc.) | Resolution |
|---|---|---|---|
| `TeacherStudioParser.cs` | keyed `ParseFields`, Arabic-Indic `HeadingNumber`, regex timeouts, keys order PriorKnowledge-first | numbered Prepare with `PrepareWords`, Outcomes-first order, Reflection rules | Keyed first, numbered fallback; main's key order and `Valid` rules kept; Phase 1 safety (timeouts, try/catch, `HeadingNumber`) adopted; Arabic headings use the approved template's stage names ("الشرح والتفصيل"). Keyed fields ≤600 chars; numbered sections keep main's 4000. |
| `TeacherLessonOptions.cs` | keyed `PrepareContract`, Arabic-only request, **also rewrote the Create request** | numbered TEN-section Prepare request | Prepare request replaced by Phase 1's keyed contract (English/Arabic) with the 2000-char budget; **Create request untouched** (Phase 1's Create rewrite not taken). The duplicated "keep symbols/units" sentence was dropped: the engine's rule 5 already says it, and it pushed the longest request past 2000. |
| `TeacherStudioService.cs` | keyed retry, `Truncated`, `PreparationQuality` after charge, `ChargeOnceAsync`, `LessonCitations`, `ResolveIdentityAsync` | Phase 2C wrong-language guard before charge, charge inside `AskAsync` | Main's charging kept (no `ChargeOnceAsync`). Quality check runs inside `AskAsync` **before** the charge, like the language guard, retried once. `Truncated` applied to Prepare only. Citations via `LessonCitations` for Create and Prepare. Keyed field regeneration (Arabic request in Arabic); Create regeneration request unchanged. `ResolveTeacherNameAsync` (teacher name only, owner-checked). |
| `LessonPreparationTemplate.cs` | `ForExport` values, identity fields, `Layout()`, `ContentRunProperties`, run-property fixes | localized `FillLocalized`, keep-template-paragraph `Replace*`, isolates | Main's renderer kept. Added `ForExport` on values, optional `TeacherName` value/control, and the label-line insertion (`TeacherNameLine`). Phase 1's run-property changes not needed: Word/LibreOffice renders show correct Arabic size and LTR English with main's code. |
| `TeacherAiStudioController.cs` | passes identity to `Values` | localized templates + pagination | Main's flow kept; passes the authenticated teacher's name in both export paths. |
| `PreparationQuality.cs` | new | — | Adopted **without** its Arabic-letter-ratio language rule (it would refuse Arabic text with equations/units; main's approved `PreparationContentLanguage` already guards language). |
| `PreparationLayout.cs` | new (template-geometry line budgets, Arial metrics, single-page proposal template) | — | **Not integrated.** Its metrics were calibrated for the earlier Arial single-page proposal; the approved Phase 2C templates use Traditional Arabic / Times New Roman and are verified by real rendering instead. Enforcing wrong budgets would refuse or accept on wrong numbers. Kept for a later, calibrated step. |
| `TeacherStudioExport.cs`, `TeacherStudioDeckAdapter.cs` | `ForExport` | — | Word: `ForCitedExport` + marker-prefixed Sources list; slides: `ForExport`. |
| `VerificationAiSetup.cs` (scripted provider) | keyed answers + triggers | numbered | Keyed answers in en/ar with evidence; triggers LEGACYNUMBERED, UNSUPPORTED, NOSUPPORT, MISSINGFIELD, MISSINGONCE, CUTOFF. Scripted only. |

## Other changes
- **Section-ordinal exemption (Step 1) reviewed and narrowed** (`LessonClaimSupport.SectionOrdinal`): only 1–12, only at the very start of
  a sentence, only before a word, never before a unit symbol. Quantities and formulas are checked before the exemption applies. A new
  test proves seven bypass attempts are still refused (quantity after ordinal, "10) kg", 13+, decimals, later numbers, mid-sentence, formula).
- **Pre-existing defect fixed** in `ArabicNotationRuns.SplitMultiLine` (main, Phase 2C): an Arabic multi-line field with an equation on any
  line but the last threw "The parent of this element is null" during a localized export. Found by the new mixed-script checks.
- **Stale check fixed** in `tests/LessonTemplateChecks`: it still expected one paragraph per line (pre-Phase 2C) and crashed the run.

## Test results (compared with the Step 1 baseline `2eef122`)
| Suite | Step 1 baseline | Step 2 | Notes |
|---|---|---|---|
| Engine unit tests (`Orbit.Ai.Tests`) | 177 | **178 / 178** | +1: section-ordinal bypass test |
| AI integration checks (`AiIntegrationChecks`, isolated LocalDB) | 735 / 0 failed | **758 / 0 failed** | +23 Step 2 checks (`PrepareStep2Checks`) |
| Lesson citation checks | 6 | **6 / 6** | |
| Prepare contract checks (new, `tests/PrepareContractChecks`) | — | **50 / 50** | Create regressions, keyed + legacy parsing, requests, quality, citation export, approved-template export |
| Localized template checks (Phase 2C) | 51 / 51 | **51 / 51** | |
| Lesson template checks | 20 pass, 1 fail, crash | **24 / 24** | stale Phase 2C expectation fixed |
| Release build (`Orbit.Web`) | 0 warnings / 0 errors | **0 warnings / 0 errors** | |

What the new checks cover: keyed and legacy numbered Prepare (English and Arabic, scripted); Arabic fields fully Arabic; unsupported
scientific claim refused uncharged; missing support/extension refused uncharged (one retry); missing / malformed / over-long / cut-off
answers refused, nothing saved; one-retry recovery; keyed field regeneration (en/ar) and reflection protection; Create Lesson unchanged
(request hashes, seven sections, regeneration); stable markers in drafts; Word export prints only markers that match its Sources list;
slides marker-free; legacy drafts exported safely; teacher name from the authenticated teacher's record (display-name fallback; other
teacher or other role gets nothing); template values marker-free; Arabic RTL / English LTR runs; mixed-script formulas exact and
left-to-right in Arabic; densest accepted content exported in full; approved templates byte-identical after export.

## Word export layout — real rendering (Windows)
Twelve exports through the approved templates were rendered with **Microsoft Word (COM, own instance)** and, as a second opinion, the
**Windows** LibreOffice 26.8.3.1 evaluation copy (`C:\Projects\ORBIT-Verification\ai-core-recovery-20261218\step2-render-evidence\`):

| Sample | Word pages | LibreOffice (Windows) pages |
|---|---|---|
| ar/en realistic keyed preparation (with name) | 1 / 1 | 1 / 1 |
| ar/en mixed-script science | 1 / 1 | 1 / 1 |
| ar/en long name, ar Latin name, en Arabic name, ar/en no name | 1 each | 1 each |
| ar/en densest accepted content (every field at the 600-char limit, 3 points) | 2 / 2 | 2 / 2 |

All pages are landscape A4 (841.9 × 595.3 pt). Realistic content fits one page; the densest content the contract accepts needs two and is
exported whole (the localized export's existing overflow step lets the teacher decide). **Linux LibreOffice parity is not verified**: no
Linux renderer was run, and the production pagination verifier still needs `soffice`/`pdfinfo` configured on the host
(`LocalizedExportEnabled` remains off, unchanged).

## Frontend notes for Codex (no frontend was changed)
1. **Print view / draft page**: they still show section text with its markers and number the source list by position. For new drafts
   these now agree (stable markers); for legacy drafts they may not (pre-existing). Suggest using `LessonCitations.ForCitedExport` and
   `LessonCitations.SourceLine(source, LessonCitations.HasStableMarkers(sources))`, exactly as the Word export does.
2. **Status message**: a preparation refused by the educational checks reports the existing `InvalidModelOutput` message. A dedicated
   message ("the draft did not meet the lesson-plan rules; try again") needs a resource key and page text.
3. **Evidence**: verified evidence facts are stored with each source (`TeacherStudioSource.Evidence`) but shown nowhere; a read-only
   "evidence" disclosure on the Prepare draft page would let teachers see what the plan relies on. Never in exports.
4. **Teacher name**: comes from the teacher's profile (registered full name). A hint near the export button ("your name from your
   profile is printed on the form") would explain where it comes from; teachers without a registered name get their display name.

## Remaining blockers and known limits
- **Real-model quality of the keyed contract is unmeasured** (scripted tests only). Needs an approved gemma3:4b evaluation run (no model change).
- **Unreadable answers are charged** before parsing (pre-existing rule; credits were out of scope). Quality and language refusals are not.
- **Create answers cut off at the output limit** are still accepted if they parse (pre-existing; Prepare now refuses them). Recommend the
  same rule for Create in a later step — it changes Create acceptance, so it was not done here.
- **Linux LibreOffice parity** and the production pagination host setup are not verified.
- **`PreparationLayout`** (generation-time line budgets) not integrated — needs recalibration to the approved templates' fonts first.
- School name / academic year identity fields (Phase 1) not integrated: the approved templates have no place for them.
