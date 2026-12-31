# Create Lesson: reusable educational presentation engine — architecture proposal (2026-12-13)

> The colours named below (Aqua & Teal) are retired. Exports use the approved Aqua Horizon values in `OrbitDeckTheme.cs`.

**Status: proposal only. Nothing in this document has been implemented.**

**This supersedes `docs/CREATE-LESSON-EXPORT-REDESIGN-PROPOSAL.md`** (2026-12-13, earlier the same day),
which analyzed only the live app's current plain export. The owner has now supplied a real reference deck —
`Units of Measurement - وحدات القياس.pptx` — as the approved quality and design benchmark. That reference
was inspected in full (every slide's raw OOXML, every embedded image, every speaker note) before writing
this document. The earlier proposal's branding/table/superscript/heading findings still hold and are folded
in below; this document replaces it as the one to act on.

**Scope boundary, unchanged:** Prepare Lesson (`LessonPreparationTemplate.cs`, its own workflow and
template path) is not touched by anything here. Codex owns AI accuracy, retrieval, source extraction,
scientific correctness and the prompt/parsing contract; this document proposes a **content contract** (the
shape of what the model must produce) for Codex to implement and refine, and keeps the **rendering engine**
(turning that content into `.pptx`/`.docx`) as the part this proposal builds. `ORBIT_Development` is not
written to, no production AI is enabled, and nothing is pushed.

## 1. What the reference deck actually is, read at the file level

5 slides, 13 embedded PNGs, 1 native table, one slide (slide 4) built **entirely from 57 native editable
shapes with zero images** — a real conversion flowchart with arrows, boxes and three worked examples, each
with genuine OOXML superscript runs (`baseline="30000"`, not a Unicode character). True 16:9
(12192000 × 6858000 EMU). Theme name colors match ORBIT's current Aqua & Teal tokens exactly (`4FA3A5`,
`85CED1`, `DCE8EB`, `121A24`, `FFFFFF`), plus two extra accents for variety (`E8685A` coral, `F2C14E`
amber). Major/minor theme font is `Cairo`. The whole `<p:presentation>` element itself carries `rtl="1"` —
the master switch for a properly right-to-left PowerPoint file (slide navigation order, outline view), which
ORBIT's current export never sets.

**The deck documents its own production method, in its own speaker notes** (slide 1): *"جميع الرسوم
التوضيحية في العرض رسوم متجهة أصلية أُعدّت لهذا العرض، والأيقونات من مجموعة Font Awesome (رخصة CC BY 4.0)
عبر مكتبة react-icons"* — every illustration is an original vector composition built from Font Awesome
icons (CC BY 4.0) via the `react-icons` library, not an AI-generated image. This is the single most
important fact for the feasibility section below: **the benchmark itself was built without an
image-generation model**, by composing a small set of licensed icon glyphs (tinted, circled, layered, scaled)
into scenes — exactly the "render an icon to SVG, rasterize, place it" technique this account's own `pptx`
skill documents. ORBIT's own web app already ships an icon set the same way (`lucide-icons.js`).

**Layout and color follow the "sandwich" principle deliberately**: slide 1 (title/hook) and slide 5
(summary/assessment) use a dark navy background (`tx1`); the three content slides in between use the light
background (`bg2`). This is not incidental — it is a named, repeatable layout rule I can encode directly.

**Speaker notes are a real, structured teaching script, not a caption.** Every slide's notes follow the same
shape: an estimated duration ("مدة الشريحة: 6–8 دقائق"), numbered teacher guidance steps, an explicit
check-for-understanding question, a common-misconception warning where relevant, and — critically — **the
assessment slide's model answers live only in the notes, never on the student-facing slide.** ORBIT's
current content contract (one `Key`/`Heading`/`Body` per section) has no concept of "teacher-only" content at
all; this is the most significant content-model gap, and it is a Codex coordination item (section 4).

**Citations are to real external standards bodies** (BIPM SI Brochure 9th ed. 2019, NIST SP 330/811), with
full titles and, on the summary slide, live URLs — not page ranges into ORBIT's own ingested textbook. This
is a sourcing/content decision (what the model is allowed to cite and how it knows those sources are
authoritative), squarely Codex's domain; the export layer's job is only to render whatever citation the
model supplies, clearly and consistently (already covered in the superseded proposal).

## 2. Proposed content contract (for Codex to implement; this document defines the shape only)

The current flat section list (`TeacherStudioSection(Key, Heading, Body)`) cannot carry what the reference
deck needs: a flowchart's unit chain, a table's rows, a worked example's steps, or teacher-only model
answers. Proposed replacement — a small, typed **slide specification** per slide, still produced by the
model and still validated/parsed the same way `TeacherStudioParser` does today (strict shape, discarded if
invalid), just richer per slide:

```
LessonDeckSpec
  meta: { topic, subject, grade, language, durationMinutes, lessonSource }
  slides: SlideSpec[]

SlideSpec (discriminated by "layout")
  layout: "Title" | "ObjectivesGrid" | "ConceptTable" | "Flowchart" | "WorkedExample"
          | "RealLifeScene" | "Activity" | "Assessment" | "Summary"
  visible: { ...layout-specific fields, exactly what a student may see }
  notes:   { durationMinutes, teachingSteps: string[], checkQuestion?: string,
             commonMisconception?: string, modelAnswers?: string[], references: Citation[] }
  citations: Citation[]   // which already-approved sources ground this slide's visible claims
```

Each `layout` value names one renderer in the component library below. A model answer, by construction,
can only ever be written into `notes.modelAnswers` — never into `visible` — so a parser-level guarantee
(not a prompt hope) keeps assessment answers off the student-facing slide. This mirrors exactly what the
reference deck does by hand.

**What this is not**: a change to retrieval, grounding, citation verification, or the chat model used. It is
a proposed output shape. Implementing the prompt and parser to reliably fill it is Codex's work; this
proposal's job is to be ready to render it the moment it exists, and to say precisely what today's simpler
contract (flat sections) can still drive in the meantime (see section 5, phasing).

## 3. Reusable layout component library (rendering engine)

One component per `layout` value, each a small, parameterized OpenXML (or `pptxgenjs`-equivalent for Word)
builder — not a hardcoded slide. Every component reads the Aqua & Teal tokens, the dark/light sandwich rule,
and `Cairo`/RTL settings from one shared theme module (the single place both Create Lesson's export and any
future Prepare Lesson work would read branding from, closing the exact gap the superseded proposal found).

| Layout | What it renders | Built from |
|---|---|---|
| `Title` | Topic, subject/grade/duration line, a one-line hook question, an illustration | Dark background, native shapes + Tier B icon scene (below) |
| `ObjectivesGrid` | Numbered (01–0N) objective rows, each with a small icon | Native shapes/text, Tier B icons |
| `ConceptTable` | A real native PowerPoint table (`<a:tbl>`) from `rows: string[][]`, plus an optional callout box with a formula | Native table + native shape callout |
| `Flowchart` | A chain of boxes/arrows from a `{ nodes, edges }` spec — exactly the reference's unit-conversion chain | 100% native shapes (`rect`, `line`, `ellipse`) + connectors |
| `WorkedExample` | Given/Find/Steps/Answer, numbered, with real superscript runs for exponents | Native text runs with `baseline="30000"` |
| `RealLifeScene` | A composed "scene" (2–4 icons on a simple backdrop, as in the reference's backpack-on-a-scale) | Tier B icon composition |
| `Activity` | A short hands-on task description with blanks for the teacher to fill in-class | Native text |
| `Assessment` | Visible: questions only. Notes: model answers (parser-enforced split, section 2) | Native text; notes via real OOXML notes part |
| `Summary` | 3–4 closing statements, dark background | Native text |

Word gets the same component set, reusing the same data (`LessonDeckSpec`) so preview, `.pptx` and `.docx`
stay identical in content — this is the one thing the current export already does right (per the superseded
proposal's finding 10), and the redesign keeps it.

## 4. Illustration and diagram generation — three tiers, and what each needs

The owner's instruction not to assume an image model is available was checked directly: the local Ollama
catalog (`bge-m3`, `embeddinggemma`, `qwen2.5:0.5b`, `gemma4:12b`, `gemma3:4b`) has no image-generation
model, and `Orbit.Web.csproj` references no image/SVG library today. Three tiers, by what they need:

**Tier A — native vector shapes. Needs nothing new.** Flowcharts, tables, number lines, bar/column charts
from any numeric data the lesson already has, simple labeled diagrams — all buildable today with
`DocumentFormat.OpenXml` (already referenced), fully editable in PowerPoint, matching "native tables and
editable shapes" directly. This covers slide 4 and slide 3 of the reference outright.

**Tier B — a curated icon/illustration component library. Buildable locally, a real but bounded effort, no
new AI model.** This is how the reference deck's own illustrations were actually made (section 1). Needs:
an open-licensed icon set (Font Awesome CC BY 4.0, as the reference used, or Lucide, which ORBIT's web app
already ships — either is fine; reusing Lucide avoids adding a second license to track), a one-time offline
step to select and pre-render the icon glyphs ORBIT's lessons are likely to need (rulers, scales, clocks,
beakers, atoms, plants, numbers, arrows — a few hundred, not thousands) as tinted PNG/SVG assets checked into
the repo, and a small **composition engine**: code that places 1–4 of those icons on a circle/backdrop
per a short, data-driven "scene template" (e.g. `objectOnScale`, `instrumentCluster`, `radialWheel` — the
reference reuses exactly these three shapes across its own 13 images). This tier covers concrete,
nameable objects and common scientific instruments across most subjects (physics, chemistry, biology, basic
math) — not literally everything, but a large and growing share as the icon library expands over time.

**Tier C — true bespoke illustration for any arbitrary topic a fixed icon set cannot represent.** This is
the only tier that needs a real image-generation model or an external API. **Not available in ORBIT today,
and this proposal does not add one unilaterally** — it is an AI/infrastructure decision (a new model,
hosting, licensing and cost, ongoing generation latency inside a lesson-generation request) squarely in the
"do not download AI models... without explicit approval" territory `AGENTS.md` already sets, and it overlaps
Codex's AI-capacity ownership. This document flags the decision; it does not make it.

**Recommended scope for this phase: Tiers A and B only.** Between them they cover the entire reference
deck — its flowchart, its table, its worked examples, and every one of its 13 illustrations are themselves
Tier A/B constructions, not Tier C ones.

## 5. Phasing against today's content contract

Tier A/B rendering can be built and demonstrated against **today's** flat section contract immediately
(a flowchart or table can already be driven by data the model already writes, once the export stops
asking it to describe illustrations in prose — see the superseded proposal's finding 7). The richer
`LessonDeckSpec` (section 2) — distinct slide layouts chosen per content, and the notes/model-answer split —
needs Codex's prompt and parser work first. Recommended order:
1. Build the Tier A/B rendering engine and the layout component library against synthetic/sample specs
   (this proposal's own test data), so it is ready and reviewable independent of any AI-side change.
2. Propose the `LessonDeckSpec` content contract to Codex for review; iterate on it together before either
   side commits code to it.
3. Wire the two together once Codex's output matches the agreed contract; keep the current flat-section
   path working behind a flag until that handoff is verified end-to-end, so Create Lesson never regresses
   mid-migration.

## 6. Teacher experience (unchanged plan, now against the richer contract)

Generate once → preview every slide (the same `LessonDeckSpec` renders a lightweight HTML preview in the
Draft view, slide-by-slide, instead of today's flat section list) → edit visible content and speaker notes
per slide → reorder/add/remove slides (operates on the `slides: SlideSpec[]` array; a teacher can delete a
`Flowchart` slide or duplicate a `WorkedExample` one without touching the rest) → export to PowerPoint or
Word from the same reviewed `LessonDeckSpec`, so both formats always show what was actually reviewed.

## 7. What is explicitly out of scope here, and why

- **Prepare Lesson**: untouched. Its template-fill path, grounding thresholds, and section contract are a
  separate system from everything above.
- **Scientific accuracy, citation sourcing, retrieval, the chat model, grounding thresholds**: Codex's.
  This document proposes the content contract's *shape* for Codex to fill; it does not change how content
  is retrieved, verified, or cited.
- **Tier C image generation**: flagged, not decided, not built.
- **`ORBIT_Development`, production AI, pushing**: none of this touches any of them.

## Next step

Awaiting approval on the Tier A/B rendering direction and the proposed `LessonDeckSpec` shape (section 2)
before writing any code, and Codex's input on whether/how the content contract should evolve to produce it.
