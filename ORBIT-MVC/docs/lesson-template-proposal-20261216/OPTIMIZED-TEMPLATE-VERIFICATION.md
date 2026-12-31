# Ministry lesson preparation template candidate

The approved extracted page remains unchanged (SHA-256 `56BBC1287AA0520EE0EFD4F9FFABD326605F1A4A8927D2D363FF01213C6B7EDE`). The optimized candidate is a separate copy of the extracted page after adding the existing ORBIT content-control identifiers. It is not installed. Its landscape A4 size remains 841.9 × 595.3 points. The original headings, labels, educational fields, stage table, self-reflection label, and signature paragraph remain present.

## Adjustments in the candidate

| Adjustment | Original | Candidate | Reason |
| --- | ---: | ---: | --- |
| Top margin | 28.35 pt | 24 pt | Reclaim 4.35 pt without changing page size. |
| Bottom margin | 28.35 pt | 22 pt | Keep the signature on page one within printable space. |
| Upper table horizontal cell padding | 5.4 pt each side | 3 pt each side | Increase usable text width. |
| Grade and section value cell | Seven narrow cells, first 33.4 pt | Merged value area across those cells | Avoid wrapping a normal grade and section into a tall column. Surrounding labels and table remain. |
| Lesson-stage minimum row height | 79.35 pt | 60 pt | Reclaim unused vertical space. The rule remains minimum height, so content can grow; it is not clipped by an exact row height. |
| Learning-outcome value font | 14 pt bold | 12 pt bold | Last-resort reduction for longer English text; heading font unchanged. |
| Reflection content control | Missing from extracted page | `orbit.Reflection` in the existing reflection paragraph | Make the candidate compatible with the corrected exporter while leaving the teacher-only field blank. |

No backend code, prompts, grounding, validation, or installed template were changed for this candidate. Fixtures were deterministic and used the existing `LessonPreparationTemplate.Fill` exporter.

## Microsoft Word verification

Word 365 repaginated each DOCX. All files measured 841.9 × 595.3 pt. The signature was checked by its text position, not inferred from PDF page count.

| Fixture | Arabic pages | English pages | Signature | Result |
| --- | ---: | ---: | --- | --- |
| Blank candidate | 1 | 1 | Page 1 | Pass |
| Short preparation | 1 | 1 | Page 1 | Pass |
| Typical physics lesson: work and energy | 1 | 1 | Page 1 | Pass |
| Typical physics lesson: speed and acceleration | 1 | 1 | Page 1 | Pass |
| Dense content with doubled prior learning, outcomes, and stage actions | 1 | 1 | Page 1 | Pass |
| Long grade/section plus repeated prior learning | 1 | 2 | English page 2 | Exception |

The typical and dense fixtures contain prior learning, learning outcomes, and all four teacher and learner stage actions. PDF previews were visually inspected; the typical samples show complete text, readable type, all stage rows, self-reflection, and signatures on page one. The stage rows grow when necessary rather than hiding overflow. The long English fixture is intentionally beyond the tested realistic range and remains a two-page limitation.

For exceptional overflow, the proposed policy is to detect the rendered page count and return an explicit “content exceeds one page” review state. The teacher can revise wording while preserving meaning, or request an explicitly approved continuation-page policy. Do not silently truncate or shrink content. A production page-count gate needs a supported rendering service; it is not implemented in this candidate.

## Artifacts

- `lesson-preparation-single-page.docx`: original approved extract, unchanged.
- `lesson-preparation-optimized-candidate.docx`: editable candidate for approval.
- `optimized-sample-ar.docx` and `optimized-sample-en.docx`: deterministic populated physics examples.
- Matching PDF and PNG files: print previews from Microsoft Word.
- `original-vs-optimized-ar.png`: side-by-side visual comparison.

The candidate is for review only. It has not replaced the installed template, and no commit, merge, or push was made.

## Final visual review and integration handoff

The Arabic and English populated PDFs were inspected at 180 dpi. Text is legible; Arabic runs flow right to left and English values read left to right within the Ministry's bilingual labels. The upper table and stage table borders remain continuous. The reflection and three signature labels are visible on page one. The page has 24 pt top, 22 pt bottom, and original 28.35 pt side margins; no content touches the printable page edge. English text next to Arabic labels retains the original bilingual label order.

The tagged extracted source has 22 content controls. The candidate retains all 22 and adds `orbit.Reflection` in the existing self-reflection paragraph, for 23 controls total. Both native Word tables remain. The untagged approved original remains the reference and rollback asset.

Claude backend integration handoff: the current `TeacherAiStudioController.ExportTemplateAsync` returns template bytes directly and has no overflow result contract. The backend owner should install the approved candidate only after approval, run deterministic export fixtures with the corrected exporter, and provide a deployment-compatible pagination result (page count and, where possible, contributing fields). A render engine must be validated against Microsoft Word on the frozen fixtures; the production server must not depend on Word COM. The export operation should stop with a safe overflow result instead of returning an unacceptable two-page file when the product requires one page. It must keep the saved teacher draft unchanged unless the teacher explicitly approves a suggested concise revision and the revised content passes the existing educational and source validation again.

Frontend handoff: when the backend supplies an overflow result, show it in an existing `o-modal` on the draft page. Name the affected fields in teacher-facing terms where available; present an editable concise suggestion; provide **Keep my text** and **Use revision** actions. The latter must require explicit teacher confirmation, save the approved revision through the authorized draft workflow, revalidate, and retry pagination before offering export. No new screen or technical identifier is needed. This UI is not wired yet because the backend result and approval endpoint do not exist in the current checkout.
