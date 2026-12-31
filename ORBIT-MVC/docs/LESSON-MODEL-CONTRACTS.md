# The canonical lesson model (Phases 1 to 3)

Status 2026-12-23: built and covered by offline checks, not committed, not tried with a real AI lesson. Code: `Orbit.Web/Ai/TeacherStudio/Model`.

## What it is

`EducationalLesson` (schema version 1) is one typed lesson. It is stored in the draft's `AssessmentJson` under `lesson`. No migration was needed. The text sections are its written form: `LessonTextAdapter.Write` gives them back exactly.

| Type | Main fields |
|---|---|
| `LearningObjective` | text |
| `ScientificClaim` | kind (PriorKnowledge, Law, Application, Summary, Statement), text |
| `Explanation`, `Definition` | text; term and meaning |
| `Formula` (optional) | expression, symbols with quantity and unit |
| `WorkedExample` | given, asked, steps, answer in separate fields |
| `Misconception` | wrong idea, correction |
| `PracticalActivity` (optional) | question, prediction, materials, steps, variables, `ResultsTable`, analysis, conclusion, outcome, origin |
| `ResultsTable` | column names and units. It has no field for values on purpose |
| `Diagram` (optional) | description |
| `TeachingNote` | resources, support, free lines of older lessons |
| `PhaseItem`, `AssessmentItem`, `WorksheetItem` | id and check. Their content stays in `LessonTeachingPlan`, `TeacherQuestion` and `TeacherActivity`, stored once |
| `CurriculumReference` | the citation id in the text (`S1`), source, version, pages |

Strategies (one, combined or the teacher's own) come from the existing plan. Subject, grade, language and duration come from the draft.

## Ids

- An item keeps its id when it is moved or corrected. A text that shares less than half of its words with the old one is a new item with a new id.
- A lesson that is only read gets the same ids every time, because they are made from the text.
- A question names its objective by id. When objectives are moved, the question follows and its number is written again. When its objective is replaced by another one, the question checks none and the lesson says `AssessmentIncomplete`.

## The check of an item

| Status | Meaning |
|---|---|
| `Verified` | ORBIT's checks passed. Every statement of the item names a source, or the answer key was proven |
| `NotProven` | No doubt was found, but a statement names no source |
| `TeacherApproved` | The teacher accepted it. No independent check stands behind it |
| `TeacherEdited` | The teacher wrote or changed it. The earlier check no longer counts |
| `NeedsReview` | A doubt is open. It is not shared |
| `NotRecorded` | No check of this text is recorded |
| `NotRequired` | A task or a note that states nothing about the subject |

A teacher's edit ends the check of the edited item only. Typing the old text again does not bring it back. Text written again by the model and accepted by the lesson checks gets a new check.

## Older lessons

They are read from their text when they are opened. Nothing is written until the next save. Their text is `NotRecorded`. A stored model that is damaged, newer, or does not match the text is not used, and the questions and the plan stay readable. If everything together is longer than the column allows, the lesson is saved without the model and claims nothing.

## Limits

- A provider without nested JSON still writes labelled text. It is read once, when it is saved.
- The supporting sentence is the closest one by shared words. It can be missing, and it is not a proof of meaning.
- "The same item" is decided by shared words.
- The rules for a leaked answer and a missing results table (D5, D6 of the review) apply to lessons generated as typed parts. Repeated slides (D8) belong to Phase 3.
- A lesson made by the Phase 0 build before this model has no item checks, so it is `NotRecorded`.

## A lesson generated as typed parts (Phase 2)

A provider with nested JSON returns the parts directly. ORBIT gives the ids and the checks. Details and code: [AI-LESSON-ENGINE-PHASE-2-REPORT-2026-12-23.md](AI-LESSON-ENGINE-PHASE-2-REPORT-2026-12-23.md).

Two optional fields are new. Both are absent in older lessons, and the version number did not change:

| Field | Meaning |
|---|---|
| `check.evidence` | `{ reference, sentence }`: the source sentence that supports the item. It ends with the check when the text is edited |
| `serves` | The ids of the objectives the item belongs to |

## Improvements after Phase 2

Details and code: [AI-LESSON-ENGINE-PHASE-2-IMPROVEMENTS-2026-12-23.md](AI-LESSON-ENGINE-PHASE-2-IMPROVEMENTS-2026-12-23.md). All fields are optional and the version number did not change.

| Field | Meaning |
|---|---|
| `alignment[].skill` in the plan of a lesson | What the objective asks for: Unknown, Remember, Understand, Apply, Calculate, Analyze, Evaluate, Perform or Create |
| `alignment[].assessed` | Whether a question measures that skill. It can be false although `questions` is not empty: they only ask for something simpler |
| `shows` of a stored question | What the question makes the student do, found by ORBIT in its content. Absent in older questions, which count as before |
| `itemId` of an open point | The id of the part it is about. Absent in older lessons, where the text decides |

`PracticalActivity.Measurements` gives the variables with ids (`IV1`, `DV1`, `CV1`), units and columns. It is found from the text each time and is not stored.

## Documents (Phase 3)

Details and code: [AI-LESSON-ENGINE-PHASE-3-2026-12-23.md](AI-LESSON-ENGINE-PHASE-3-2026-12-23.md). The stored form did not change.

`LessonDocument.Of(page, audience, sections)` is the one view that the slides, the official preparation and the worksheet read. New exports use it too, and do not read sections.

| Member | Meaning |
|---|---|
| `Objectives` | Id, number in the lesson and text |
| `Teaching` | Explanations, definitions, relations, examples, mistakes and the activity, without citation marks |
| `Assessment` | The questions and activities this reader may have, each with its objective of today |
| `TeacherOnly` | Expected results that students must not see before they have worked |
| `LeftOut` | Ids of parts that are not shown, with `NeedsReview`, `Incomplete` or `Repeated` |

## Run the checks

`LessonModelChecks`, `LessonDocumentChecks`, `GeneratedLessonChecks` and `LessonQualityChecks` are part of `tests/LessonTemplateChecks`. `StructuredLessonTests` is part of the engine tests. The database paths are in `tests/AiIntegrationChecks` (`--teacher-workflow` and `--teacher-studio`), on its own LocalDB with a scripted model.
