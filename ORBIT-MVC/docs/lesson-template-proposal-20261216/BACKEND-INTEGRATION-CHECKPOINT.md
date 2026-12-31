# Lesson Planner backend integration checkpoint

## Phase 1 completed locally

- Installed the byte-identical approved optimized candidate at `Orbit.Web/App_Data/lesson-templates/lesson-preparation.docx`. The approved single-page original remains in this directory as the reference; the previously installed seven-page file was copied to `legacy-installed-before-optimized.docx` as an additional rollback asset.
- The installed DOCX is recognized as `Ready`. The candidate retains 22 previously tagged controls and adds `orbit.Reflection` (23 total); both native tables remain.
- Preparation generation now requests ten educational sections. The service appends an empty reflection that only the teacher may edit. Empty reflection passes draft validation and is not required for DOCX filling. Server-side section regeneration rejects reflection. The four durations remain deterministic and teacher-editable. The source-grounding instructions were not relaxed.
- Release builds of `Orbit.Web` and `AiIntegrationChecks` passed with zero warnings and errors. A deterministic parser check read ten model sections and accepted empty reflection. The earlier Word 365 candidate fixtures remain the Word pagination baseline: blank, short, typical physics, and dense Arabic/English all one page; exceptionally long English two pages.

## Renderer evaluation and gate

| Candidate | RTL / LTR and native tables | Windows / Linux | License and cost | Operational considerations | Current evidence |
| --- | --- | --- | --- | --- | --- |
| Microsoft Word COM | Reference baseline on Windows | Windows desktop only | Office license | Unsuitable as server dependency | Used only for verification; prohibited in production. |
| LibreOffice headless | Supports DOCX to PDF; exact Word fidelity on this template unmeasured | Both | MPL 2.0, no paid dependency | Requires installed executable, matching Arabic/Latin fonts, isolated profiles, process limits, timeouts, and temporary-file cleanup | Not installed here; no Arabic/English fixture comparison or concurrency/latency data. |
| ONLYOFFICE Docs conversion | DOCX/PDF conversion API; exact Word fidelity on this template unmeasured | Server deployment | AGPL community or commercial licensing, subject to product/legal decision | Separate document service and resource budget | Not installed; commercial integration may require paid license. |
| Open XML SDK or PDF parser alone | Reads structure or existing PDF but does not paginate DOCX | Both | Existing dependencies | Cannot establish page count | Not a valid pagination renderer. |

LibreOffice documents headless PDF conversion and separate user profiles; its license is MPL 2.0. ONLYOFFICE documents a conversion API and its Community Edition license conditions. These facts do not establish parity with Microsoft Word for the Ministry template.

Primary sources: https://help.libreoffice.org/latest/en-US/text/shared/guide/pdf_params.html ; https://help.libreoffice.org/latest/ta/text/shared/guide/start_parameters.html ; https://www.libreoffice.org/licenses/ ; https://api.onlyoffice.com/docs/docs-api/get-started/how-it-works/converting-and-downloading-file ; https://helpcenter.onlyoffice.com/docs/installation/community/faq

**Phase 2 gate is blocked:** neither `soffice` nor an ONLYOFFICE renderer exists in this environment. No supported renderer has been measured against the Word 365 Arabic and English fixtures. Therefore no pagination service or overflow endpoint was selected, and no single-page production guarantee is claimed. Before selecting one, install/evaluate it in isolation, match fonts, compare every frozen fixture to Word for page count and page image, then measure latency, memory, and parallel requests. If parity fails, report the discrepancy instead of returning a false Ready result.

## Pending backend and Codex UI handoff

The current export endpoint still returns DOCX bytes directly. A future contract must distinguish `Ready`, `Overflow`, `VerificationUnavailable`, `InvalidContent`, and `ExportFailure`. Overflow may name fields only when supported by measurements; it must preserve the saved draft and offer any concise revision as a proposal, not an automatic edit. Explicit teacher approval must be followed by the existing validation and another pagination check. Pagination checks consume no AI credits; actual AI-assisted revision remains subject to the current credit policy. Ownership and authorization checks must remain on every request. Codex should attach the modal-first teacher review UI only after this backend contract is implemented.

No Phase 3 or Phase 4 endpoint/workflow results are claimed. No commit, merge, push, production AI switch, or payment setting was changed.
