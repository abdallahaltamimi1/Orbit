# Frontend requirements for Codex: tutor, lesson creator and reports

Date: 2026-12-22. Companion to `AI-REPORTING-IMPLEMENTATION-PLAN-2026-12-22.md`.

**All sections are delivered (state of 2026-12-24).** Sections 4, 5 and 5b are the contract for stage 6. Start with `CODEX-STAGE-6-HANDOVER-2026-12-24.md`.

Codex owns layout, styling and interaction. Claude owns the values, rules and routes below.

## 1. Rules for every page
- Arabic RTL and English LTR, light and dark, keyboard and screen reader use, 390 px width and up.
- Every POST sends the antiforgery token. The server decides permissions; hiding a button is not protection.
- Statuses are codes. Text comes from the resource files (`*.resx` is Arabic, `*.en.resx` is English).
- Show only values the server sent. Never calculate a percentage, score or total in the browser.
- AI text is plain text and must be encoded. Source citations stay visible.
- Four states everywhere: loading, empty, failure with a next step, success.
- AI pages keep their feature gate. When AI is off, the page says so and everything else keeps working.

## 2. Student tutor (delivered)

The backend below exists and can be built against. A bare example of every call is `/student/ai-learning/tutor/test` (Development and the tutor trial only, removed when your page is accepted). Page: `/student/ai-learning/{sessionId}`. Start form: `/student/ai-learning`. The existing lesson pages and routes stay.

**Routes** (under `/student/ai-learning`, JSON, header `RequestVerificationToken` on each POST)

| Route | Body | Returns |
|---|---|---|
| `GET tutor/options` | | `grade?`, `language`, `experimentalAvailable`, `selectedNodeId?`, `lessons[]`: `nodeId`, `path`, `grade`, `subject`, `ready` |
| `GET tutor/sessions` | | `sessionId`, `topic`, `language`, `state`, `concepts[]`, `answers`, `correct`, `startedAt`, `lastActivityAt` |
| `POST tutor/start` | `nodeId`, `topic?` (2 to 200), `doubt?` (2 to 500), `language?`, `experimental?` | `TutorView` |
| `GET {id}/tutor` | | `TutorView`, for resuming |
| `POST {id}/tutor/open` | `doubt?`, `experimental?` | `TutorView`. Starts the tutor in an existing lesson session, or retries a failed first step |
| `POST {id}/tutor/turn` | `turnId`, `version`, `action`, `text?`, `questionId?` | `TutorView` |

`turnId` is a new GUID per click; repeating it returns the same result. Do not ask for a grade the server already gives. Disable lessons with `ready: false`.

**`TutorView`**

| Field | Meaning |
|---|---|
| `sessionId`, `topic`, `language`, `version` | `version` goes back with each turn |
| `state` | `Teaching`, `WaitingForAnswer`, `Feedback`, `Completed`, `SourcesChanged` |
| `currentConcept` | `key` of the current concept |
| `concepts[]` | `key`, `name`, `status` (`Started`, `Current`, `Done`), `level` 1 to 3, `mastery`, `misconceptions[]`: `id`, `text?`, `status` (`Open`, `Rechecking`, `Corrected`) |
| `steps[]` | `number`, `concept`, `kind`, `text`, `citations[]`, `question?`, `feedback?`, `at`, `model?` (null when ORBIT made the step itself) |
| `allowedActions[]` | Show only these |
| `suggestion` | `UnderstandingShown`, `BreakOrSimplerConcept` or null |
| `masteryNote` | Show beside every estimate |
| `experimental` | This session was approved for the hosted test model |
| `labels` | The word for every code below in the session's language: `labels["Reteach"]` is `شرح جديد`. Never show a raw code. Decide by the code, not by the label. `LevelNumber` is the word before `level`; `Gap`, `CorrectAnswer` and `Misconception` are headings |

- Step `kind`: `Explain`, `Example`, `Question`, `Feedback`, `Reteach`, `Summary`, `StudentQuestion`, `TutorAnswer`, `NotCovered`.
- `question`: `id`, `kind` (`short`, `num`, `reflect`), `prompt`, `level`, `scored`, `open`, `hint?`. The answer key is never sent. There are no multiple-choice questions.
- `feedback`: `result` (`Correct`, `Partly`, `Incorrect`, `NotAssessed`), `explanation`, `gap?`, `correctAnswer?` (only when the question is closed).
- `mastery`: `level` (`NotEnoughEvidence`, `Developing`, `Good`, `Strong`), `percent?`, `answers`, `correct`, `understood`.

| Action | Needs | Effect |
|---|---|---|
| `Continue` | | Next question, or a new explanation after a wrong answer |
| `Answer` | `text` up to 500, `questionId` | Feedback. `question.open` stays true when one more try is allowed |
| `Hint` | | `hint` appears on the open question |
| `ExplainDifferently` | | Another explanation. Uses a credit |
| `Ask` | `text` 2 to 500 | Answer or `NotCovered` step. Uses a credit when answered |
| `Focus` | `text` 2 to 500 | Starts another concept. Uses a credit. Missing from `allowedActions` while a wrong idea waits for its new check |
| `Finish` | | Summary. `Continue` takes the session up again |

**Failures:** `{ status, message, retry, sessionId?, view? }`. `message` is already in the interface language.

| Status | HTTP | Show |
|---|---|---|
| `Busy` | 409 | Refresh from `view` or `GET`, keep the typed text |
| `Timeout`, `ProviderUnavailable` | 504, 503 | Retry, keep the typed text |
| `NotVerified` | 422 | Retry. Nothing was charged |
| `NotCovered` | 422 | Suggest another topic |
| `Quota`, `Limit`, `SourcesChanged`, `GradeMismatch`, `Invalid` | 403, 409, 409, 400, 400 | The message |
| `ReassessFirst` | 409 | The message. A wrong idea is checked again before a new concept starts |
| 404, 429 | | Not found; too many requests, wait a minute |

After a failed start, keep `sessionId` and retry with `{id}/tutor/open`. A turn can take a minute or more on the local model, so show a waiting state and block a second click.

**Experimental model.** Show an approval box, unticked, only when `experimentalAvailable` is true. Its text must say that the session's text goes to NVIDIA and that no personal information may be typed. Send `experimental: true` only when it is ticked, on `start` and on `open`; leaving it out on `open` withdraws the approval. While `experimental` is true, keep a visible label on the session. An account that is not approved gets 403 `ExperimentalNotAllowed`. Test site: `MANUAL-TEST-3B-TUTOR-WITH-NEMOTRON.md`.

**Accepted when**
- One small step appears at a time and typed text survives a failure.
- A wrong answer visibly leads to a different explanation and a new question.
- In an Arabic session no English word or code appears, except symbols, formulas and units.
- An open wrong idea is shown as something being worked on, and `Corrected` as progress.
- Leaving and returning restores the same point.
- `NotAssessed` never looks like a wrong answer, and a gap is shown as an idea to correct, not a judgement of the student.
- No estimate looks like a school grade.

## 3. Unified lesson creator (backend delivered 2026-12-23, ready to build against)

One page, `/teacher/lessons/create`, replaces the two forms. Test page without design, Development only: `/teacher/lessons/test`. It shows every call below and can be deleted when this page is accepted.

### Form
`POST /teacher/lessons/create/job-input` (form fields), then `POST /ai/jobs` with `{ kind: "TeacherLesson", input: <that answer> }` and an `Idempotency-Key`, as today.

| Field | Rule |
|---|---|
| `NodeId`, `GradeId`, `UnitId`, `CustomUnitTitle`, `CustomLessonTitle`, `AssignmentId`, `Language`, `DurationMinutes`, `Instructions`, `Components[]` | Unchanged |
| `StrategyMode` | `recommend` (AI) or `manual` |
| `Strategies[]` | `coop, brain, inq, pbl, disc, direct, talk, proj, diff, game`. At most 6 |
| `CustomStrategy` | Up to 100 characters. Alone or with others |
| `AvailableResources` | **New**, optional, up to 200 characters |
| `Outputs[]` | **New**, optional: `preparation`, `pptx`. The lesson itself is always made and is not a checkbox |

- With `preparation`, a school teacher must choose an `AssignmentId` that matches the lesson, and the official template of that language must be ready.
- `?outputs=preparation` preselects that checkbox (`Form.Outputs`). `Form.AvailableResources` keeps the typed text after an error.
- A refused form answers 400 with `errors`: field name to resource key. New keys: `Lesson.Error.StrategyLimit`, `Status.StrategyTime`.
- When this page posts `Outputs`, set `Orbit:TeacherStudio:UnifiedLessonPage` to `true`. `/teacher/lessons/prepare` then redirects here with the preparation ticked. It is `false` now, so the old form still works.

### Endpoints (JSON, camelCase, antiforgery header `RequestVerificationToken` on POST)
| Route | Body | Answer |
|---|---|---|
| `GET /teacher/lessons/strategies` | | `maxStrategies`, `strategies[]: code, ar, en` |
| `POST /teacher/lessons/strategies/preview` | `strategies[], customStrategy, durationMinutes, language` | `durationMinutes`, `phases[]`. No AI, call it freely |
| `GET /teacher/ai-studio/{id}/plan` | | The plan, below |
| `POST /teacher/ai-studio/{id}/plan` | `version, phases[], check` | The new plan |
| `POST /teacher/ai-studio/{id}/plan/strategy` | `version, strategies[], customStrategy, availableResources` | The new plan. Phases get general wording |
| `GET /teacher/ai-studio/{id}/outputs` | | `[ output ]` |
| `POST /teacher/ai-studio/{id}/outputs/{preparation or pptx}?replace=false` | | `[ output ]`. Makes it or tries again |

None of these calls a model or uses credits. A problem answers 400 or 409 with `{ status, message }`; `message` is already translated. 404: not this teacher's lesson.

```json
{ "lessonId": "...", "version": "00000000000A1B2C", "hasPlan": true, "canEdit": true, "language": "en",
  "durationMinutes": 45, "totalMinutes": 45,
  "strategies": [{ "code": "inq", "name": "Inquiry-based learning" }], "customStrategy": null,
  "chosenBy": "Ai", "reason": "...", "availableResources": "spring scale",
  "phases": [{ "number": 1, "stage": "Engagement", "strategy": "inq", "strategyName": "Inquiry-based learning",
    "name": "A question to investigate", "minutes": 6, "teacher": "...", "students": "...", "general": false }],
  "check": "...", "alignment": [{ "objective": "...", "phases": [2, 3], "questions": ["..."] }],
  "questionCount": 4, "assessmentProblem": null, "missingContent": [],
  "outcome": "NeedsTeacherReview",
  "toReview": [{ "id": "a1b2c3d4e5f6", "kind": "question", "reason": "Underdetermined", "text": "...", "detail": null, "blocksSharing": true }],
  "items": [{ "id": "def-1a2b3c4d", "kind": "Definition", "section": "Concepts", "text": "...", "status": "TeacherEdited", "basis": null,
    "rule": null, "reason": null, "references": ["S1"], "objectiveId": null,
    "evidence": { "reference": "S1", "sentence": "..." }, "serves": ["obj-1a2b3c4d"] }] }
```
```json
{ "kind": "preparation", "status": "Failed", "reason": "PreparationTooLong", "message": "...", "outdated": false,
  "edited": false, "canBuild": true, "openUrl": null, "downloadUrl": null,
  "warning": "AssessmentMissing", "warningMessage": "..." }
```

| Value | Meaning for the page |
|---|---|
| `chosenBy` | `Teacher`, `Ai`, or `Rules`: the model gave no usable recommendation and ORBIT's fixed rules chose. Never show `Rules` as AI |
| `general` | The phase still has ORBIT's general wording. Suggest editing it or regenerating Activities |
| `stage` | `Engagement`, `Explanation`, `Elaboration`, `Closing`. All four must exist, in this order |
| `alignment` | `questions` are the confirmed questions linked to that objective. Phases, and questions of a lesson that has no confirmed ones, are matched by shared words: an empty list means "please check" |
| `assessmentProblem`, output `warning` | `null`, `AssessmentMissing` (no confirmed question) or `AssessmentIncomplete` (an objective without a question). Show it next to the lesson and next to **every** download, with a link to the questions. The files themselves no longer say it on a slide or in the official form, only in the notes of the title slide. The preparation can also have the warning `PreparationOverOnePage`: its text needs more than the one page of the form. A `Ready` document with a warning is not complete |
| `outcome` | `Verified`, `TeacherReviewed` (complete, but a part rests on the teacher's own edit or approval: do not show it as verified by ORBIT), `NeedsTeacherReview`, `ContentIncomplete`, `AssessmentIncomplete`, or `NotRecorded` (a lesson from before these checks: do not show it as verified). Never show another value than `Verified` as finished |
| `toReview` | Teacher only. What waits for the teacher: a `line` of the lesson or a `question`. `reason` has a translated text `Review.Reason.<reason>`. Accept one with `POST /teacher/ai-studio/{id}/review/{itemId}/accept?version=...` (JSON, answers with the plan). To correct it, edit the section or save the question; the item then closes by itself. There is no "accept all" on purpose |
| `items` | Teacher only, optional to show. Every part of the lesson with its own id and `status`: `Verified`, `NotProven`, `TeacherApproved`, `TeacherEdited`, `NeedsReview`, `NotRecorded`, `NotRequired`. Never show `TeacherApproved` or `TeacherEdited` as verified. The accept address above also takes the id of an item that is `TeacherEdited`, `NotRecorded` or `NotProven`. `evidence` (the source sentence that supports the item) and `serves` (ids of its objectives) are optional and often null. Show the sentence as "from the source", never as proof. See LESSON-MODEL-CONTRACTS.md |
| output `warning` `LessonNeedsReview` | The file can be used, but `toReview` is not empty |
| `questionCount` | Questions that count for the lesson. Those that wait for review are not in it, nor in any document |
| `missingContent` | For the teacher only, never in a student view. Material the lesson does not have: `Explanation`, `Definitions`, `Symbols` (only when the lesson has a formula), `WorkedExample`, `Investigation`, `Procedure` (the activity has no steps and is not shown), `Materials`, `Variables`, `ResultsTable`, `ActivityConsistency` (its question, steps and variables are not about the same thing). `Formula` is no longer sent. Suggest regenerating `Concepts`, `Examples` or `Activities` |
| `hasPlan: false` | A lesson from before. Choosing a strategy adds a plan and keeps its activities |
| output `status` | `NotRequested`, `Waiting`, `Ready`, `Failed`. While the job runs, use the job tracker |
| `outdated` | The lesson changed after the preparation was made. Offer an update |
| `edited` | The teacher changed the preparation. Ask first, then send `replace=true` |

### Lesson page
- The lesson has three new sections: `Investigation` (the practical activity), `Resources` and `Differentiation`. Regenerate is not available for them; regenerating `Activities` (the existing route) rewrites all of them.
- `Concepts`, `Examples` and `Investigation` are made of labelled lines («القانون: ...», `Law: ...`). The slides are made from these lines. Show them as cards or tables if you like, but keep each label and its colon in the text you save. A line without a label is still kept as plain text.
- `Investigation` has a line «مصدر النشاط» / `Activity source`: suggested by ORBIT, or from the textbook. Keep it visible to the teacher.
- The order of `sections` follows the strategy: inquiry and discovery have `Activities` and `Investigation` before `Concepts` and `Examples`. Show them in the order you receive.
- Regenerating `Assessment` in a planned lesson generates confirmed questions and answers with `AssessmentOk`, `AssessmentPartial` or `AssessmentUnconfirmed`. The section is written from the questions, without answers.
- A new lesson already has its questions. Generation therefore takes longer than before; the job stays on `Generating`.
- Prefer a phase editor to the text box for `Activities`. The text box still works while each phase keeps its lines.
- The "Prepare" button: for a lesson with a plan it no longer starts an AI job (a small change was made in `Draft.cshtml`). Replace it with the `outputs` panel.
- `Draft.cshtml` has a plain list `#tl-review` made of existing components, so a teacher is never stuck. Design it as you like, but keep the texts, the form per item and the version field.
- Sharing can now answer `ShareUnverified` (a chosen section has a line that waits for review) or `ShareQuestionsUnverified` (no question may be sent yet).
- In the share dialog hide `Differentiation`; the server leaves it out anyway.

### Class and grade
- Offer only the classes whose `gradeId` is the grade of the chosen lesson (`Form` catalog: `assignments[].gradeId`), and clear the class when the lesson changes.
- The server refuses any other class, for every lesson: `errors.AssignmentId = "Status.AssignmentMismatch"`, or the job fails with `AssignmentMismatch`.

### PowerPoint styling (yours)
The student slides are made by `PresentationEngine/Adapters/StudentDeckBuilder.cs` (content and order) and drawn by `Rendering/Pptx/SlideRenderers.cs` (look). Please change only the second one, and `OrbitDeckTheme`.
- Three new layouts have a plain first look: `Question`, `Diagram` (native shapes) and `Chart` (native, editable, in `NativeChart.cs`).
- Related parts now share a slide, up to 12 slides for 45 minutes. The questions use the `Assessment` layout with their choices behind the question; a long or single one uses `Question`. The title slide holds the objectives, one per line, in its `Hook` box when they fit.
- Keep the direction of the arrows in `Diagram` and the numbers in `Chart`; both are scientific content. The caption that says "calculated, not measured" stays.
- Answers, phase roles, times and level notes stay in the speaker notes.
- To check: long text in the activity steps, the worked example boxes and the definition table, and the height of the table rows.

**Accepted when**
- The teacher enters the lesson once and sees the running total of minutes against the duration.
- A failed document never hides or replaces a ready lesson, and shows its own reason and retry.
- A recommendation can be read, edited and replaced.
- Old lessons and preparations still open, with edit, archive, share and export.
- A long wait is explained and the teacher can leave the page.

## 4. School reports (backend delivered 2026-12-22, ready to build against)

**Pages for Codex:** `/reports` (list) and `/reports/{key}`. They need a page route: add `Index` and `Show` actions that return a view, or ask Claude. `list`, `ask` and `test` are reserved words after `/reports/`. A navigation entry for the School role is also yours.
`/reports/test` is Claude's bare test page, Development only. Do not style it; it is removed once your pages are accepted.

| Route | Returns |
|---|---|
| `GET /reports/list` | `[{ key, title, description, url }]` |
| `GET /reports/{key}/data` | `ReportView` |
| `GET /reports/{key}/export.xlsx`, `.pdf` | File |

These addresses are for the School role. The teacher's are in "Teacher reports" and the platform admin's in "Platform admin reports" below. There is no `/print` route: the PDF covers it.

**Query string** (all optional, the same for data and exports): `school, year, from, to, grade, section, subject, teacher, status, search, sort, direction (asc|desc), page, pageSize (1-100, default 25)`. Without `year` the server uses the active year.

**`ReportView`**

| Field | Meaning |
|---|---|
| `key`, `title`, `description`, `generatedAt`, `scope` | Texts already in the page language |
| `filters[]` | `name`, `type`, `value`, `options[{ value, label, parent }]`, `dependsOn` |
| `facts[]` | `key`, `label`, `value` (may be null), `kind`, `note`, `previous` (platform admin reports only, otherwise null) |
| `columns[]` | `key`, `label`, `kind`, `sortable`, `countColumn`, `totalColumn` |
| `rows[]` | `values` by column key, optional `url` |
| `page`, `pageSize`, `totalRows`, `sort`, `direction` | Server-side |
| `charts[]` | `id`, `title`, `type` (`bar`, `line`, `stacked`), `xLabel`, `yLabel`, `unit`, `categories[]`, `series[{ name, values[] }]` |
| `notes[]` | Definitions and limits, always visible |
| `availability` | `Available`, `Empty`, `NotRecorded` |

- `kind`: `Text`, `Person`, `Number`, `Percent` (0 to 100), `Date` (`yyyy-MM-dd`), `Status`. A `Status` column `status` has the text in `status` and the stable code in `statusCode`; colour by the code.
- `null` means no data. Show a dash, never 0. The same holds for chart values.
- A percent column names its counts in `countColumn` and `totalColumn`. Show both, for example 57.1% (4 of 7).
- Filter types: `Search`, `School` (only for a manager of several schools), `Year`, `DateRange` (`from` and `to`), `Grade`, `Section` (`dependsOn: grade`; an option's `parent` is its grade), `Subject`, `Teacher`, `Status`. After a year change, clear grade, section, subject and teacher; after a grade change, clear section, subject and teacher; after a section change, clear subject and teacher. Then load the data again: the options come back limited to what fits, for example only the teachers who teach the chosen class. A value that does not fit is refused with 400.
- Facts and charts follow the filters but not the search. Search only narrows the table, and a note says so while a search is active.
- `recruitment` and `applications`: the subjects offered are those of the school's own vacancies. They have no year.
- `participation` has no `lessons` column or fact any more: use of the AI tutor is never shown for a named student. In `class-engagement` and `participation-trend` the column `lessons` is a group number in steps of five and is often `null`. Show a dash. It is not in their charts.
- `learning-topics` has no `correct` column any more, and `rate` has no `countColumn` or `totalColumn`. `students`, `sessions`, `completed` and `attempts` are "at least" numbers in steps of five. `rate` is one of 10, 20 … 90, where 10 means that much or less and 90 that much or more. Keep the column label as sent, because it says so.
- Submission figures have the same keys in `assignments`, `participation` and `class-engagement`, and as facts: `expected`, `submitted`, `rate`, `late`, `lateRate` (deadline passed only), `pending` and `early` (not due yet, and how many of these are already submitted). Show `pending` beside the rate, never inside it. In `assignments` a row has either the first five or the last two; the others are `null`.
- `participation`, `class-engagement` and `participation-trend` share the facts `students`, `active`, `activeRate`, `comments`. There is no combined score: do not build one. `participation` has a `status` column, because students who left are included. `class-engagement` can have a last row "Not placed", which is not in the chart.
- `participation-trend` counts by the day something was done. It has no submission rate. Keep it visually apart from the rates.
- **Visual first** (owner, 2026-12-24): summary indicators and charts first, the detailed table on demand (closed at first, easy to open, always available to keyboard and screen reader). Do not calculate chart values in the page.
- `Empty`: offer to clear the filters. `NotRecorded`: ORBIT holds no such data; show no zeros.
- `learning-topics`: a lesson worked on by too few students has only its name and subject; all its numbers are `null`. Show dashes and the note, never 0. This report has no `DateRange` filter any more, so build the filters from `filters[]` and not from a fixed list. The fact `students` can be `null` too.
- Errors: 400 validation problem (a wrong date order, or under `errors.filters` a choice that does not fit the others: show the text and offer to clear the filters), 403 no access, 404 unknown report or year, 422 too many rows for the file (read `detail`), 429 too many requests (120 per minute for reports, 20 for exports, 20 for analysis and questions; say "wait a minute" and keep the page as it is), 503 PDF not available (read `detail`).

**Keys:** `students`, `registrations`, `teachers`, `teaching`, `workload`, `classes`, `years`, `timetables`, `assignments`, `shared-lessons`, `participation`, `class-engagement`, `participation-trend`, `learning-topics`, `recruitment`, `applications`.

**Sample (shortened, invented values)**
```json
{ "key": "class-engagement", "title": "Section Engagement Comparison", "scope": "Example School · 2026/2027", "availability": "Available",
  "filters": [{ "name": "section", "type": "Section", "value": null, "dependsOn": "grade", "options": [{ "value": "…", "label": "Grade 9 A", "parent": "…" }] }],
  "facts": [{ "key": "rate", "label": "Submission rate", "value": 57.1, "kind": "Percent", "note": "4 of 7" }],
  "columns": [{ "key": "class", "label": "Class", "kind": "Text", "sortable": true, "countColumn": null, "totalColumn": null },
              { "key": "rate", "label": "Submission rate", "kind": "Percent", "sortable": true, "countColumn": "submitted", "totalColumn": "expected" }],
  "rows": [{ "values": { "class": "Grade 9 A", "submitted": 4, "expected": 7, "rate": 57.1 }, "url": null }],
  "page": 1, "pageSize": 25, "totalRows": 1, "sort": null, "direction": null, "notes": ["…"],
  "charts": [{ "id": "rates", "title": "Engagement by class", "type": "bar", "xLabel": "Class", "yLabel": "Rate", "unit": "%", "categories": ["Grade 9 A"], "series": [{ "name": "Submission rate", "values": [57.1] }] }] }
```
In Arabic only the texts change (`"title": "مقارنة تفاعل الشعب"`); keys and codes stay the same.

**Three engagement reports, also as tabs (owner's requirement of 2026-12-24, ready to build as reports; the owner still names the page that gets the tabs)**

| Tab, in this order | Arabic | Key and route (unchanged) |
|---|---|---|
| Student Engagement | مشاركة الطلاب | `participation` |
| Student Engagement Trends | تطور تفاعل الطلاب | `participation-trend` |
| Section Engagement Comparison | مقارنة تفاعل الشعب | `class-engagement` |

- The three reports are reachable from the existing Student Participation page through simple tabs, and stay in the central Reports section.
- Both places call the same `GET /reports/{key}/data` and the same export routes. No second query, calculation, filter list or access rule for the tabs. Take the tab names from `title`.
- **Deferred by the owner on 2026-12-24.** It does not block other work. The owner will name the exact page. Do not assume that it is Academic Monitoring, and build no tabs before that.
- On a teacher's page call the same three keys under `/teacher/reports`. Pass the page's school as `school`.

**Teacher reports (backend delivered 2026-12-24, ready to build against)**

| Route | Returns |
|---|---|
| `GET /teacher/reports/list` | As above, with `url` under `/teacher/reports` |
| `GET /teacher/reports/{key}/data` | `ReportView` |
| `GET /teacher/reports/{key}/export.xlsx`, `.pdf` | File |

Pages for Codex: `/teacher/reports` and `/teacher/reports/{key}`. `list` and `test` are reserved words. `/teacher/reports/test` is Claude's bare test page, Development only: do not style it, it is removed once your pages are accepted. Questions about the figures go through the assistant in section 5b.

| Key | Shows | Charts |
|---|---|---|
| `my-classes` | One row per class and subject: students, assignments, submission, released evaluations | `rates` bar, `results` bar |
| `assignments` | Assignment performance: submission, average evaluation, waiting for evaluation | `by-subject` bar, `by-assignment` bar with two series (latest 15, oldest first) |
| `participation` | One row per student. The row's `url` opens the student report | `spread` bar |
| `student` | One student: every assignment with status and released evaluation | `compare` bar (student and class), `results` line, `activities` stacked by week |
| `class-engagement` | Own classes compared | `rates` bar |
| `participation-trend` | Activity by week | `active` line, `activities` stacked |

- Same query string and `ReportView` as above, plus `student`. Filter type `Student` (`dependsOn: section`, an option's `parent` is the class). Its label is name, class and code: make it searchable, because two students can have the same name. After a change of year, grade, class or subject, clear `student`.
- `filters[].required` is true for `student`. Without a value the report is `Empty` with no facts: show "choose a student", not "clear the filters".
- All options are the teacher's own years, grades, classes, subjects and students. There is no `Teacher` filter. Any other value is refused with 400, a year without an own class with 404.
- `student`: facts `student`, `class` and `enrollment` are texts. `classRate` is the rate of the class for the same assignments. `statusCode` is `Submitted`, `Late`, `Missing` or `Open`. `result` is the released evaluation in percent.
- `evaluated`, `average` and `waiting` exist for teachers only. `average` is not an official grade: keep it apart from the submission rate and never combine the two.
- No teacher report has the column `lessons`, and `learning-topics` is not offered. Nothing about the AI tutor is in these reports.
- 403 also when the school switched basic reports off for this teacher.

**Accepted when**
- Filters, sort and page are in the address, so refresh, back and sharing work. Exports use the current address.
- Every chart has a table or text alternative. Wide tables stay usable at 390 px.
- Every report works with AI switched off.
- No links for attendance or official grades.

**Platform admin reports (backend delivered 2026-12-24, ready to build against)**

Role Admin. `GET /admin/reports/list`, `/admin/reports/{key}/data`, `/admin/reports/{key}/export.xlsx`, `/admin/reports/{key}/export.pdf`. Same `ReportView`, errors and limits as above. Questions about the figures go through the assistant in section 5b.

| Key | Filters in `filters[]` |
|---|---|
| `accounts` | search, school, role, status, from, to |
| `platform-growth` | from, to |
| `schools` | search, status, from, to |
| `school-requests` | search, status, from, to |
| `academic-activity` | school, from, to |
| `subscriptions` | search, plan, status |
| `payments` | search, provider, status, from, to |
| `audit-log` | search, category, from, to |
| `recruitment`, `applications` | school, search, from, to, subject, status |

- New filter types `Role`, `Plan`, `Provider`, `Category`: single choice, with their options in `filters[]`. `School` is a long list here: use a searchable dropdown with "All". After a change of school, clear `subject`.
- `previous` in a fact is the same figure for the equally long period before. It is filled only when `from` is set. The note already says it in words, and `notes[]` names the days. Show the difference neutrally; do not colour a decrease as bad.
- `payments`: `revenue` is null today because ORBIT has no live payment provider. Show a dash and its note, never 0. Test amounts have keys such as `testCollected-USD`, one set per currency. Keep the word "test" from the label visible, and never add currencies together.
- `schools`: `rate` is null when too few students had work due. Show a dash; the reason is in `notes[]`.
- `audit-log`: the column `time` is Amman time. Sort by `date`; it includes the time.
- `applications` has no applicant column for the admin.
- Row links: `accounts` to `/admin/users/{id}`, `schools` to `/admin/schools/{id}`, `school-requests` to `/admin/school-reviews/{id}`. Other rows have none.
- Do not repeat these figures on new pages. The existing admin pages stay until the owner decides.

## 5. Report analysis (contract delivered 2026-12-22, written explanation switched off)

Placed beside or below a report, never in place of it. Both routes need the antiforgery header `RequestVerificationToken`.
- `POST /reports/{key}/analysis` with the report's query string. No body.
- `POST /reports/ask` with JSON `{ "question": "…", "school": null }`, up to 500 characters.

| Field | Meaning |
|---|---|
| `status` | `Ready`, `NotEnoughData`, `NoMatchingReport`, `Unavailable`, `Refused` |
| `message` | Text for every status except `Ready` |
| `reportKey`, `reportUrl` | The report that supports the answer, already filtered and sorted |
| `evidence[]` | `label`, `value`: figures calculated by the server. Sent even when the explanation is off |
| `summary` | Plain text, null until a model is approved |
| `findings[]` | `text`, `evidence[]`, `kind` (`Pattern`, `Change`, `Difficulty`, `Engagement`) |
| `suggestions[]` | Follow-up for a person to consider |
| `period`, `definitions[]`, `limitations[]` | Always visible |

- Until activation expect `Unavailable`, `NotEnoughData` or `NoMatchingReport`. A useful page now: the question, the link to the report and the evidence.
- Later: label the text as AI-written and show the evidence next to each finding.
- Do not turn suggestions into one-click actions about a student or teacher. Do not colour people as good or bad. Keep engagement separate from achievement.

### 5b. The assistant for all roles (final contract, 2026-12-24)

One component for all pages in the table of `REPORTS-STAGE-5-2026-12-24.md`. It replaces `POST /reports/ask` on new pages. The routes are approved and ready.

| Role | Page keys |
|---|---|
| School | `school-dashboard`, `school-reports`, `academic-monitoring`, `school-academic-year`, `school-recruitment` |
| Teacher | `teacher-dashboard`, `teacher-reports`, `teacher-assignments` |
| Admin | `admin-dashboard`, `admin-reports`, `admin-commercial`, `admin-schools` |
| Student | `student-dashboard`, `student-assignments` |

- `GET /assistant/pages/{page}`: `page`, `report`, `questions[]` in the page's language. 404 for a page of another role: show nothing.
- `POST /assistant/ask`, JSON, header `RequestVerificationToken`:

```json
{ "question": "…", "page": "teacher-reports", "report": "my-classes", "filters": { "section": "guid", "from": "2026-10-01" } }
```

`report` and `filters` are what is open and selected on the page, with the names of the report's query string. Leave out empty ones. Never send a user or a role. An answer can take up to two minutes: show progress and let the person cancel.

| Field | Meaning |
|---|---|
| `status` | `Answered` (written by a model), `Calculated` (figures only), `NoData`, `NoMatchingReport` |
| `message` | Text for every status except `Answered` |
| `summary`, `findings[]`, `suggestions[]` | Plain text, only for `Answered`. Each finding has `text` and `evidence[]` |
| `figures[]` | `id`, `label`, `value`, `source`. Always calculated by ORBIT |
| `missingData[]` | What has no data. Show as missing, never as 0 |
| `followUp[]` | `name`, `class`, `signs[]`, `url` (null for a student) |
| `charts[]` | The same form as the charts of a report. A null point is a gap |
| `sources[]` | `key`, `title`, `scope`, `filters[]`, `availability`, `url` (null for a student) |
| `definitions[]`, `limitations[]`, `writtenByAi` | Always visible. When `writtenByAi` is true, label the text as AI-written |

Example (shortened):

```json
{
  "status": "Calculated", "message": "The written answer is not switched on. …", "summary": null, "findings": [], "suggestions": [],
  "figures": [{ "id": "E1", "label": "Submission rate", "value": "36.8% (7 of 19)", "source": "My classes" }],
  "missingData": ["My classes: Average evaluation"],
  "followUp": [{ "name": "…", "class": "Grade 9 A", "signs": ["Submitted 1 of 3 assignments that were due"], "url": null }],
  "charts": [], "sources": [{ "key": "my-classes", "title": "My classes", "scope": "…", "filters": [{ "name": "year", "value": "2026/2027" }], "availability": "Available", "url": "/teacher/reports/my-classes?…" }],
  "definitions": ["…"], "limitations": ["…"], "writtenByAi": false
}
```

- Today written answers are off, so expect `Calculated`, `NoData` or `NoMatchingReport`. Build the page for `Answered` too: nothing in the contract changes when they are switched on.
- `value` is finished text. Do not calculate with it and do not reformat it.
- `message` can say that a question may contain a name and was not sent. Show it as information, not as an error. Put the person, class and subject pickers beside the question field, so that nobody has to type a name.
- Follow-up heading: "Academic follow-up indicators" / "مؤشرات المتابعة الأكاديمية". Never "learning difficulties". The rule stands in `definitions[]`; its numbers can change, so do not write them into the page.
- No conversation history: every question stands alone. Do not design a chat with earlier messages.
- 400: a filter is no longer valid (`errors.filters`). 403: no access. 404: unknown report. 429: too many questions.
- Offer the suggested questions as buttons, before free text. They work without a model.
- `followUp` is a sign to look, not a judgement: no red names, no ranking, no automatic message.

## 6. Delivered per phase by Claude
Final routes and field names, sample JSON in both languages, resource keys, the list of statuses, and manual test steps for the owner.
