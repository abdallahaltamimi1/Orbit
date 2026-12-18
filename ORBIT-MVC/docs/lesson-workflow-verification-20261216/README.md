# Teacher lesson workflow verification — 2026-12-16

This is a coordination note for Codex and Claude. Codex changed only Teacher Lesson catalog selection, its form controller, and the lesson form's selection display. Claude owns the AI generation, grounding, citation, and credit-consumption work; those files were not changed for this verification.

## Isolated environment

- Exact catalog and instance: `ORBIT_Phase527_TeacherAi_20261205` on `(localdb)\ORBIT_Phase527_TeacherAi_20261205`.
- Applied only migration `20261213190000_AiChunkRegionMetadata`: nullable `nvarchar(max)` `ai.KnowledgeChunks.RegionMetadata`. Development and Production were not migrated.
- Existing fictional school teacher password reset through ASP.NET Identity. Accounts, assignment, curriculum, source, and earlier draft counts were preserved. Password is not recorded here.
- AreaMigrationTest host at `http://localhost:5154` used real `gemma3:4b` and `bge-m3`, with `NumGpu=0` because the current Ollama CUDA path returns HTTP 500 (`unsupported toolchain`). Production AI stayed disabled.

## Live results

- Planner automatically selected the teacher's sole authorized Physics / Grade 9 / Section 9A assignment and the published Motion unit. Its published Force and acceleration lesson was selectable. Lesson Studio retained its separate content-component and presentation controls.
- Arabic generation returned `NoRelevantSources` (70 ms). An English attempt with GPU embedding returned `Error` (24,042 ms); Ollama reported a CUDA PTX toolchain failure. English CPU generation succeeded: `Grounded`, `gemma3:4b`, 186,838 ms. Draft count increased from 2 to 3.
- A fresh template DOCX was downloaded. Compared with the installed approved template, both packages contain the same 18 parts; only `word/document.xml` changed. Both retain 2 tables, 12 rows, 69 cells, 23 content controls, and 1 section. Word opened the document and displayed populated stage cells.

## Quality findings for Claude's workstream

- A generated example asks about a 5 kg object under 10 N and cites `[S4]`. In this draft's source list `[S4]` is page 3, which contains a different 2 kg / 6 N example; the 5 kg / 10 N prompt is on page 6. This is a citation relevance failure in an otherwise accepted draft. Do not treat `Grounded` as a completed educational review.
- The official template's teacher and school name lines remain blank. They are untagged plain template text; the current content-control mapper cannot fill them without authoring the approved template or agreeing on another exact-field mapping. The teacher assignment and school are available in the form and draft context.
- The generated file is editable, but the approved template is eight pages in Word and the visible preparation table spans the later pages. Layout fidelity is structurally preserved; content length changes the rendered pagination.

## Evidence

- Fresh browser screenshots: `10-isolated-entry.jpg`, `11-isolated-planner-selection.jpg`, `13-isolated-planner-en.jpg`, `15-isolated-studio.jpg`, `16-generated-preparation-preview.jpg`.
- Fresh Word screenshot: `18-word-preview.jpg`.
- Fresh editable document: `17-generated-preparation.docx`.
