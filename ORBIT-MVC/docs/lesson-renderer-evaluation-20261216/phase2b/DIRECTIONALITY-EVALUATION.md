# Phase 2B DOCX directionality evaluation

**Decision: FAIL for the complete acceptance gate.** The disposable correction eliminates leading English punctuation in the lesson-stage cells and learning outcomes, and preserves pagination, but longer English values inline with Arabic labels (prior learning and teacher reflection) still wrap with punctuation at the start of the next line. This occurs in LibreOffice and, for reflection, Microsoft Word. No approved or installed template, exporter, application code, AI configuration, or database was changed.

## Exact cause observed in the DOCX

The Ministry tables use `w:bidiVisual` to retain RTL column order. In the affected English-only stage-action content controls, `w:sdtPr/w:rPr/w:rtl` is on, and the paragraph's default `w:pPr/w:rPr/w:rtl` is on. The inserted English `w:r` had no explicit LTR property or English language metadata. Neutral punctuation therefore inherited an RTL context and could appear at the beginning of a wrapped line in LibreOffice. The table and cell direction were not changed.

The top prior-learning field and the self-reflection field are different: each is a run-level content control inside one paragraph that also contains an Arabic label. Applying LTR properties to the English run, and even `w:pPr/w:bidi w:val="0"` to that mixed paragraph, did not reliably keep a terminal period at the end of a wrapped English line. An inline mixed-script paragraph has no robust separate LTR line box in this layout. The reflection fixture shows the displaced period in both viewers. This is a structural limit of the existing bilingual line, not a missing page-count setting.

## Disposable XML experiments

For an English-only content control, the combined experiment adds `w:pPr/w:bidi w:val="0"` and `w:pPr/w:jc w:val="left"` to a value-cell paragraph; it sets `w:rtl w:val="0"` in the content-control and value-run properties and `w:lang w:val="en-US" w:bidi="en-US"` on the value run. Arabic values are left unchanged. English run-level values beside Arabic labels receive explicit LTR run properties, but the parent label paragraph retains its original structure. No text was reversed, punctuation moved, or invisible character inserted.

| Experiment | Stage cells | Outcomes | Mixed label lines |
| --- | --- | --- | --- |
| Original | Leading English periods in LibreOffice | Leading period can occur | Prior learning/reflection can wrap badly |
| Run LTR only | Still fails | Still fails | Still fails |
| Paragraph LTR only | Improves stage cells | Word outcome punctuation regresses | Still fails |
| Paragraph + run LTR | Stage cells correct in Word and LibreOffice | Correct in both | Prior learning/reflection still fail on wrapping |

The XML insertion order was corrected and checked with `OpenXmlValidator`: representative source and corrected DOCX files each have the same 12 pre-existing `tblLook` validation findings, with **no new** findings from the direction properties. Both Word and LibreOffice opened and rendered the corrected files. The original table direction, bilingual labels, two native tables, and 23 content controls remained.

## Regression

The combined XML correction was applied to **disposable copies** of all 16 frozen fixtures and two new scientific stress fixtures. Word and LibreOffice agreed on page count in **18/18** corrected cases. Word's page count did not regress in any of the original 16: all agreed one-page cases stayed one page and the known exceptionally long English fixture stayed two pages. The signature remained on page one for one-page cases and on page two for the known overflow.

The added English stress text tested `-2.50 m/s`, `(Δt = 1.2 × 10⁻³ s)`, `E = 2.5 × 10³ J`, and `2.5 kJ`, with a terminal period. Word and LibreOffice both displayed the value and units legibly in the corrected stage cell. The Arabic stress text contained the same scientific notation and English SI units within an Arabic sentence; it remained RTL and legible in both. Stage-table borders and dimensions remained intact in the inspected comparisons. No clipping or truncation was observed. The failure is the remaining neutral-punctuation order in mixed-label paragraphs. The complete page-count matrix is `bidi-v3-regression.csv`.

Before-and-after evidence: the Phase 2A `candidate-en-physics1-side-by-side.png` shows the original LibreOffice punctuation defect; this directory's file with the same name shows the corrected stage cells. `candidate-en-reflection-side-by-side.png` records the residual failure. `candidate-en-bidi-stress-side-by-side.png` and `candidate-ar-bidi-stress-side-by-side.png` show scientific notation and mixed-language behavior. In each comparison, Word is left and LibreOffice is right.

## Next decision

Do not apply the XML correction to production assets yet. The smallest follow-up experiment is a disposable layout variant that gives long English values such as prior learning and reflection their own paragraph within the existing field area while retaining every Arabic/English label, content-control identifier, table, and signature. It must be measured against Word and LibreOffice across the same fixtures. This would require approval before any change to the approved template or exporter. If the Ministry layout cannot accommodate that separation, evaluate another renderer only after reporting the measured trade-off. No renderer is approved for production by this result.

## Proposed bounded renderer architecture, not implemented

- Keep DOCX creation and pagination in separate services. Validate the DOCX ZIP/OOXML structure, size, control set, and safe resource relationships before queuing it. LibreOffice's exit code and PDF existence are insufficient: in Phase 2A it produced PDFs for malformed and zero-byte `.docx` inputs.
- Use a bounded queue and a small configured worker pool, with one isolated LibreOffice profile per worker and one job per worker. Reject or defer excess jobs with teacher-facing retry feedback. Avoid unbounded process-per-request launches. A warm worker may reuse its profile, but benchmark whether persistent-process reuse affects fidelity or isolation before adopting it.
- Tie a pagination result cache to a hash of the exact DOCX bytes plus template version, renderer version, font set, and conversion options. Scope cache access to the same authorized teacher; do not expose document-derived data across schools. Set a short retention period and encrypt sensitive temporary artifacts where supported.
- Give each job a wall-clock deadline, process-tree termination, memory/CPU limits, and a unique temporary directory. Verify PDF signature, page count, A4 dimensions, and expected nonempty content; clean temporary files on success, error, cancellation, and timeout. Log status and timings without lesson text or credentials.
- Stage the worker count and queue limits using target-server measurements. The earlier laptop run observed about 441 MB for one isolated conversion and 4.34 GB for ten simultaneous conversions; these values are **not** a production capacity estimate. Linux needs a separate font-license and visual-parity gate.
