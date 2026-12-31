# Final validation of localized lesson preparation candidates

**Decision: FAIL for production integration at this checkpoint.** The Windows Word/LibreOffice evidence is strong, but Linux LibreOffice parity has not been measured. A focused Arabic paragraph containing mixed Latin mathematical notation also wraps sentence-final punctuation to the start of the next line. Neither candidate was installed.

## Targeted directionality investigation

The Arabic `orbit.PriorKnowledge` control is inline with its Arabic label. Its paragraph has `w:bidi=1`, its paragraph run defaults and content-control properties have `w:rtl`, and the corrected shared exporter writes the full field value as one `w:r` whose `w:rtl=1` and language is `ar-JO`. A Latin equation and its neutral trailing punctuation therefore inherit RTL context at a line boundary. This is **export insertion plus bidirectional line breaking**, not a change to the equation or a defect in table pagination. The template has no independent direction metadata for arbitrary Latin spans inside teacher content.

Disposable experiments kept the complete content-control value byte-for-byte and changed only OOXML direction properties. Separating the Latin scientific span into an explicit LTR run fixed the visible terminal punctuation in Word, but LibreOffice still placed it at the beginning of the next line. Wrapping that run in `w:dir ltr` or changing the content-control run default also failed in LibreOffice. Changing the entire paragraph to LTR disrupted Arabic reading order. None is a safe cross-renderer template-only correction. The unchanged candidates remain the final candidates pending a generalized, model-independent mixed-script insertion strategy from the backend owner and another Word/LibreOffice validation pass. No manual line breaks, invisible characters, changed values, or font reductions were used.

Before/after files are in `directionality-diagnostics/`; the original focused fixture is `sample-ar-bidi-math.docx`. `FINAL-VALIDATION-MATRIX.csv` combines the 18 deterministic cases, 16 recovered frozen cases, and two focused mathematical cases.

## Candidates and invariants

| Check | Arabic | English |
| --- | --- | --- |
| Static label language | Arabic only | English only |
| Direction | RTL paragraphs and RTL visual tables | LTR paragraphs and LTR visual tables |
| Word content controls | 23 unique | 23 unique |
| Native editable tables | 2 | 2 |
| Word page setup | Landscape A4, 841.9 × 595.3 pt | Same |
| Word editing check | `orbit.Topic` edited and saved in disposable copy | Same |

The 23 controls are identical in both: `orbit.Subject`, `orbit.UnitTitle`, `orbit.Topic`, `orbit.PeriodCount`, `orbit.PriorKnowledge`, `orbit.GradeSection`, `orbit.Outcomes`, `orbit.AttendanceSummary`, `orbit.PeriodOrder`, `orbit.DeliveryDate`, `orbit.EngagementTeacher`, `orbit.EngagementLearner`, `orbit.EngagementDuration`, `orbit.ExplanationTeacher`, `orbit.ExplanationLearner`, `orbit.ExplanationDuration`, `orbit.ElaborationTeacher`, `orbit.ElaborationLearner`, `orbit.ElaborationDuration`, `orbit.ClosingTeacher`, `orbit.ClosingLearner`, `orbit.ClosingDuration`, and `orbit.Reflection`. There are no missing or duplicate identifiers. The optional reflection and all signature areas remain.

The original approved Ministry reference is unchanged (SHA-256 `56BBC1287AA0520EE0EFD4F9FFABD326605F1A4A8927D2D363FF01213C6B7EDE`). The English candidate is a localized adaptation, not an officially issued English Ministry document.

## Windows renderer evidence

The 18 deterministic fixtures were rendered in Word 365 and LibreOffice 26.8.3.1 on Windows. `pagination-matrix.csv` lists every case. The 16 realistic cases are one page in both; deliberate Arabic and English overflow cases are two pages in both. All PDFs are landscape A4. Visual contact sheets of all 18 Word and LibreOffice first pages were reviewed, with individual high-resolution review of typical and mathematical-symbol pages. Dense content, reflection, and signatures remain visible; neither table border nor the page edge clips the realistic cases. Fonts were not reduced to fit.

| Case per language | Word | LibreOffice | Visual result |
| --- | ---: | ---: | --- |
| Blank, short, typical, dense | 1 each | 1 each | Tables, fields, reflection and signature visible |
| Long grade, long prior learning, teacher reflection | 1 each | 1 each | Wrapping remains within the page |
| Scientific symbols | 1 | 1 | Decimal, negative value, `Δx/Δt`, `10²`, and SI units visible |
| Deliberate overflow | 2 | 2 | Detected; must be rejected or reviewed by an eventual export gate |

Two additional focused fixtures test parentheses, `½`, `1/3`, `−2.5`, `3.0 × 10²`, `m/s²`, and `f(x)`. Both render on one page in both Windows renderers. The English order is readable. In Arabic, a line break leaves the sentence-final period before `(m/s²)` visually at the start of the next line in both renderers. The DOCX field text is unchanged, but this mixed-script visual case needs a generalized directionality resolution and another verification pass before production approval.

## Recovered frozen fixtures

All 16 original Phase 2 Windows DOCX fixtures were recovered from `C:\Users\user\AppData\Local\Temp\orbit-libreoffice-eval-20261216\fixtures`. They are valid DOCX files. Their 23 tagged field values were reinserted into the localized candidates with the corrected shared exporter. An XML comparison found **zero field-value differences** between each source and replayed document. The resulting `frozen-replay/pagination-matrix.csv` shows 16/16 Word/LibreOffice page-count matches: 15 one-page cases and the known two-page English long case. This is an exact **field-value replay**, not a byte-identical replay of the former mixed-language template, since the template intentionally changed.

## Linux gate

No Linux distribution is registered through WSL on this machine, and neither Docker nor Podman is available. The repository has no Dockerfile or compose configuration, and no production pagination renderer is configured: the application still exports DOCX directly. Thus there is no specified production LibreOffice version or pinned font package to validate. LibreOffice was not run on Linux. Windows LibreOffice results cannot establish Linux font, RTL, table, or pagination parity. To resolve this gate, provision a disposable WSL2 distribution or Linux container host, pin the production LibreOffice package and legally deployable fonts, render the same 36 fixtures, and compare page images and metrics with the Word and Windows LibreOffice baselines. This is a required acceptance gate and is the primary reason for the FAIL decision.

## Remaining work before integration

1. Run the same localized DOCX files in an isolated Linux LibreOffice environment with pinned LibreOffice and Arabic/Latin fonts. Compare page counts and high-resolution page images against the Word reference; inspect the notation and signatures.
2. Resolve or explicitly accept the Arabic mixed-script punctuation line-wrap behavior using a general, model-independent rule. Do not reverse strings or insert ad hoc invisible characters.
3. Verify the eventual deployment font package and license, and rerun the frozen and deterministic suites after any template change.

No backend, installed template, production renderer, AI, database, or frontend files were changed. No commit, merge, or push occurred.
