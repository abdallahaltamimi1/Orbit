# Phase 2D — Production route integration and deployment readiness

**Status: NOT READY for production activation** — but the authenticated route suite has now been executed. On 2026-12-17 a disposable authenticated fixture was provisioned and the full HTTP acceptance matrix ran: **73/73 checks pass** after one defect it exposed was fixed (the overflow page always returned HTTP 500). The 40-document regression was re-run through the integrated export path: **40/40** contract and field integrity; Word and LibreOffice agree on **40/40** page counts. What still blocks activation: production host OS, a real Poppler `pdfinfo` (a stand-in was used here), Linux rendering and font licensing. See [Executed acceptance run (2026-12-17)](#executed-acceptance-run-2026-12-17). The feature flag remains disabled by default.

## Executed acceptance run (2026-12-17)

Evidence: [acceptance-20261217/](acceptance-20261217/) (consolidated [HTTP-ACCEPTANCE-MATRIX.csv](acceptance-20261217/HTTP-ACCEPTANCE-MATRIX.csv), per-phase `http/*/results.csv`, `logs/`, `screenshots/`, `regression40/`, `tools/`).

**Isolation.**
- Disposable LocalDB instance and catalog: `(localdb)\ORBIT_LessonPrepAcceptance_20261217` / `ORBIT_LessonPrepAcceptance_20261217`. It is created by the new fixture `tests/LessonPrepAcceptanceFixture`. The Phase 5.2.7 destructive UI fixture and its catalog were not touched or run.
- The fixture's guard runs before any create or drop. It requires:
  - its hard-coded name to equal the app's allow-list constant `OrbitAuthentication.LessonPrepAcceptanceDatabaseName`;
  - a refusal of ORBIT_Development, Phase527, AreaMigration_Test and FinalVerification;
  - the exact environment, catalog and instance values, with no Development selector;
  - the instance to hold no other database;
  - the built context's server and catalog to be exact;
  - `DB_NAME()` on the live connection to match.
- Four negative runs (Phase527 catalog, ORBIT_Development, wrong instance, Development selector present) all refused before any SQL connection (`logs/02-guard-negative.log`).
- The app allow-list gained one additive exact name+instance pair in `Data/OrbitAuthentication.cs`.
- Every SQL statement in the suite starts with a `DB_NAME()` check.

**Fixture.**
- Two synthetic teachers in one school, each with their own section and teaching assignment.
- One admin.
- Synthetic approved English and Arabic sources.
- The real credit ledger: LessonPrep is priced at 1 credit and purchasable.
  - Teacher A: 2 included + 3 purchased.
  - Teacher B: 1 included.
- The host ran with the scripted model and the **credit-aware policy on** (`Orbit:Ai:Entitlement:CreditAware:Enabled=true`), so debits went through the real `CreditAwareAiQuotaPolicy` and ledger.

**Host scenarios** (https://localhost:5561, one restart per scenario, `tools/host.sh`):
- `flag-off`: the flag key is absent, which is the production default.
- `flag-on`: real LibreOffice 26.8.3.1 (Windows evaluation copy).
- `renderer-missing`
- `renderer-hang`: a stub that sleeps 120 s, with `TimeoutSeconds=5`.
- `renderer-fail`: a stub that exits with code 3.
- `missing-en-on` and `missing-en-off`: the English template path does not exist.

**Poppler is not installed on this machine.** `PdfInfoPath` pointed to a clearly labelled stand-in (`tools/pdfinfo-standin.Program.cs`, Windows.Data.Pdf). It prints only the `Pages:` and `Page size:` lines the service parses, and it was cross-checked against known 1- and 2-page PDFs. Real Poppler remains a deployment prerequisite.

| Area (previously NOT RUN) | Executed result |
| --- | --- |
| Feature flag disabled / rollback route behavior | PASS. Flag key absent: an overflowing draft downloads directly (200 DOCX); the renderer temp root is never touched (FLAG-01, FLAG-03) |
| Authorized Arabic/English endpoint downloads | PASS. Flag off and flag on: Arabic DOCX has Arabic labels only, English DOCX English only (PERS-01/02, PAG-01..03). Flag-on ready export: about 9–12 s each |
| Unauthorized and cross-teacher access | PASS. Anonymous users are redirected to sign-in; a platform admin gets access-denied; teacher B gets 404 for teacher A's export and draft page (same school) and the reverse; unknown id 404; flag-on all-pages link is also refused (AUTH-01..09) |
| Persisted-language selection through route | PASS. Arabic UI + explicit English → `en`; English UI + explicit Arabic → `ar`; no choice → interface language. Each export follows the saved language whichever UI requests it (LANG-01..03, PERS-01..03) |
| Unsupported language | PASS. The database CHECK constraint `CK_TeacherStudioDrafts_Language` rejects any value other than ar/en, so no such draft can reach the route (LANG-DB) |
| Missing-template endpoint behavior | PASS. Flag on: English → 404 with a localized message; Arabic → 200. Flag off: English → 409; Arabic → 200. The Prepare page shows English unavailable (TPL-ON-1/2, TPL-OFF-1..3) |
| Renderer missing / timeout / process failure | PASS. Missing → 503 with a localized message (ar and en). Hang → 503 after 5.6 s, with the process tree killed. Failure → 500 with a localized message. No file, temp folder removed, no paths or exception text in the response (REN-*) |
| Concurrent exports and cleanup | PASS. 8 simultaneous exports (4 ar, 4 en) all returned DOCX. At most 2 `soffice.bin` processes were seen. All per-request temp folders and profiles were removed (CONC-01..03) |
| Credit accounting / repeated download | PASS on the real ledger. Each successful generation costs exactly 1 credit, included first, then purchased. A wrong-language answer is refused with no draft, no transaction and no balance change. Teacher B at zero balance is refused before the model runs. Repeated downloads, duplication, overflow pages, all-pages downloads and concurrent exports cost 0 credits. Drafts stay byte-identical (CRD-00..10, DATA-01/02, OVF-04) |
| Overflow UX screenshots / responsive visual review | PASS after fix. 8 screenshots: ar/en draft × ar/en UI × 1366 px and 390 px. The direction follows the interface language, there is no horizontal overflow, and both actions are present (SHOT-*). Cosmetic note for design review: the message sits tight against the buttons |

**Defect found and fixed.** `Views/TeacherAiStudio/PreparationOverflow.cshtml` threw `InvalidOperationException: The layout page '_OrbitLayout.cshtml' cannot find the section 'Head'`. Every overflow export returned **HTTP 500** instead of the overflow page (`logs/13-flag-on.log`: 4 failures).
- Fix: added the `Head` section and the workspace shell used by the sibling Draft view.
- Fix: removed the view's `dir`/`lang` override on `<main>`. That override took the direction from the **draft** language while the labels come from the **interface** language, so an Arabic draft viewed in the English UI would have shown English labels right-to-left. This contradicts the layout's localization contract.
- Re-run: 20/20 (`logs/14-flag-on-after-fix.log`). The pre-fix file is kept in `localized-templates/integration-baseline/PreparationOverflow.cshtml.before-acceptance` (sha256 `9a5f7bf2…`).

**40-document regression, re-run through the integrated path** (`regression40/REGRESSION40-MATRIX.csv`). The 23 control values of the 40 fixture DOCX files were recovered, with only the LRI/PDI marks the earlier exporter inserted removed. They were re-filled with `LocalizedPreparationTemplates.Fill`, the path the route uses: installed templates plus the Arabic notation runs.
- 40/40 have 23 unique controls.
- 40/40 have exact field content, compared ignoring whitespace and the injected marks.
- 0 isolate characters in the output.
- Route pagination verdict: 38 `Ready/1`, 2 `Overflow/2`.
- Word 365 and Windows LibreOffice 26.8.3.1 agree on **40/40**; the signature is on the last page in every file.
- 39/40 equal the prior matrix. **`candidate-en-long` changed from 2 pages to 1 page in both renderers**, with its fields verified identical. The prior 2 pages came from the unused `FillLocalized` exporter; the integrated exporter fits it on one page. This is a change, not a loss.
- The approved Ministry original (`56BBC128…`), the installed bilingual template (`8F5CB154…`) and the installed ar/en templates (`796bb49c…`, `48598c58…`) are byte-identical.

**Files changed in this run.**
- `Orbit.Web/Data/OrbitAuthentication.cs`: one additive allow-list pair.
- `Orbit.Web/Views/TeacherAiStudio/PreparationOverflow.cshtml`: the defect fix.
- `tests/LessonPrepAcceptanceFixture/`: new.
- This report and `acceptance-20261217/`.
- No production flag was enabled.
- The only database created or modified is the disposable acceptance catalog.
- No commit, merge, push, deployment or activation.

**Rollback of this run.**
- Revert the two lines groups in `OrbitAuthentication.cs`.
- Restore the overflow view from its baseline copy.
- Delete `tests/LessonPrepAcceptanceFixture/` and `acceptance-20261217/`.
- Remove the disposable catalog: `sqllocaldb stop ORBIT_LessonPrepAcceptance_20261217`, then `sqllocaldb delete ORBIT_LessonPrepAcceptance_20261217`.

## Changed files

- `Orbit.Web/Controllers/TeacherAiStudioController.cs`: the existing teacher-authorized export route checks persisted draft ownership through `studio.GetAsync`, then uses only `page.Draft.Language`. When `Orbit:TeacherStudio:PreparationTemplate:LocalizedExportEnabled` is false/missing, the existing localized export path continues without pagination verification. When enabled, the route fills that language's template, verifies pagination, and handles all outcomes. Overflow returns a localized view; its explicit all-pages action repeats the same authorized route and regenerates/verifies the same saved draft. It does not accept replacement document bytes or change the draft.
- `Orbit.Web/Ai/TeacherStudio/LessonPreparationPagination.cs`: DOCX package, 23-control contract, file size, PDF signature, landscape A4 geometry and page count checks. Each call uses a unique temporary root and LibreOffice profile. It applies a 60 second process timeout, kills timed-out process trees, distinguishes invalid input, unavailable renderer, conversion failure, ready and overflow, and attempts temporary cleanup.
- `Orbit.Web/Ai/AiServiceRegistration.cs`: singleton registration for the stateless checker.
- `Orbit.Web/Views/TeacherAiStudio/PreparationOverflow.cshtml`: Arabic RTL / English LTR overflow content and revise/download actions.
- `Orbit.Web/Resources/TeacherAiResource.resx` and `.en.resx`: translated overflow and safe renderer error messages.
- Candidate templates, harnesses, matrices, and reports under this directory remain isolated documentation/evidence. The installed template and approved original were not modified.

## Configuration

Activation requires explicit `Orbit:TeacherStudio:PreparationTemplate:LocalizedExportEnabled=true`; the missing key evaluates false. Existing per-language paths are `Orbit:TeacherStudio:PreparationTemplate:Paths:ar` and `:en`. Renderer configuration uses `Orbit:TeacherStudio:PreparationTemplate:Renderer:SofficePath` and `:PdfInfoPath`. The current checker has a fixed 60 second timeout and uses the system temp directory; configurable timeout and temp root are not yet implemented. Each request gets unique files and a separate LibreOffice user profile.

Runtime requires LibreOffice headless and Poppler `pdfinfo`, plus fonts used by the templates. Timeout is configurable through `Renderer:TimeoutSeconds` (valid 5–180 seconds, default 60); temporary storage through `Renderer:TemporaryDirectory`; per-call profiles remain isolated; process concurrency is capped at 2. No Microsoft Word automation is used. Repository search found no Dockerfile, compose file, deployment manifest, CI/CD pipeline, or hosting deployment description establishing the production OS or renderer availability. Production OS, installed tools/fonts, and licensing of the Arabic font therefore remain unknown; no environment assumptions are made. See [deployment prerequisites](PHASE2D-DEPLOYMENT-PREREQUISITES.md).

## Verification matrix

| Check | Result |
| --- | --- |
| Web Release build | PASS, 0 warnings / 0 errors |
| `AiIntegrationChecks` Release build | PASS, 0 warnings / 0 errors |
| Final 40 DOCX fixtures rendered in Word and Windows LibreOffice | PASS, 40/40 page-count agreement; 40/40 match previous Word counts |
| Expected pagination distribution | PASS, 37 one-page; 3 deliberate two-page cases |
| OOXML validation | PASS, original plus both localized templates: 0 errors |
| 23 unique controls | PASS in both templates; fixture exports retain contract |
| Field preservation | PASS, 36 core cases have 0 differences after stripping exporter-inserted LRI/PDI; four mixed-script cases regenerated |
| Arabic notation / English punctuation | PASS in focused Word and LibreOffice visual evidence from Phase 2C |
| Pagination service outcome states | PASS focused harness: ready Arabic/English; overflow Arabic/English; malformed DOCX invalid; absent renderer unavailable |
| Timeout/temp configuration and concurrency ceiling | PASS executed 2026-12-17: forced 5 s timeout, concurrent cleanup, cap of 2 |
| Feature flag disabled / rollback route behavior | PASS (HTTP, 2026-12-17) |
| Authorized Arabic/English endpoint downloads | PASS (HTTP, 2026-12-17) |
| Unauthorized and cross-teacher access | PASS (HTTP, 2026-12-17) |
| Persisted-language selection through route | PASS (HTTP, 2026-12-17) |
| Missing-template endpoint behavior | PASS (HTTP, flag on and off, 2026-12-17) |
| Renderer timeout / process failure | PASS (HTTP, stub renderers, 2026-12-17) |
| Concurrent exports and cleanup under concurrency | PASS (8 concurrent HTTP exports, 2026-12-17) |
| Credit accounting / repeated endpoint download | PASS on the real ledger with the credit-aware policy on (2026-12-17) |
| Overflow UX screenshots / responsive visual review | PASS after fixing an HTTP 500 defect (8 screenshots, 2026-12-17) |
| Database migrations | None added or run |

Detailed fixture measurements: [Phase 2C matrix](PHASE2C-RECHECK-MATRIX.csv), [40 case backend matrix](ISOLATED-BACKEND-VALIDATION-MATRIX.csv), and [pagination results](isolated-export-validation/pagination-matrix.csv). The latter screenshots/previews were made in the isolated renderer work and do not constitute screenshots of the live authenticated overflow route.

## Security and user data

The existing `[Authorize(Roles="Teacher")]` controller and `studio.GetAsync(who,id)` owner/school checks remain before export. The multi-page action supplies only a boolean confirmation; it does not skip draft loading, language resolution, template validation, DOCX validation, or renderer pagination. No teacher text is rewritten or truncated. A failed check or repeated download calls no generation/credit method. These are code-path observations; endpoint behavior still requires HTTP integration verification.

Safe user-facing responses are localized for overflow, unavailable verification, invalid content and export failure. Internal exception details and filesystem paths are not included in those messages. The overflow page declares language and text direction and uses semantic heading/description relationships and labeled actions. Responsive/accessibility screenshots have not been captured.

## Activation and rollback

Keep the flag absent or `false` to retain the current route behavior. Activation requires setting the flag true only after deploying both localized template files, LibreOffice, Poppler, and compatible licensed fonts, then passing HTTP authorization/ownership tests and route concurrency/timeout tests. Rollback is setting the flag false; no database rollback is needed. Neither activation nor deployment occurred.

## Remaining blockers

1. ~~Provision a disposable authenticated HTTP integration fixture~~ Done 2026-12-17 (73/73).
2. ~~Capture live overflow screenshots~~ Done 2026-12-17; design review of the captured screenshots still open (spacing between message and buttons).
3. ~~Test renderer timeout, process failure, concurrent load, and cleanup~~ Done 2026-12-17 (configuration keys already existed). Production-scale load was not tested.
4. Confirm production host OS, LibreOffice/Poppler installation and versions, font package and redistribution terms. Real Poppler `pdfinfo` has not been exercised anywhere yet (a stand-in was used); Linux rendering remains untested.
5. Decide the expected behavior for a renderer geometry mismatch and ensure it is reported as verification failure rather than generic export error.

No production flag was enabled. No database was modified. The original Ministry and installed template hashes remain unchanged from the prior report. No commit, merge, push, or deployment was performed.
