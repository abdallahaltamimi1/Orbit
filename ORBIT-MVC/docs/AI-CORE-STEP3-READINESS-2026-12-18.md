# AI core integration — Step 3: real-model evaluation and production readiness (2026-12-18)

Baseline: `ai/core-integration` at `82b0eac` (Step 2). **No product code changed in Step 3** (assessment, evaluation and documentation
only). Nothing merged or pushed; Development database untouched (read-only SELECT of the textbook); no migration; Phase 1 worktree,
approved Word templates and the Create Lesson prompt unchanged. Models unchanged (gemma3:4b, bge-m3; nothing downloaded).

Companion documents: `AI-CREDIT-CHARGING-INTEGRITY-DESIGN-2026-12-18.md` (commercial design, awaiting approval) and
`CODEX-HANDOVER-AI-LESSON-FRONTEND-2026-12-18.md` (frontend handover). Evidence: `C:\Projects\ORBIT-Verification\ai-core-step3-20261218\`.

## 1. Real-model evaluation (gemma3:4b + bge-m3, CPU, real credit ledger)

**Everything in this section is real-model output.** It is separate from the scripted checks (178 / 758 / 6 / 50 at `82b0eac`, unchanged:
no product code changed in Step 3).

Setup: isolated LocalDB catalog `ORBIT_AiCoreIntegration_20261218` recreated from the 57-migration chain. The real Grade 9 Physics
textbook (152 chunks) was copied by read-only SELECT. `CreditAwareAiQuotaPolicy` was active with `LessonPrep` = 15 credits and the
teacher started at 100. Ollama 0.40.23, `NumGpu 0`, context 8,192. The harness is outside the repository
(`ai-core-step3-20261218\LiveHarness`). Every prompt and reply is in `live\model-calls.jsonl`, refusal reasons are in `live\reasons.log`,
and per-attempt analysis is in `live\results.json`.

Matrix: 3 published lessons (SI units pp. 10–18, Newton's laws pp. 46–53, Work and power pp. 66–75) × Arabic/English × 2 independent
generations = 12 Prepare generations (24 model attempts, because each generation is retried once automatically). On top of that: 2
uncovered custom titles (Arabic, English) and 2 Create Lesson runs for the completion assessment.

### 1.1 Outcome per generation

| Generation | Status | Time | Attempt 1 refusal | Attempt 2 refusal | Charged | Draft |
|---|---|---|---|---|---|---|
| SI ar g1 | NoRelevantSources | 311 s | evidence not supported by its cited passage | evidence: unsupported quantity | 0 | — |
| SI en g1 | NoRelevantSources | 277 s | field: invented number ¹ | evidence not supported by its cited passage | 0 | — |
| Newton ar g1 | NoRelevantSources | 321 s | evidence line without a valid source | too little evidence | 0 | — |
| Newton en g1 | NoRelevantSources | 233 s | evidence cites the wrong passage | evidence cites the wrong passage | 0 | — |
| Work ar g1 | NoRelevantSources | 300 s | unsupported scientific statement in a field | same | 0 | — |
| Work en g1 | NoRelevantSources | 185 s | evidence: unsupported formula | same | 0 | — |
| SI ar g2 | NoRelevantSources | 199 s | evidence: unsupported quantity | same | 0 | — |
| SI en g2 | NoRelevantSources | 206 s | field: invented number ¹ | evidence cites the wrong passage | 0 | — |
| Newton ar g2 | NoRelevantSources | 226 s | evidence cites the wrong passage | unsupported scientific statement in a field | 0 | — |
| Newton en g2 | NoRelevantSources | 164 s | evidence: unsupported formula (answer also unreadable) | evidence cites the wrong passage | 0 | — |
| Work ar g2 | NoRelevantSources | 279 s | unsupported scientific statement in a field | evidence not supported by its cited passage | 0 | — |
| Work en g2 | NoRelevantSources | 135 s | evidence not supported by its cited passage | unsupported scientific statement in a field | 0 | — |
| Uncovered ar ("الانشطار النووي في المفاعلات") | **CustomNoSources** | <1 s | refused before any model call | — | 0 | — |
| Uncovered en ("Nuclear fission in power reactors") | **CustomNoSources** | <1 s | refused before any model call | — | 0 | — |
| Create SI ar | NoRelevantSources | 584 s | invented number | unsupported quantity | 0 | — |
| Create SI en | NoRelevantSources | 585 s | unsupported formula | "could not be compared in the sources' language" ² | 0 | — |

¹ **Defect in our own Prepare request (introduced in Step 2, from the Phase 1 wording):** the English and Arabic Prepare requests contain
"Stage minutes: Engagement 5, Explanation 20, Elaboration 15, Closing 5". In 4 of the 12 English attempts the model copied this as an
extra line. The parser appends that line to `ClosingLearner`, and the verifier refuses 5/20/15/5 as numbers not found in the sources.
It was the direct refusal reason in 2 attempts. The backend already appends the stage durations itself
(`AppendDefaultDurations`), so the sentence is unnecessary. **Proposed fix (needs approval, Prepare request only, Create untouched):**
remove the stage-minutes sentence from `EnglishPreparationRequest`/`ArabicPreparationRequest`. Fixing it would not have produced an
accepted draft in this run: the second attempt of both generations failed for other reasons.
² The engine's check-translation call (English answer vs Arabic sources) hit its own 800-token output cap and returned a garbled
translation, so the claims could not be compared. The refusal is safe, but it means long English answers over Arabic sources depend on
that internal cap.

### 1.2 Aggregate metrics (24 Prepare attempts)

| Measure | Step 3 (keyed contract, `82b0eac`) | Phase 1 run 2 (2026-12-16, numbered/Arabic-native) |
|---|---|---|
| Accepted preparations | **0 / 12** | 0 / 12 |
| Parsed into all 10 fields | **23 / 24** (keyed shape; 1 unreadable) | 11 / 12 attempts |
| Written in the requested language | **24 / 24** (0 wrong-language) | Arabic 6/6 after the fix |
| Truncated at the output limit | 0 / 24 | — |
| Time per generation | 135–321 s, median 226 s | 184–299 s |
| Time per model call | 52–209 s, median 100 s | — |
| Input tokens per call | 2,232–2,648 (median 2,421) | 2,232–2,649 |
| Output tokens per call | 373–932 (median 602) of 2,600 allowed | 388–1,100 |
| Check translations | 0–2 per generation (English only) | 0–2 |
| Credits | 100 → 100 throughout; 0 `Consume` rows; 0 drafts | 100 → 100 |

Refusal reasons across all 24 attempts: mis-citation **9** (5 wrong passage, 4 not supported by the cited passage); evidence with a
number or formula not in the source **6**; unsupported scientific statement in a field **5**; request-induced "invented number" **2** (¹);
contract (evidence line without a source, too little evidence) **2**.

**Educational quality.** No answer passed grounding, so the quality gate never ran live. Running `PreparationQuality` offline on all 23
readable attempts:
- **Arabic:** 9 of 12 meet every rule (2–3 outcomes, support and extension steps, learner actions that respond to the teacher).
- **Arabic Work, 3 attempts:** counted as 1 outcome. In 2 of these the model wrote three outcomes joined by commas in one sentence. That
  is a **validator limitation** (outcomes are split only at bullets and sentence ends): conservative, but a false refusal.
- **English, 12 of 12:** a single outcome sentence (e.g. "Students will calculate work and power."). That is a genuine model failure
  against the 2–3 outcome rule.

### 1.3 Manual review (refused answers; no answer was accepted)

- **Scientific accuracy** of the field text is mostly correct. Examples: the three Newton laws stated correctly; "W = F × d" and
  "P = W / t" correct; speed in m/s. The evidence lines are the problem:
  - English evidence is an English **paraphrase** of the Arabic textbook (SI en: "The SI system includes seven base units…") instead of
    a copied fact;
  - some quotes are cited to the wrong passage;
  - Arabic SI evidence copies garbled PDF text ("3 m) ≡ m × m × (m -3"), whose quantities then fail the check;
  - notation differs from the textbook ("Work = Force x Distance" vs the book's "WF = F d"), which the validator refuses conservatively
    (known since Phase 1).
- **Classroom usefulness:** the structure is right (outcomes, stages, support/extension), but the content is generic. Learner actions
  are often passive ("يستمع الطالب لشرح المعلم" / "Students listen"), closing steps are boilerplate, and English outcomes are single and
  vague. A teacher would have to rewrite most fields. **No answer would be fit to hand to a teacher as is**, even ignoring grounding.

### 1.4 What the run proves and what it does not

- **Proven on the real model:**
  - the keyed contract is followed: 23/24 parsed; 24/24 in the right language; 0 truncations, using about 25–35% of the output budget;
  - unsupported content is never saved (0 drafts from 24 refused attempts);
  - refusals are never charged (0 credits for 32 lesson calls, including the 4 Create calls);
  - uncovered titles are refused before any model cost.
- **Not proven (no accepted draft exists):** citation accuracy of a *saved* draft, the teacher name in a real export, and the Word layout
  of real-model text. These remain verified only by scripted checks and synthetic renders (Step 2).
- **Charge-before-parse defect: not triggered in this run.** No readable-but-invalid answer passed grounding. The one unreadable answer
  was refused by grounding first. The defect stands by code inspection (see the credit design document).
- **Conclusion:** the same as Phase 1, now with a cleaner contract. **gemma3:4b on this hardware cannot produce acceptable grounded
  preparations.** The validation is doing its job. No prompt optimisation was done for gemma3:4b (as instructed). The lever is a
  stronger model under the same verifier (Phase 1 report §6), which needs the owner's decision.

## 2. Commercial integrity assessment

See `AI-CREDIT-CHARGING-INTEGRITY-DESIGN-2026-12-18.md`. Summary:
- **Defect:** the debit happens in `AskAsync`, before parsing, citation merge, the source re-check and the draft save. Unreadable or cut-off answers, `NoSources`/`Limit`/`SourcesChanged`, cancellations after the debit, and regenerate conflicts are charged with no result. A refused attempt 1 followed by an accepted attempt 2 is charged twice.
- **Missing properties:** no idempotency key and no charge-to-draft link.
- **Design:** charge once at save, in the same serializable transaction as the draft, keyed by `UsageId` = draft id with a filtered unique index (one migration), plus a client `RequestId` for idempotent resubmission.
- **Status:** latent in production, because credit-aware entitlement is only enabled in `AreaMigrationTest`. Not implemented: awaiting approval.

## 3. Create Lesson completion assessment (no behaviour changed)

**Why a truncated Create answer can be accepted.** The provider marks an answer that stopped at `num_predict` (Ollama
`done_reason == "length"`), and the engine adds the warning "The answer reached the length limit and may be cut off." Prepare refuses
such answers (`Truncated(answer)`, Step 2). Create does not look at the flag. Create's parser (`ParseNumbered` with `CreateKeys`) needs
all 7 numbered headings in order and each body ≥ 10 characters, so a cut-off answer passes exactly when the cut falls **inside the last
section (7 Summary) after its first 10 characters, or after it** (in trailing text). The saved lesson then ends mid-sentence. A cut in
sections 1–6 removes later headings and is already refused (and, today, charged — see the credit design).

**Real-model data (this step):** 4 Create calls, none truncated. Output was 1,768 and 1,769 tokens (Arabic) and 1,383 and 1,543 (English) of the 2,000 allowed: the Arabic answers used **88%** of the budget, so truncation is a realistic risk for longer lessons. One English answer added sections numbered up to "10. Closing Learner Action" after section 7. The parser's surplus rule cuts these off from Summary, so they are not saved. Both runs were refused by grounding. The truncated-Create acceptance itself was **not observed** live; it is established by code inspection.

**Proposed completion validation (prompt and output contract unchanged):**

1. **Use the provider's own completion signal.** For Create, an answer with the engine's length-limit warning is treated as
   *incomplete*: not saved, not charged (requires the charge-at-save design), retried once with the existing retry reminder (the retry
   wording is already part of today's flow, not the contract).
2. **Deterministic tail check, independent of the provider** (covers providers that do not report truncation): the Summary section must
   end with sentence-final punctuation (`. ! ? ؟ …` or a closing bracket/quote after one) and must not end inside an unclosed bracket,
   quote or list marker. This reads only the existing output; nothing is asked of the model.
3. **Headroom from measurements, not guesses:** record Create output tokens (already logged by the engine) and set `CreateTokens` so the
   observed 95th percentile stays below ~80% of the limit. Raising the limit changes cost/latency, not the contract.
4. **Never repair or trim**: an incomplete Summary is not cut back to its last full sentence (that would silently shorten content).

Tests to add with it: scripted CUTOFF for Create (inside Summary, after Summary, inside section 3), a complete Summary ending in each
accepted punctuation, Arabic punctuation (`؟`), and a regression that the Create instruction hashes (7 golden SHA-256) are unchanged.
**Behavioural change → needs approval.**

## 4. Production Word export readiness (Linux)

What production needs (from `LessonPreparationPagination` and the templates):

| Requirement | Detail | Status |
|---|---|---|
| Renderer binaries | `Orbit:TeacherStudio:PreparationTemplate:Renderer:SofficePath` (LibreOffice `soffice`) and `…:PdfInfoPath` (`pdfinfo`, poppler-utils); optional `TimeoutSeconds` (5–180, default 60), `TemporaryDirectory` | not configured in any appsettings; on Linux: packages `libreoffice-writer-nogui` (or `libreoffice-core` + `-writer`) and `poppler-utils` |
| Writable temp + isolated profile | each conversion uses a fresh `-env:UserInstallation` profile under the temp root; at most 2 conversions at once | needs a writable, size-monitored temp directory for the service account |
| Fonts | Arabic template: **Traditional Arabic** for all runs; English template: **Times New Roman** (Latin) + Traditional Arabic (complex script); theme fonts Calibri/Calibri Light/Arial declared | Microsoft fonts, **not** shipped with Linux distributions. Times New Roman → Liberation Serif is metric-compatible. **Traditional Arabic has no metric-compatible free substitute**; fontconfig would fall back (e.g. DejaVu Sans / Noto Naskh Arabic / Amiri), changing glyph widths and line height → page count can differ |
| RTL/LTR | bidi is in the document (`w:bidi`, `w:rtl`, the export's LTR notation runs); LibreOffice honours them, but line breaking depends on the font actually used | cannot be judged without the real fonts on the real renderer |
| Page geometry check | the verifier accepts only landscape A4 (830–850 × 585–605 pt) | same on any OS |
| Feature switch | `LocalizedExportEnabled` is **false**; while false, the old path fills the localized template **without** page verification and **without** `ArabicNotationRuns` | turning it on is a separate decision |

**Linux verification is BLOCKED on this machine:** no WSL distribution is installed (`wsl -l` prints only usage), no Docker/Podman, no
Linux host or SSH target available to this session. Installing WSL or a container image is a download/system change outside the approved
boundaries. **No Linux parity is claimed.** Windows evidence (Word + Windows LibreOffice 26.8.3.1 eval copy, which uses the Windows
fonts including `trado.ttf`) is not evidence for Linux.

**Deployment prerequisites (exact):**
1. A Linux build/staging host (or container) matching production, with LibreOffice ≥ 7.6 headless and poppler-utils.
2. A licensing decision on fonts: either (a) install licensed Traditional Arabic and Times New Roman on the server (check the Microsoft
   font licence for server-side rendering), or (b) approve a template font change to a free font with a recalibration and a new visual
   approval of both templates (changes the approved templates — needs explicit approval), or (c) keep the page check on a Windows
   renderer service.
3. `fc-match "Traditional Arabic"` and `fc-match "Times New Roman"` on that host must return the real fonts (not substitutes).
4. Run the existing 12-sample render set (`step2-render-evidence/docx`) plus the Step 3 real-model exports through
   `LessonPreparationPagination` on that host and compare page counts with Word (all must match: realistic = 1 page, dense = 2).
5. Only then set the renderer paths and decide on `LocalizedExportEnabled`.

## 5. Readiness matrix (evidence-backed)

Evidence key:
- **R** = real model, this step;
- **S** = scripted checks at `82b0eac` (Step 2 run; no code changed since);
- **W** = Windows rendering (Word + Windows LibreOffice, Step 2);
- **I** = code inspection, this step.

| # | Subsystem | Status | Evidence |
|---|---|---|---|
| 1 | Keyed Prepare contract: parsing of real answers | **PASS** | R: 23/24 attempts keyed with 10 fields; the 1 unreadable answer was refused. S: 758/0, 50/50 |
| 2 | Legacy numbered answers and legacy drafts | **PASS** | S: keyed and numbered fallback, legacy 10-key drafts load (PrepareContractChecks 50/50) |
| 3 | Language correctness (ar RTL / en LTR) | **PASS** | R: 24/24 in the requested language, 0 wrong-language. S: wrong-language refused before charging |
| 4 | Grounding and claim verification (safety: nothing unsupported is saved) | **PASS** | R: 26 refused lesson attempts (24 Prepare + 2 Create), 0 drafts. Section-ordinal exemption: S, 7 bypass attempts all refused |
| 5 | Real-model generation (gemma3:4b produces acceptable preparations) | **FAIL** | R: 0/12 accepted (Phase 1: 0/12). Dominant causes: mis-citation 9/24, unsupported numbers/formulas 6/24, unsupported field statements 5/24 |
| 6 | Educational quality of real output | **FAIL** | R, offline gate: English 12/12 with a single outcome; content generic and passive (manual review) |
| 7 | Educational quality validator | **PASS, with a known false refusal** | R: comma-joined Arabic outcomes are counted as one (2 attempts). Rule kept, not weakened |
| 8 | Prepare request: "Stage minutes" sentence | **FAIL (defect)** | R: echoed in 4/12 English attempts and refused as invented numbers (direct cause in 2 attempts); the line would land in `ClosingLearner`. One-line fix proposed, awaiting approval |
| 9 | Uncovered lesson refusal | **PASS** | R: 2/2 `CustomNoSources`, 0 model calls, 0 credits, 0 drafts |
| 10 | Citation export policy (stable markers, verified only, legacy safe) | **PASS** | S: 758/0, 6/6, 50/50 |
| 11 | Citation accuracy of real saved drafts | **BLOCKED** | No accepted real draft to measure. Real attempts: 9/24 mis-cited, and all were refused |
| 12 | Credits: refusals not charged | **PASS** | R: 100 → 100 over 16 generations / 32 lesson calls; 0 `Consume` rows |
| 13 | Credits: no charge for malformed or unusable results, no duplicate charge, idempotency, draft/charge consistency | **FAIL** (latent in production) | I: debit happens before parse and save; no idempotency key; no charge-to-draft link. Design written; not implemented (needs approval and a migration) |
| 14 | Credits: concurrent ledger safety (no negative balance) | **PASS** | I: serializable transaction + `UPDLOCK,HOLDLOCK`; check constraint on the ledger |
| 15 | Create Lesson prompt and output contract preserved | **PASS** | S: 7 golden SHA-256 instruction hashes unchanged; no code change in Step 3 |
| 16 | Create Lesson completion (truncated answers refused) | **FAIL** | I: Create ignores the length-limit flag; a cut inside or after Summary is accepted. R: 0/4 Create calls truncated, but Arabic used 1,768/2,000 tokens (88%). Mechanism proposed, not implemented |
| 17 | Real-model Create Lesson | **FAIL** | R: 0/2 accepted (invented number, unsupported quantity/formula, check-translation cap); 584–585 s each |
| 18 | Automatic teacher name (own profile only, never another account's) | **PASS** (scripted) / **UNVERIFIED** (real export) | S: name, fallback, other-teacher null, length/bidi rules. No real draft to export |
| 19 | Word export, Windows rendering (1 landscape A4 page realistic; dense content exported whole) | **PASS** | W: 12 samples, Word = Windows LibreOffice |
| 20 | Word export of real-model content | **BLOCKED** | No accepted real draft |
| 21 | Word export on Linux LibreOffice (page count, fonts, RTL/LTR) | **BLOCKED** | No WSL distro, container runtime or Linux host available. Traditional Arabic has no metric-compatible free font. Prerequisites in §4 |
| 22 | Export path while `LocalizedExportEnabled = false` | **PASS, with a gap** | I: fills the localized template, but without page verification and without `ArabicNotationRuns` |
| 23 | Approved templates preserved | **PASS** | SHA-256 ar 796bb49c…, en 48598c58…, bilingual 8f5cb154… unchanged |
| 24 | Privacy and authorization | **PASS** | S: unchanged since Step 2 (`IsLocal` guard, owner-only drafts and names); no change in Step 3 |
| 25 | Interactive performance on this hardware | **FAIL** | R: Prepare median 226 s (max 321 s); Create about 585 s; synchronous POST with no progress UI |
| 26 | Frontend readiness (loading state, credit feedback, refusal messages, citation display) | **FAIL** (not built) | I: no progress state, no cost/balance display, print view numbers sources by position. Handover written for Codex |
| 27 | Development database / migrations | **PASS** | 123 tables, row counts identical to the Step 2 snapshot, 57 migrations; Step 3 used read-only SELECT only |
| 28 | Preservation (Phase 1 worktree, main checkout, no merge/push) | **PASS** | Phase 1 worktree at 596f7d6 with 146 dirty paths unchanged; main checkout clean at 1ca3b8c; `ai/core-integration` at 82b0eac + 3 uncommitted docs |

**Overall:** the integration (contract, safety, language, citations policy, templates) is ready. **The product is not production-ready**,
for four reasons:
- the local model cannot produce acceptable lessons (rows 5, 6, 17);
- credit charging must be fixed before credits are enabled (13);
- Create completion validation is missing (16);
- Linux export is unverified (21).

The "Stage minutes" defect (8) is a one-line fix.

## 6. Decisions requested (nothing implemented)

1. Credit integrity design: approve implementation and its migration, and choose "refuse to save" or "save unbilled" when the balance
   runs out between the pre-check and the save.
2. Remove the "Stage minutes" sentence from the two Prepare requests. This is the Prepare request only; Create is untouched.
3. Create completion validation (length flag + Summary tail check), which changes Create acceptance.
4. Linux: provide a Linux host or container and a font licensing decision, or keep the page check on Windows.
5. Model: a bounded evaluation of a stronger model under the same verifier (local `gemma4:12b` needs a GPU with about 8 GB; a hosted model
   needs a data/licensing decision). This is the only lever that addresses rows 5, 6 and 17.
