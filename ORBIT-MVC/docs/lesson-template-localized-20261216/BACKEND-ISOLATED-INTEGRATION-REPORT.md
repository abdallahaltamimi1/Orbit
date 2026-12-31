# Localized lesson preparation: isolated backend integration

**Decision: PASS for isolated Windows Phase 2C verification; production activation awaits approval.** The localized path is not called by the production controller and the installed template remains unchanged. The production operating system and renderer configuration have not been confirmed.

> **Phase 2C update (2026-12-16):** Linux/WSL work is suspended by user instruction and is not a gate until the deployment environment is confirmed. An inactive renderer-backed pagination checker now returns `Ready`, `Overflow`, `VerificationUnavailable`, `InvalidContent`, or `ExportFailure`. Windows pagination, schema, and builds were rerun. Production routing remains inactive; see the final gate below.

## Scope and root cause

The approved Arabic template has an RTL paragraph and cell. The exporter previously inserted Arabic prose plus Latin mathematical notation into one RTL run. When the mathematical span wrapped, neutral sentence punctuation could appear in the wrong visual position in Word or LibreOffice. Splitting that span into an LTR run fixed Word only. Isolated Unicode LRI/PDI directional isolates around Latin/scientific spans fixed the observed Word and Windows LibreOffice cases without reversing text or changing scientific values. These controls are added only to the output DOCX; the saved draft is unchanged. After removing exporter-added isolates, all tagged field values match their source values exactly.

## Changes and contract

- `Orbit.Web/Ai/TeacherStudio/LessonPreparationTemplate.cs`: added `FillLocalized(values, language)` in the existing shared engine. It accepts only `ar` or `en`, selects the matching candidate path via `Orbit:TeacherStudio:PreparationTemplate:Localized:ArPath` or `:EnPath`, rejects missing or incorrect templates, and does not fall back to the opposite language. The existing `Fill(values, bool)` and its installed template path remain in use by the controller.
- `lesson-preparation-ar.docx` and `lesson-preparation-en.docx`: uninstalled candidate assets. Corrected invalid OOXML property ordering and removed redundant, invalid legacy `tblLook` attributes while retaining the table-look value. Both expose exactly 23 unique shared content-control tags and two native editable tables. The original reference and both final candidates now have **zero** OpenXML validator errors.
- `Orbit.Web/Ai/TeacherStudio/LessonPreparationPagination.cs`: inactive, configuration-driven checker. Validates DOCX packaging, renders with an isolated LibreOffice profile, checks PDF signature, A4 landscape geometry and page count with `pdfinfo`, and cleans up its temporary directory. It returns `Overflow` for more than one page and never modifies or truncates the input. Missing executables return `VerificationUnavailable`; invalid DOCX returns `InvalidContent`. Conversion failures return `ExportFailure`.
- `verification-harness/`: disposable fixture generation and inspection source. No production test suite or database was changed.

Draft language is already persisted by `TeacherAiDraft.Language`; the page defaults to current UI language and accepts an explicit teacher choice. Export must later select from the **saved draft language**, never infer it from content or a subsequent UI language change. Reflection remains optional, teacher-owned, and must not be generated automatically.

The source and installed rollback assets are unchanged: original reference SHA-256 `56BBC1287AA0520EE0EFD4F9FFABD326605F1A4A8927D2D363FF01213C6B7EDE`; installed template SHA-256 `8F5CB154DA2150DA3FE8059AF35D432EF90E19C41F98951BF00296EE8C4D7B8E`. Final candidate hashes: Arabic `1C07F7986D88C0DB4E4604AEE8D0DEEE46859C8FAD2C62C21218E0BEB2878BC9`; English `095634704F343419DAA1F2963A5BAC6A42CA8978E0E773E1C4DAFEF8AA085A0A`.

## Measured verification

| Gate | Result |
| --- | --- |
| 18 deterministic, 16 recovered frozen, 2 math, 4 additional mixed-script fixtures | 40 exported DOCX files; 40/40 Word 365 and Windows LibreOffice 26.8.3.1 page counts matched |
| Realistic one-page fixtures | 37/40 one page in both renderers; three intentional long/overflow fixtures remained two pages |
| Frozen pagination replay | 16/16 matched previous page counts; 36 established cases had no page-count regression |
| Field integrity | 0 field-value differences across 36 core cases after removing exporter-added direction isolates |
| Content-control contract | 23 unique controls in each candidate and output; no missing or duplicate controls |
| Signature | Present on page 1 in all one-page fixtures |
| Editability | Word 365 opened and edited both final candidates; two native tables retained |
| Invalid language / missing matching template | Rejected; no cross-language fallback |
| Release build | `Orbit.Web` and `AiIntegrationChecks` built with zero errors and zero warnings |
| Linux LibreOffice | Not run; no WSL distribution or container runtime is available |

Detailed per-case results are in `ISOLATED-BACKEND-VALIDATION-MATRIX.csv` and `isolated-export-validation/pagination-matrix.csv`. Populated Arabic and English DOCX and Word/LibreOffice PDF evidence are in `isolated-export-validation/`. The Windows visual review found readable mathematical notation, punctuation, table borders, reflection, and signature placement in focused samples. The table above does not establish Linux font or rendering parity.

### Phase 2C recheck

After final candidate schema cleanup, the 36 established cases were re-exported with zero normalized field-value differences; unsupported language and opposite-language fallback remained blocked. Four additional mixed-script cases were regenerated. Microsoft Word and Windows LibreOffice converted all 40 current DOCX files again. `PHASE2C-RECHECK-MATRIX.csv` records **40/40 matching page counts** and **40/40 matches with prior Word pagination**: 37 one-page documents and three deliberate two-page documents (`candidate-en-long`, `sample-ar-overflow`, `sample-en-overflow`). The original Ministry reference, Arabic candidate, and English candidate each report zero OpenXML validator errors. The focused pagination service returned `Ready/1` for typical Arabic and English, `Overflow/2` for deliberate Arabic and English overflow, `InvalidContent` for malformed input, and `VerificationUnavailable` when renderer paths were absent. Both `Orbit.Web` and `AiIntegrationChecks` Release builds passed with zero build warnings and errors. NuGet emitted an existing `NU1902` advisory while running disposable harness projects; no dependency was upgraded.

## Production blockers and handoff

Linux/WSL setup is suspended under the Phase 2C instruction. Production deployment OS is unconfirmed, so Linux parity is a future environment-specific check rather than the current mandatory gate. No Linux rendering claim is made. The earlier escalated WSL request was rejected by the automatic approval layer because its policy is `Never`; no system installation occurred. If Linux is selected, pin the LibreOffice version and a legally distributable Arabic font, then repeat rendering and visual review there.

The inactive pagination checker provides the state contract but is not yet connected to export routing. Actual rendering, not character count, decides fit. It deliberately does not claim field-level attribution from page count alone. An overflow response preserves the draft and asks for review; a future optional concise revision requires teacher approval and revalidation. Repeated checks must not consume AI generation credits. No truncation, font shrinking, or scientific validation relaxation is allowed. Without a configured renderer, the checker returns `VerificationUnavailable`, never a successful one-page assertion.

The full `AiIntegrationChecks` execution was not run: its fixture setup recreates a named LocalDB catalog that may be in concurrent use. The focused disposable export and pagination harnesses and both Release builds ran without database writes. **Final approval gate:** decide deployment renderer configuration and authorize production route wiring, overflow UX, and installation of the localized candidates. Production activation remains blocked until those steps are approved and verified. No commit, merge, or push was made.
