# Prepare Lesson — official template gap analysis (2026-12-13, draft, not approved)

**Status: analysis only.** No code, database, or the original Word document was changed. Nothing committed or
pushed. This is for owner review and Codex coordination before any implementation starts.

## 0. The template, as reviewed

Source: the owner-supplied `نموذج تحضير جديد.docx` ("دفتر تحضير الدروس" — Jordan Ministry of Education /
الإشراف التربوي lesson-preparation notebook, ISO 9001/DNV-marked). Read with a copy in an isolated scratch
folder; the original file under `Downloads` was never opened for writing. Microsoft Word (installed on this
machine) reports the document as **7 pages** (the "pages 7–8" you asked about are effectively the document's
last page — page 6 is the end of the explanatory guide, page 7 holds the fillable form).

Structure:
- **Pages 1–5 ("الدليل الإرشادي"):** explanatory guidance text only — definitions of prior learning, SMART
  learning outcomes, subject/unit/lesson-topic, period count, and the four lesson stages. No fillable fields.
  This is reference text for the teacher, not data to store or export.
- **Page 6–7 (the actual form, "خطة الدرس"):** two tables plus a closing section:
  - **Header table** — المبحث (Subject), عنوان الوحدة (Unit title), موضوع الدرس (Lesson topic), عدد الحصص
    (Period count), التعلم القبلي (Prior learning, free text), الصف/الشعبة (Grade/Section combined, e.g. "6 - أ"),
    **عدد الغياب/العدد الكلي (Absence count / Total count — an attendance field)**, ترتيب الحصة/الحصص (Period
    order), اليوم والتاريخ (Day and date), and the learning outcomes as a bullet list.
  - **Stages table** — exactly 4 rows, each with **مراحل الحصة** (stage name, bilingual: 1-التهيئة والاندماج /
    Engagement, 2-الشرح والتفصيل / Explanation, 3-التوسع ودعم التميز / Elaboration, 4-تأكيد التعلم (الغلق) /
    Closing), **دور المعلم / Teacher Action**, **دور المتعلم / Learner Action**, **الزمن للمرحلة / Duration**
    (minutes; the sample sums 5+20+15+5 = 45, one period).
  - **التأمل الذاتي / Self-Reflection on Learning and Teaching** — a single free-text block, clearly meant to be
    filled *after* the lesson is delivered.
  - Three signature lines: teacher name + signature, educational supervisor signature, school principal.
- A page-1 cover block (outside the per-lesson form) carries **notebook-level** identification typed once:
  teacher name, school name, **المديرية (district/directorate — a Jordanian MoE administrative unit, not an
  ORBIT concept)**, subject taught, grades taught, academic year, and a static label "الفصل الدراسي الأول"
  (First Semester — hardcoded text in this copy, not a fillable field).
- The embedded sample (Unit "السلطة والحكم" / Lesson "الدولة", Grade 6-A) is a **worked example**, not blank
  placeholder text — treat its field values as illustrative, not data to preserve.
- Two images: the Jordanian Ministry of Education emblem and an ISO 9001/DNV mark — official letterhead that
  must stay untouched in any Word export (consistent with how `LessonPreparationTemplate.cs` already treats
  images: it only edits content controls, never other content).

## 1. Existing supported fields (verified against code, not assumed)

| Template field | ORBIT today |
|---|---|
| Learning outcomes | `TeacherStudioParser.PrepareKeys` has `Outcomes` ([TeacherStudioParser.cs:11](../Orbit.Web/Ai/TeacherStudio/TeacherStudioParser.cs)) |
| Prior learning | `PrepareKeys` has `PriorKnowledge` (same line) |
| Self-reflection | `PrepareKeys` has `Reflection` (same line) |
| Differentiation (noted on the Explanation stage) | `PrepareKeys` has `Differentiation` as its own section today (not yet attached to a specific stage) |
| Subject / Lesson topic | `TeacherAiDraft.SubjectCode`, `.Topic` ([TeacherAiDraft.cs:14-16](../Orbit.Web/Data/TeacherAiDraft.cs)) |
| Unit title | `TeacherAiDraft.UnitTitle` already exists ([TeacherAiDraft.cs:24](../Orbit.Web/Data/TeacherAiDraft.cs)), and the curriculum tree already models Unit as its own `Kind` distinct from Lesson (`AiCurriculumNode.Kind` — "Country, Curriculum, Edition, Grade, Subject, Unit or Lesson", [AiAdminModels.cs:14](../Orbit.Web/Data/AiAdminModels.cs)) — an Official lesson's unit is derivable by walking up to its parent Unit node; it is not yet wired into Prepare's header/export |
| Grade | `TeacherAiDraft.GradeCode` |
| Teacher name / School name | Not stored redundantly (correct) — resolvable via `TeacherAiDraft.TeacherUserId`/`SchoolId` at render/export time |
| Teacher review before saving/exporting | Already the whole point of `Draft.cshtml`, which renders every section as an editable heading+textarea pair for the teacher to change before saving ([Draft.cshtml:96-109](../Orbit.Web/Views/TeacherAiStudio/Draft.cshtml)) |
| Arabic RTL / English LTR in the export | `LessonPreparationTemplate.Fill`/`NewParagraph`/`CleanRunProperties` already insert `BiDi`/`RightToLeftText` per direction ([LessonPreparationTemplate.cs:174-216](../Orbit.Web/Ai/TeacherStudio/LessonPreparationTemplate.cs)) |
| Word export preserves the template's own layout/logos | By design: `Fill()` only replaces text inside tagged content controls, nothing else in the document ([LessonPreparationTemplate.cs:76-99](../Orbit.Web/Ai/TeacherStudio/LessonPreparationTemplate.cs)) |

## 2. Missing fields (the real gap)

1. **The four-stage table shape itself.** The template needs 4 stages × {Teacher Action, Learner Action,
   Duration} = effectively 12 data points. Today's model has exactly three flat sections for this whole area —
   `TeacherActivity`, `StudentActivity`, `Timing` — one blob each for the *entire* lesson, not per stage. This
   is the single biggest structural gap and the reason the current 10-key shape cannot fill this template as-is.
2. **Class Section as data.** `TeacherAiDraft` has `GradeCode` but **no `SectionId`/section code** at all — the
   template needs Grade *and* Section together ("6 - أ"). A teacher can teach more than one section of the same
   grade/subject, so this has to be a real, selectable field, not inferred.
3. **Period count vs. total duration.** The template wants an explicit "عدد الحصص" (how many periods this lesson
   spans). Today there is only `DurationMinutes` (a single number, default 45) — no explicit periods-count field,
   and no per-stage minutes that are checked to sum to it.
4. **Period order and delivery date** ("ترتيب الحصة/الحصص", "اليوم والتاريخ"). Not modeled in `TeacherAiDraft` at
   all today.
5. **Attendance field** ("عدد الغياب/العدد الكلي"). Not modeled in the draft. Per your instruction, this must
   **stay blank at Prepare time** and only ever be filled from an already-recorded attendance figure — never
   invented. (Data exists elsewhere in ORBIT for *past* sessions — see Dependencies below — but there is today
   no link from a `TeacherAiDraft` to a specific delivered class session that would let the UI offer it.)
6. **Semester/Term.** ORBIT has no `Semester`/`Term` concept anywhere in the schema — only `AcademicYear`
   ([AcademicYear.cs](../Orbit.Web/Data/AcademicYear.cs) has no semester field). The template's cover shows a
   static, hardcoded "الفصل الدراسي الأول" label in this copy; a real ORBIT-driven version would need to know
   which term is current, which nothing in the data model answers today.
7. **Directorate ("المديرية").** A Jordanian MoE administrative district, printed once per teacher/school on the
   cover page. ORBIT has no equivalent entity (School has no directorate field, as far as this analysis
   checked). This may simply be out of scope for an ORBIT-generated export — flag for an owner decision rather
   than assume it should be built.
8. **No destination for `Strategies`, `Materials`, `Assessment` as separate printed fields.** The approved
   template's fillable area has no dedicated box for any of these three — the guide pages mention them only as
   prose *inside* the stage descriptions (e.g., "الوسائل التعليمية" appears in the Explanation guidance text,
   not as a form field). These three keys exist in `PrepareKeys` today with no home in the real template. Needs
   an owner decision: fold their content into the relevant stage's Teacher/Learner Action text, or keep them
   electronic-only (shown in ORBIT's UI, simply not exported to the printed form).
9. **Self-reflection stays editable after delivery.** Today a `TeacherAiDraft` is editable like any other draft,
   but there is no explicit "this lesson has been delivered, reflection is now the one thing still open"
   workflow state — worth a small, explicit status rather than relying on the generic draft-edit flow.

## 3. Required UI changes

- Rebuild the Prepare form (today's generic flat section list in
  [Draft.cshtml](../Orbit.Web/Views/TeacherAiStudio/Draft.cshtml)) into: an **identification header** (mostly
  read-only, pulled from context: teacher/school name, subject, grade; a **selection-first** Section picker —
  see Dependencies — and Unit title shown, not typed, when the lesson is Official); a **4-row stage table** with
  two short-text areas (Teacher Action, Learner Action) and a duration number input per row, defaulting to the
  template's own 5/20/15/5 split and validated to sum to the lesson's total minutes; the existing
  Outcomes/PriorKnowledge/Reflection text areas, kept as they are; and a visible attendance field that is
  **blank and disabled** until a delivered-session attendance figure exists to show.
- Add the Section control itself: a searchable select (`o-combo`, matching the project's existing searchable
  select pattern used elsewhere — e.g. the subject picker added to the channel-create modal, `c8e614e`) scoped to
  the teacher's own `TeachingAssignment` rows for the chosen subject/year, not a free-type field — this already
  follows the required selection-first/typing-last principle because the data to select from already exists
  (see Dependencies).
- A small status indicator once a lesson has been delivered, switching the page into "reflection only" mode
  without hiding the rest (the teacher can still read it, only Self-Reflection stays the actively-invited edit).
- No change needed to the Aqua & Teal electronic UI identity — this is additive to the existing page, not a
  redesign; the official layout is only reproduced in the Word export, never in the live ORBIT screen.

## 4. Required backend and database changes

- **`TeacherAiDraft`**: add `SectionId` (FK to the existing section entity), `PeriodCount` (int), and
  per-stage duration storage — either four small int columns or (simpler, consistent with how `SectionsJson`
  already stores structured content) a `StagesJson` column holding the 4 stages' Teacher/Learner Action text and
  minutes together. Any new column is additive, per `AGENTS.md`'s AI storage rule, and stays in the `ai` schema.
- **`TeacherStudioParser`**: `PrepareKeys` and the heading-parsing regex assume one flat list of numbered
  sections. The 4-stage shape needs either (a) the model prompt to ask for 4 numbered stages whose body embeds
  both actions and a duration in a parseable sub-format, or (b) a cleaner structured-output contract (JSON)
  instead of numbered Markdown headings. (b) is very likely the more reliable path for exactly 4 rows of 3
  values each, since parsing free text into precise per-row minutes is fragile; this is a real design decision
  to make before implementation, not a mechanical rename.
- **`LessonPreparationTemplate`**: `SectionFields`/`InfoFields` and the `Status()`/`Fill()` logic are built
  around the current 10 flat keys ([LessonPreparationTemplate.cs:32-34](../Orbit.Web/Ai/TeacherStudio/LessonPreparationTemplate.cs)).
  These need to change to match the real template's control set (header fields + 4×3 stage cells + reflection),
  and `Status()`'s "every SectionField needs a control or the template is Invalid" rule needs revisiting once
  Strategies/Materials/Assessment no longer map to any printed field (point 8 above) — those three should not
  block `Status()` from reporting `Ready`.
- No change needed to `AiCurriculumNode` (Unit/Lesson is already modeled) or to `TeachingAssignment` (already
  ties teacher+year+section+subject) — these are dependencies to read, not schema to add.

## 5. Word Content Controls and mapping requirements

- The approved `.docx` has **no content controls today** — it is a plain fill-in-by-hand form (confirmed: no
  `customXml`/form-field parts beyond the two embedded images; text is plain paragraphs and table cells). Before
  this template can be used by `LessonPreparationTemplate`, **the owner (or whoever prepares the production
  copy) needs to add a Word content control over each fillable cell**, tagged `orbit.<Field>` (Developer tab →
  Rich Text content control → Properties → Tag), exactly as `LessonPreparationTemplate.cs`'s doc comment
  describes. This is a one-time authoring step on the template file itself, separate from any ORBIT code change.
- Proposed tag set (subject to the backend-shape decision in §4): `orbit.Subject`, `orbit.UnitTitle`,
  `orbit.Topic`, `orbit.PeriodCount`, `orbit.PriorKnowledge`, `orbit.GradeSection`, `orbit.AttendanceSummary`
  (left empty when not yet available), `orbit.PeriodOrder`, `orbit.DeliveryDate`, `orbit.Outcomes`, and either
  `orbit.Stage1TeacherAction`/`orbit.Stage1LearnerAction`/`orbit.Stage1Duration` through `Stage4...` (12 tags) or
  a single `orbit.StagesTable` if a future version of `LessonPreparationTemplate` learns to fill a whole table
  region at once (it cannot today — it fills one control's text, not a repeating row). `orbit.Reflection` stays
  as today.
- A sibling `lesson-preparation.docx.mapping.json` can remap any tag name the template author actually used to
  these field names, per the existing mechanism — no code change needed for a tag-naming mismatch, only for the
  shape change in §4.

## 6. Dependencies on curriculum, timetable, attendance, and teacher assignments

- **Curriculum:** already sufficient. `AiCurriculumNode.Kind` distinguishes Unit from Lesson, so an Official
  lesson's Unit title is a read, not new data.
- **Teacher assignments:** already sufficient. `TeachingAssignment` ([TeachingModels.cs:30-41](../Orbit.Web/Data/TeachingModels.cs))
  already ties `SchoolTeacherId` + `AcademicYearId` + `SectionId` + `SubjectId` together — this is exactly the
  list a Section picker should read from, so the UI's selection-first requirement is satisfiable from existing
  data with no new entity.
- **Timetable:** already exists (`TimetableModels.cs`, `PeriodNumber` 1–7, `DayNumber`, scoped by
  `SchoolTeacherId`/`SectionId`/`AcademicYearId`). This can supply "ترتيب الحصة/الحصص" (period order) for real,
  rather than inventing it — but only once a specific timetable slot is linked to the lesson being prepared,
  which isn't wired up today.
- **Attendance:** data exists (`AcademicMonitoring.cs`, behind the deliberately-hidden `Nav.Monitoring` nav entry
  per `WorkspaceNavigation.DeferredInMvp` — [WorkspaceNavigation.cs:64](../Orbit.Web/Models/WorkspaceNavigation.cs)).
  Per your explicit instruction, the Prepare form must **never** populate this field ahead of a recorded
  session — it can only ever show a real recorded figure for a lesson that has already been delivered, and must
  stay blank before that, exactly like the official paper form implies (teachers fill it in after the fact).
- **Semester:** no dependency exists to satisfy this — see §2.6, an owner decision is needed on whether to model
  it at all for the MVP, or print a fixed/omitted value.

## 7. Proposed implementation phases and acceptance criteria

**Phase 1 — Template authoring (owner, not ORBIT code).**
Add `orbit.*`-tagged content controls to the production copy of the approved template; place it at
`Orbit.Web/App_Data/lesson-templates/lesson-preparation.docx`.
*Acceptance:* `LessonPreparationTemplate.Status()` returns `Ready` once the field set from Phase 2 exists in
code; until then it will correctly report `Invalid` listing whichever tags are still missing.

**Phase 2 — Data model + identification fields (backend).**
Add `SectionId`, `PeriodCount` to `TeacherAiDraft` (additive migration, `ai` schema); wire Unit title for
Official lessons from the curriculum tree instead of only from the teacher's own typing; read teacher/school
name at render time (no new storage).
*Acceptance:* a new or existing Official/Custom draft carries a real `SectionId` chosen from the teacher's own
`TeachingAssignment` rows; the header fields (Subject, Unit, Topic, Grade/Section, Period count) are all
populated without any typed-by-hand duplication of data ORBIT already has.

**Phase 3 — Stage-table restructuring (AI contract + parser + UI).**
Decide and implement the structured-output contract for the 4 stages (JSON vs. a stricter numbered format);
update `TeacherStudioParser`/`TeacherLessonOptions` and the Prepare generation prompt; rebuild `Draft.cshtml`'s
Prepare view into the header + 4-row stage table + reflection layout described in §3.
*Acceptance:* a real Prepare generation for a sample topic returns exactly 4 stages, each with non-empty Teacher
Action, Learner Action and a duration, the four durations summing to the lesson's total minutes; the teacher can
edit every one of the 12 values before saving, same as today's sections can be edited.

**Phase 4 — Word export against the real template.**
Update `LessonPreparationTemplate`'s field set and `Status()` rule to match the real template's controls (and
drop the "every PrepareKey must have a control" requirement for fields that no longer exist, per §4).
*Acceptance:* a completed Prepare draft (Arabic and English) exports a `.docx` that keeps the Ministry
logo/ISO mark and original layout untouched, with every header field, the 4-stage table, and the outcomes list
correctly filled, RTL rendering correctly for Arabic.

**Phase 5 — Delivery-linked fields (attendance, period order, date) and persistent self-reflection.**
Link a prepared lesson to a specific timetable slot / delivered session so period order and date can be filled
for real, and attendance can be shown (never invented) once that session's attendance is recorded; add the
explicit "delivered — reflection still open" state from §2.9.
*Acceptance:* before delivery, attendance/date/period-order fields are visibly blank/disabled in both the UI and
the export, never guessed; after a session is recorded, the same draft can show its real attendance figure and
remains open for the teacher to add or edit Self-Reflection.

**Open owner decisions needed before Phase 1 starts:** whether Strategies/Materials/Assessment stay
electronic-only (§2.8), whether Semester and Directorate are modeled at all for the MVP (§2.6, §2.7), and
confirmation of the exact stage-duration default split (5/20/15/5) as the one ORBIT should pre-fill.

---
*Draft for owner review and Codex coordination. Not committed, not pushed, no code/DB/document changes made.*
