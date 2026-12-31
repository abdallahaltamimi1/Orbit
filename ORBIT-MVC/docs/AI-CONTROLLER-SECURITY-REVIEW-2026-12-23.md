# Security review: the four controllers missing from the AI allowlist

**Date**: 2026-12-23. **Status**: the four proposals were **approved and implemented** on 2026-12-23, see section 6. Sections 1 to 5 describe the state before that.

## 1. Result

The check "no other controller depends on the AI engine or its services" (`AdminSecurityChecks.cs`) names `ReportsController`, `StudentAiTutorController`, `TeacherLessonPlanController` and `TeacherLessonTestController`.

**No way to reach another person's or another school's data was found.** This was read in the code down to each query, and tested with the real controllers and an isolated database. Four smaller points need a decision (section 4).

All four have in common:

- One role only, set on the class. No action is anonymous.
- A suspended account, or one with a changed security stamp, is signed out on its next request (`OrbitAuthentication.ValidateAccount`).
- The user id comes from the signed-in account, never from the request.
- Every POST needs an anti-forgery token.

## 2. The controllers

### ReportsController: role School

| Endpoint under `/reports` | Purpose | Rate limit |
|---|---|---|
| GET `list` | The reports this manager may open | none |
| GET `{key}/data` | One report | none |
| GET `{key}/export.xlsx`, GET `{key}/export.pdf` | Files | 20 per minute |
| POST `{key}/analysis`, POST `ask` | Calculated figures, no model | none |

- **Ownership**: every action goes through `ReportService.ContextAsync`. It accepts only an approved school where the person is an active manager, and needs the plan feature `BasicReports`. An id of another school gives 403, an academic year of another school 404.
- **Data**: the database queries of the reports all use the school of that check. They return names, classes, submissions, applications and similar records of that one school. From the tutor they return counts, never what a student wrote.
- **AI**: none today. `IReportExplainer` is the inactive one. The check names this controller because of `LessonPreparationPagination`, which only turns Word into PDF but lives in an AI namespace.

### StudentAiTutorController: role Student

| Endpoint under `/student/ai-learning` | Purpose | Rate limit |
|---|---|---|
| GET `tutor/options` | Lessons the student may choose | none |
| GET `tutor/sessions` | The student's own sessions | none |
| GET `{id}/tutor` | One session | none |
| POST `tutor/start`, `{id}/tutor/open`, `{id}/tutor/turn` | Work with the tutor, can call the model | `ai-chat`, 8 KB per request |

- **Ownership**: `EnterAsync` needs the switch `StudentLearning` and the student role. `StudentAiLearningService.GetAsync` then needs the same student, the same school and the student's grade. Anything else is 404.
- **Data**: the student's own sessions and approved sources. The expected answer of an open question stays on the server.
- **AI**: yes, with the credit check first. The hosted model is possible only for a listed test account, with listed sources, after the student agrees in that session.

### TeacherLessonPlanController: role Teacher

| Endpoint | Purpose |
|---|---|
| GET `/teacher/lessons/strategies`, POST `.../strategies/preview` | Strategies and their times, no lesson data |
| GET and POST `/teacher/ai-studio/{id}/plan`, POST `.../plan/strategy` | Read and change the plan |
| POST `/teacher/ai-studio/{id}/review/{itemId}/accept` | Accept one open point |
| GET `/teacher/ai-studio/{id}/outputs`, POST `.../outputs/{kind}` | The Word preparation and the slides |

- **Ownership**: `TeacherStudioAccess.EnterAsync` needs the switch, an active teacher and one clear school. `TeacherStudioService.GetAsync` then needs the same teacher and school. Anything else is 404. The saves of a plan or an acceptance also need the current version.
- **Data**: the teacher's own lessons.
- **AI**: these actions call no model. They use the lesson that is already saved. There is no rate limit.

### TeacherLessonTestController: role Teacher

One GET, `/teacher/lessons/test`: an undesigned page for testing by hand. It answers 404 outside the environments Development and AreaMigrationTest, and has the same ownership check as above. It shows the teacher's own lessons and calls no model.

## 3. How it was tested

New: `tests/AiIntegrationChecks/ControllerBoundaryChecks.cs`, run with `--boundaries` and as part of the full suite. It does **not** allow the controllers in the other check.

| Attempt | Answer |
|---|---|
| A manager asks for another school: list, data, Excel, PDF, analysis, question | 403, six of six |
| Removed manager, manager of an unapproved school, teacher, student or admin, each with a School role claim | 403 |
| Year of another school, class of another school as a filter | 404, empty report |
| All 16 reports of two schools compared | no name of the other school |
| Other teacher of the same school, teacher without a school, teacher of two schools, owner under another role: seven lesson actions each | 404, and the lesson is unchanged |
| Other student, teacher, own school manager: read, open or answer a tutor session | 404 |
| A student who is not listed asks for the hosted model | 403 |
| Feature switched off; test page in Production and Staging | 404 |

**Full suite after this work**: 1138 passed, 1 failed. The one failure is the allowlist check itself.

**Limits of these tests**: they call the controllers directly, so the role attribute, the anti-forgery token and the rate limits are checked as present, not by a real web request. For five reports (registrations, classes, years, participation over time, learning topics) the test data holds nothing that would show a leak. Their queries were checked by reading.

## 4. Points found

| # | Point | Weight | Proposal |
|---|---|---|---|
| S1 | The check looks for AI namespaces only. `Orbit.Web.Reports.Analysis` is not one, so `ReportsTestController` uses the analysis unseen. With a real model behind it, that would stay unseen | Medium, before a model is connected to reports | Extend the check to that namespace |
| S2 | No rate limit on report data, analysis and questions, or on building lesson files | Low | Use the existing limits `report-export` and `ai-chat` |
| S3 | "Learning difficulty by lesson" shows a rate from three attempts, even when they come from **one** student. With a class filter a manager could tell who it is | Low, privacy | Show no rate for fewer than five students |
| S4 | The two development test pages are part of the product | Low | Remove them when Codex's pages are accepted |

## 5. Proposed change, not made

Not a plain exception by name. Each controller would be allowed only with **exactly** the AI services it has today, so a new one makes the check fail again:

```csharp
// Reviewed 2026-12-23, see docs/AI-CONTROLLER-SECURITY-REVIEW-2026-12-23.md. A new AI service in one of them needs a new review.
var reviewed = new Dictionary<Type, Type[]>
{
    [typeof(ReportsController)] = [typeof(ReportAnalysisService), typeof(LessonPreparationPagination)],
    [typeof(ReportsTestController)] = [typeof(ReportAnalysisService)],
    [typeof(StudentAiTutorController)] = [typeof(AiFeatureService), typeof(IAiPrincipalResolver), typeof(StudentAiLearningService), typeof(AiCurriculumService)],
    [typeof(TeacherLessonPlanController)] = [typeof(TeacherStudioAccess), typeof(TeacherStudioService), typeof(LessonOutputService)],
    [typeof(TeacherLessonTestController)] = [typeof(TeacherStudioAccess), typeof(TeacherLessonCatalog), typeof(TeacherStudioService)]
};
```

`ReportsTestController` is in the list because S1 makes the check see it.

### Approved by the owner on 2026-12-24 for reporting stage 5

`ReportAssistantController` (roles School, Teacher, Admin, Student) is in the list with exactly its two services. A third one makes the check fail:

```csharp
[typeof(ReportAssistantController)] = [typeof(ReportAssistant), typeof(IAiPrincipalResolver)],   // read-only questions about figures
```

It reads only, takes the role from the sign-in, needs the antiforgery token, is limited to 20 questions a minute, and leaves every access check to `ReportService`. Details: [REPORTS-STAGE-5-2026-12-24.md](REPORTS-STAGE-5-2026-12-24.md).

## 6. What was implemented

Code and explanation: [AI-LESSON-ENGINE-PHASE-3-2026-12-23.md](AI-LESSON-ENGINE-PHASE-3-2026-12-23.md), part A.

| # | Result |
|---|---|
| S1 | The check covers `Orbit.Ai`, `Orbit.Web.Ai` and `Orbit.Web.Reports.Analysis`, in constructors, in actions and inside options. Each of 21 controllers has its exact list. Two more were found: `LessonPlansController` and `PublicController`, both harmless |
| | `ReportsController` no longer needs `LessonPreparationPagination`. It uses `IPdfConverter`, so it was removed from the list instead of allowed |
| S2 | New limits per person and minute: `report-read` 120, `report-analysis` 20, `lesson-files` 30 |
| S3 | No learning result for fewer than five students, also when it could be found by subtraction |
| S4 | The test pages stay until Codex's pages are accepted. The check knows exactly four and fails for a new one. The fourth, `TeacherReportsTestController`, was approved by the owner on 2026-12-24. It receives no AI service |

**What is still possible**: comparing the same report on two days, groups where everybody has 0% or 100%, and the number of AI lessons per named student in the participation report (no results).

Addressed on 2026-12-24 in reporting Stage 1, see [REPORTS-STAGE-1-2026-12-24.md](REPORTS-STAGE-1-2026-12-24.md).

**Integration suite afterwards**: 1152 passed, 0 failed, 0 skipped. The allowlist check passes. With the student limit lowered on purpose, six privacy checks fail, so they do test the rule.

## 7. SmartReportsController ("AI Reports"), reviewed 2026-12-28

**Decision: in the list, approved by the owner on 2026-12-28 after this review.** It receives exactly two AI services, `SmartReports` and `IAiPrincipalResolver`. The approval does not cover sending real school or student data to an external model.

| Endpoint | Reads or changes | Limits |
|---|---|---|
| `GET /reports/ai` | The page. No data of the school | `report-read` 120 a minute |
| `GET /reports/ai/filters` | Names of years, grades, sections, subjects and teachers of the manager's own school | `report-read` |
| `GET /reports/ai/history` | Titles and requests of the person's own reports | `report-read` |
| `POST /reports/ai/create`, `POST /{id}/again` | Reads the school, writes one row in `ai.SmartReports` | `report-analysis` 20 a minute, 16 KB, 600 letters, one report at a time |
| `GET /{id}` | One kept report | `report-read` |
| `GET /{id}/export.xlsx`, `.pdf` | The same report as a file | `report-export` 20 a minute, PDF row limit |
| `POST /{id}/delete` | Deletes the row | `report-read` |

| Question | Answer |
|---|---|
| Who | `[Authorize(Roles = "School")]` on the class. The person comes from the sign-in through `IAiPrincipalResolver`, never from the request. A suspended account or a changed password ends the session on the next request |
| Which school | `ReportService.OpenAsync` on every operation: approved school, active manager, a plan with reports. An id of another school, grade, class or teacher is refused |
| Whose report | Owner and school are part of every query. A report id alone opens nothing. The right to the school is checked again **before** the stored report is read, so a manager who lost the school loses the old reports too |
| Forged requests | `[AutoValidateAntiforgeryToken]`, and `no-store` on every answer |
| SQL | The request is matched with closed lists of measures and groups. No text becomes SQL, and all queries have parameters |
| What a model may do | It chooses from the closed lists and writes sentences with marks such as `{{E1}}`. ORBIT puts the calculated number in. A sentence with its own number, HTML or a cause refuses the whole text |
| What a model receives | Aggregated figures, with names replaced. An external model only with `SyntheticDataOnly` **and** an account in `HostedTestUserIds`, as before. A final check refuses a prompt that still holds a name |
| Failure | The calculated report stays, marked as an automatic summary, with the reason. No text is invented |
| Output | The page writes text, never HTML. Excel cells hold no formulas |
| Log | Create, download and delete: id, school, person. Never the request or a figure |

**Found and corrected in this review**

| # | Finding | Correction |
|---|---|---|
| R1 | Delete checked the owner but not whether the person still manages the school | The same check as opening |
| R2 | Each change of a report added its words to the earlier request without a limit | At most 1500 letters, the latest stay |

**Known limit**: "one report at a time" is kept in the memory of one server. With several servers, one person could make one report on each. The limits per minute still apply.

### The kept reports (`ai.SmartReports`)

Names and student numbers are not stored. The row holds a mark with the id, and the name of today is put in when the report is opened. A person who is no longer in the school's records is no longer named. People outside the school, such as job applicants, are never named in a kept report. Deleting removes the row, and rows older than the configured period (90 days) are closed at once and removed once a day. A short name of one letter, and a name typed with another spelling than in the records, is not recognized and stays as typed.

## 8. LearningRecommendationsController, reviewed separately 2026-12-28

**Decision: approved and in the list since 2026-12-28.** The owner asked for the review to be completed and for the entry once authorization and isolation were verified. It is not part of AI Reports.

It has one `GET` for the Student role and receives `AiFeatureService`, `IAiPrincipalResolver` and `StudentAiLearningService`.

| Question | Answer |
|---|---|
| Who | Student role, active account without a pending password change, feature switch, 20 requests a minute, `no-store` |
| Which session | Only the student's own, through `StudentAiLearningService.GetAsync` (same student, same school, same grade) |
| What it suggests | Posts and videos the student may already open (`ChannelReadAccess`). No assignments, answer keys or drafts |
| What a model receives | Embeddings on the local model only. An external provider is refused. Chat texts, answers and quiz keys are never embedded |
| Output | Razor encodes everything |

No way to another student's data was found. One small point: the preview pictures of YouTube videos are loaded from `i.ytimg.com`, so the student's browser contacts Google (without a referrer).

The checks cover: the lesson of another student, a student outside a private channel, drafts, removed videos, another role, a closed account, a pending password change and the switched off feature. The entry:

```csharp
[typeof(LearningRecommendationsController)] = [typeof(AiFeatureService), typeof(IAiPrincipalResolver), typeof(StudentAiLearningService)],
```

## 9. AI Reports for teachers and the platform admin, 2026-12-28

The owner asked for the existing AI Reports to serve these two roles too. There is still one engine (`SmartReports`); `TeacherSmartReportsController` (`/teacher/reports/ai`) and `AdminSmartReportsController` (`/admin/reports/ai`) only name their role and receive `SmartReports` and `IAiPrincipalResolver`.

| Question | Teacher | Platform admin |
|---|---|---|
| Who | Role on the controller, the same role again in `SmartReports`, then the database check of the standard reports | The same, with an active Admin account |
| Which data | Only the pairs of class and subject the teacher teaches now; published content of the teacher only | The existing admin reports, plus counts of AI usage without names or texts |
| Kept reports | `ai.SmartReports`. They close when a class in them is no longer taught | Memory of the server for a few hours, because the table belongs to schools. No migration |
| Other roles | A report never opens in another role, also not for its owner | The same |

What a model outside ORBIT may get, now for all three roles (`SmartPrivacy`): totals of groups of at least five people. Rows about a student or a teacher, tables with a smaller group in them, counts of one to four and the rates beside them stay inside. The switches `SyntheticDataOnly` and `HostedTestUserIds` are unchanged and are asked first. A local model still gets every figure, with numbers in place of names.

Checks: `AiIntegrationChecks --smart-roles`, with stand-in models only.

## 10. AcademicYearsController and the Smart Timetable instructions, reviewed 2026-12-30

**Decision: in the list since 2026-12-30, after two gaps were closed.** The owner asked for the review to be completed without weakening its requirements.

The controller receives one AI service, `SchedulingAi`. `POST .../planning/instructions` uses it to turn one sentence of the manager into rules. `GET .../planning` only asks whether it is switched on. Everything else in the controller works without AI.

| Question | Answer |
|---|---|
| Who | School role on the controller, manager of exactly this school (`SchoolAccess`), and once more in `SchoolAiAccess`: same school, active account, no pending password change |
| Which data | The academic year must belong to the school (404) and must not be archived. The text has 4 to 600 characters. Anti-forgery token on every change |
| What a model receives | The sentence, and the names of subjects, grades, classes and rooms with labels. No timetable, no list of people, no school name |
| Names | Teachers become `[T1]`. Every other word that is not certainly ordinary becomes `[N1]`, also in the names of classes and rooms. A teacher's name that is unclear is asked about first, and then nothing is sent |
| Output | JSON of a closed list. Only labels that were sent, only words quoted from the sentence, and each rule passes the same check as a rule from the page. The page shows it as text, never as HTML |
| What it changes | Nothing. The manager sees the rules and adds them |
| Limits | 20 a minute for each person, the AI quota, one correction, 40 seconds for each call. The usage log holds no text |
| Switches | Off by default, only in Development and AreaMigrationTest. A model outside ORBIT also needs `ExternalAllowed` and `HostedAllowed` |

What was wrong and is fixed:

1. Only teachers' names were hidden. The name of a student, a parent or anybody ORBIT does not know could reach a model outside ORBIT. The whole sentence now goes through `QuestionMask`, the same rule as for the chat.
2. The action had no limit per minute, unlike the other AI actions.

One small point stays: `QuestionMask` keeps words that are certainly ordinary. A person whose name is only an ordinary word, written without a title and without a capital letter, could still be read as that word. The chat has the same limit.

The checks are in `AiIntegrationChecks --scheduling-engine` (names of students, parents and unknown people, the way back to the manager, the limit). They use stand-in models only. The entry:

```csharp
[typeof(AcademicYearsController)] = [typeof(SchedulingAi)],
```
