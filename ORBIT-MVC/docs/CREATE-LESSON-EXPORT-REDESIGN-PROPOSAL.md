# Create Lesson export redesign — findings and proposed architecture (2026-12-13)

> The colours named below (Aqua & Teal) are retired. Exports use the approved Aqua Horizon values in `OrbitDeckTheme.cs`.

**Status: proposal only. Nothing in this document has been implemented.** Per the owner's instruction, the
architecture and visual previews below are presented for approval before any code changes.

**Scope boundary, stated up front:** Create Lesson's own export code
(`Orbit.Web/Ai/TeacherStudio/TeacherStudioExport.cs`) is entirely separate from Prepare Lesson's official
Word template path (`LessonPreparationTemplate.cs`), which this proposal does not touch. Codex owns AI
accuracy, retrieval, source extraction and reasoning (`Orbit.Ai`, the RAG engine, `TeacherLessonOptions`'
prompt text); this proposal does not change any of that. Every item below is scoped to the **export and
presentation layer** — turning the model's existing, already-grounded output into a better-looking document
— except where a finding genuinely requires an AI-side change, which is called out explicitly as a
coordination item rather than something this proposal does on its own.

## What was inspected

The two files actually downloaded from a teacher's real Create Lesson run — "وحدات القياس" (Units of
Measurement), Grade 9 Physics, 45 min, custom (teacher-typed) lesson:
- `Downloads/orbit-lesson-168e39be83f24f6a97f20618c97e8804.pptx` (10 slides)
- `Downloads/orbit-lesson-168e39be83f24f6a97f20618c97e8804.docx`

Both were unzipped and read at the raw OOXML level (not just visually), against
`Orbit.Web/Ai/TeacherStudio/TeacherStudioExport.cs`, which generates both files from the same
`TeacherStudioPage` the on-screen Draft view renders — so preview and export already share one source of
truth (see finding 10).

## Findings against the 11 criteria

| # | Criterion | Verdict | Evidence |
|---|---|---|---|
| 1 | Professional PPT design | **Fails** | No slide master styling beyond flat text boxes; no images; slide 5 is an unbroken wall of text (see 9) |
| 2 | Professional Word document | **Fails** | `document.xml` has no `styles.xml`, no headings (`w:pStyle` never used — just bold+size runs), no page numbers, no title page |
| 3 | ORBIT Aqua & Teal branding | **Fails** | Theme is literally named `"ORBIT"` in code but hardcodes the **retired** Emerald/cyan hex values (`10B981`, `22D3EE`, `A7F3D0`, `0E7490`, `6D28D9` — exactly the palette `tests/design-palette-scan.cjs` already forbids everywhere else). This file was simply missed by that scan, which only checks `.css`/`.cshtml`/`.js`, not `.cs`. |
| 4 | Arabic/English localization | **Partial** | Body content is correctly in the response language (Arabic here); but every section **heading** ("Objectives", "Concepts", "Examples"...) is always the literal English contract key, in both languages, in both the on-screen preview and the export |
| 5 | RTL/LTR formatting | **Mostly works** | `w:bidi`/`w:rtl` are correctly set throughout the `.docx`; RTL paragraph direction is handled at the XML level. No bug found here beyond the general lack of real styling |
| 6 | Equations, units, superscripts, fractions | **Fails** | No `vertAlign`/superscript run anywhere in either file. The cylinder-volume example literally renders `V = πrh` — the exponent on `r²` is simply gone, because the export has no notion of superscript text at all (plain runs only) |
| 7 | Real tables and diagrams | **Fails** | The one real table in the whole deck is the mechanical "section # → heading" outline (slide 2). Everywhere the lesson content calls for a table or diagram, the model is instructed to write a **text description** of one instead ("Illustrations: 1. a graph showing... 2. a table of SI units... 3. a picture of...") — by design, in the prompt (`TeacherLessonOptions.cs:181`: "describe them in words; do not include links or images"), because the export has no structured way to receive and render a real table or diagram. This is the single highest-impact gap. |
| 8 | Clear citation/source presentation | **Partial** | In-text `[S1]`/`[S2]` markers are consistent and genuine; but the "Sources" slide/section lists the cited sources **without their S-numbers**, so a reader cannot be certain which listed source is S1 vs S2 without re-deriving the order |
| 9 | Slide content density | **Fails** | `SplitForSlides()` chops text mechanically every 850 characters or 18 lines, with no awareness of bullets, sentence boundaries or topic breaks. The result (slide 5 above) crams three unrelated paragraphs plus an "Illustrations" list onto one slide |
| 10 | Preview/export consistency | **Already holds** | Both the Draft view and the export read the same `TeacherStudioPage`/`TeacherStudioSection` list — there is one source of truth today, and the redesign should keep it that way |
| 11 | Teacher review before export | **Already holds** | Create Lesson uses the same generic save/edit path as Prepare (`TeacherAiStudioController.Save`) — every section is editable before any export link is used |

## Root cause, in one sentence

`TeacherStudioExport.cs` builds the `.docx`/`.pptx` with hand-written, minimal OpenXML (flat text runs, one
mechanical text-splitter, a hardcoded stale color theme) because it predates the Aqua & Teal rebrand and was
never asked to do more than "get readable text into an Office file." It was never revisited, unlike the web
UI and Prepare's template path.

## Proposed architecture (for approval)

Keep the same **data flow** (one `TeacherStudioPage` feeds the preview and both exports) and the same
**workflow separation** (Create Lesson's export stays its own code path, independent from Prepare's
template-fill path — this proposal does not merge them). Inside `TeacherStudioExport.cs`:

1. **Branding**: replace the hardcoded theme hex values with the current `orbit-tokens.css` Aqua & Teal
   palette (`#4FA3A5` primary, `#85CED1` accent, `#DCE8EB` light background, `#121A24` deep navy), read from
   one small shared constants file so the web app and the export can never drift apart again. Add the
   `.cs` export file to (or alongside) `tests/design-palette-scan.cjs`'s coverage so a future regression is
   caught automatically.
2. **Document structure**: introduce real Word heading styles (`Heading1`/`Heading2`) and a lightweight
   PowerPoint slide master with the ORBIT mark, instead of ad-hoc bold+size runs.
3. **Localized headings**: `TeacherStudioSection` already carries a stable, language-independent `Key`
   (`"Objectives"`, `"Concepts"`, ...) separate from the model's own `Heading` text — this is the existing
   parsing contract Codex relies on and this proposal does not touch it. Add a small resource-backed label
   table (same `IStringLocalizer` pattern already used elsewhere, e.g. `TeacherAiResource`) that maps each
   `Key` to a localized display heading, and use that label for display in both the Draft view and the
   export, leaving the model's own parsed `Heading`/`Body` text completely untouched. Pure export/view-layer
   change; no AI/parsing contract change.
4. **Real tables for structured content**: add a small, conservative parser (export-layer only) that
   recognizes an already-present, simple structured pattern in section text — a line like
   `"Illustrations:"` followed by a numbered list, or a short run of `"label: value"` lines — and renders it
   as an actual Word/PowerPoint table instead of a paragraph. This only reformats what the model already
   wrote; it invents nothing. **Coordination item, not done unilaterally**: the deeper fix — the model
   returning a small structured block (e.g. one simple table spec: headers + rows) instead of a prose
   description — needs a prompt/contract change, which is Codex's territory. This proposal flags it and
   will adapt the export's table renderer to consume that structured data the moment it exists, but does not
   change `TeacherLessonOptions.cs` itself.
5. **Math notation**: detect common plain-text patterns the model already produces (a trailing digit or a
   caret after a variable, e.g. `r2` or `r^2`) and render them as a real superscript run
   (`w:vertAlign="superscript"` / `a:rPr baseline`), and render simple `a/b` fractions as stacked OOXML
   fraction runs where unambiguous. This is a formatting transform on existing text, not a prompt change —
   but its coverage is inherently limited to patterns the model already writes somewhat consistently. If
   Codex can additionally ask the model to mark exponents with a single consistent convention (e.g. always
   `^2`, never a bare superscript-two character that may or may not survive), the renderer's accuracy
   improves — **a coordination ask, not a blocker**.
6. **Slide density**: replace the character/line-count splitter with a bullet-aware one: split at existing
   bullet boundaries first, cap bullets-per-slide (e.g. 4–5), and only fall back to a hard character cut for
   an unbroken paragraph with no bullets at all.
7. **Citation labels**: print each source in the Sources list/slide prefixed with its own `S`-number
   (`S1:`, `S2:`, ...), using `page.Sources`' existing order. **One thing to confirm with Codex first**:
   that this order already matches the in-text marker numbers 1:1 (it almost certainly does, from reading
   `TeacherStudioService.cs`, but it is Codex's data to confirm, not mine to assume silently).
8. **What does not change**: the single-source-of-truth data flow (finding 10), the teacher-review-before-export
   gate (finding 11), the Prepare Lesson template path, and anything under `Orbit.Ai`/retrieval/parsing.

## Visual previews

See the design mockups shared alongside this message (a proposed Word page and a proposed slide, both in
the current Aqua & Teal tokens, Arabic RTL, with a real table and a real superscript) for a concrete "before
→ after" to react to before any of this is built.

## Next step

Awaiting approval on the direction above (and, separately, Codex's confirmation on citation ordering and
willingness to adjust the illustrations/exponent prompt wording) before writing any code.
