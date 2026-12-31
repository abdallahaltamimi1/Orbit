# ORBIT: AI and reporting, assessment and implementation plan

> Reports and report analysis (phases 4 and 5 here) are superseded by [ORBIT-REPORTING-ROADMAP-2026-12-24.md](ORBIT-REPORTING-ROADMAP-2026-12-24.md) where the two conflict.

Date: 2026-12-22. Baseline: `orbit-mvp-integration` at `6f4bc2c` plus the uncommitted work listed in Phase 0.
Method: code reading, read-only database counts and public NVIDIA documents. No application code changed, no test run, no AI call.
Status: approved by the owner on 2026-12-22, with the decisions in section 7. The frontend contracts are in `CODEX-AI-REPORTING-FRONTEND-REQUIREMENTS-2026-12-22.md`.

## 1. Main findings

1. **Much of the foundation exists.** Provider routing per task, a job queue, grounded generation with verification, student sessions, lesson export, sharing and 25 read-only record queries can all be reused.
2. **The tutor is the largest gap.** Today a student gets a generated lesson and one set of two practice questions. There is no turn-by-turn loop, no misconception record, no difficulty change and no mastery estimate.
3. **Speed decides whether the tutor feels interactive.** On this computer the local model took 3.5 and 11 minutes for the two completed student lessons, and 79 to 133 seconds for an assistant answer in earlier measurements. A tutor that waits that long per turn is not a conversation.
4. **NVIDIA's free trial does not cover real students.** Its terms forbid personal information and production use, and allow submitted content to be used to improve NVIDIA's models. It suits evaluation with synthetic text.
5. **There is no central reporting.** Only the platform admin has a report page (four categories, CSV). There is no Excel export anywhere.
6. **Little data exists for some reports.** Attendance has no records, and sign-ins are not stored.

## 2. NVIDIA models (documentation only)

No NVIDIA key exists on this computer and no call was made. Availability for a given account, real limits, speed and Arabic quality are therefore **unverified**.

| | Nemotron 3.5 Super VL 120B | GLM-5.3-Flash | Nemotron 3.5 Lightning 30B |
|---|---|---|---|
| Hosted API shown on NVIDIA's page | Yes | Yes | Yes |
| Arabic listed as supported | No (only as pretraining web data) | No language list | No |
| Structured output listed (no page names the request parameter) | Yes | Yes | Yes |
| Reasoning control | `enable_thinking` true/false | effort low/high/max, no documented off switch | `enable_thinking`; "false" not documented |
| Context | Page conflicts: 1M and 262K | 1M | 1M |
| First role to evaluate | Lessons, report analysis | Tutor, lessons | Short tutor turns, speed |

Limits: NVIDIA's terms say use may be limited but give no number. Forum users report 40 requests per minute and 1,000 credits; this is not official. Check the account page after sign-in.

Trial terms (version of 19 September 2025), points that matter to ORBIT:
- 1.2 and 1.4: internal testing and evaluation only, not production.
- 2.6(a) and 4.3: no personal data, confidential data, or data covered by privacy law.
- 2.2: you need the rights to any text you submit. This includes textbook passages.
- 2.3 says content is not kept after a session, but 3.3 allows User Content and Generated Content to be collected to improve NVIDIA products, including AI models. Assume submitted text can be kept.
- 4.2 restricts making the service or its output available to others. Read it before showing live NVIDIA output to a committee.

Sources: [Super VL](https://build.nvidia.com/nvidia/nemotron-3.5-super-vl-120b-a12b), [GLM](https://build.nvidia.com/z-ai/glm-5-3-flash), [Lightning](https://build.nvidia.com/nvidia/nemotron-3.5-lightning-30b-a3b), [trial terms](https://assets.ngc.nvidia.com/products/api-catalog/legal/NVIDIA%20API%20Trial%20Terms%20of%20Service.pdf).

## 3. Feature map

Status: **Ready** = implemented, **Part** = usable base with gaps, **Missing** = not found.

| Requirement | Status | What exists | Gap |
|---|---|---|---|
| Hosted provider support | Part | `OpenAiCompatibleChatProvider`, routes per task, pacing, zero-cost guard | Cannot send `enable_thinking`; no NVIDIA entry |
| Privacy for hosted providers | Part | School material and records stay local; textbook text needs a separate switch | A student's own typed text is **not** blocked when a student task is routed to a hosted provider |
| Curriculum retrieval | Ready | Hybrid search, citations, "not covered" result | Live data has one Grade 9 Physics book and no unit or lesson entries, so lesson titles are typed |
| Explain, simplify, example, ask | Ready | `StudentAiLearningService` | Student-triggered buttons, not a guided loop |
| Check understanding | Part | 2 questions per session (MC, short), hints, 3 tries | No numerical or conceptual kind, no new question after a mistake |
| Misconception | Part | A guess written with the question | Not based on the student's answer, not stored |
| Adaptive difficulty, mastery, progress | Missing | `CorrectCount`, `AttemptCount` | All of it |
| Verified quizzes | Part | Backend complete, switched off | Last recorded run: 6 of 39 questions kept, 0 of 4 quizzes completed |
| Resume and history | Part | Sessions, scene position, latest 30 | No per-step or per-concept history |
| Teacher lesson generation | Ready | `TeacherStudioService`, drafts, editing, archive, sharing | See lesson reliability in section 6 |
| Ministry preparation | Ready | Official template, Word and PDF | Separate entry point and separate generation |
| Preparation consistent with lesson | Missing | `ContinueAsPreparationAsync` | Reuses only the title and settings, not the lesson's objectives, evidence or activities; no stored link |
| PowerPoint | Ready | Built from the saved lesson without AI | No stored success or failure |
| Admin reports | Part | `/admin/.../reports`, CSV | No Excel/PDF, AI usage, jobs or credits |
| School, teacher and student reports | Missing | Queries exist inside pages and `Ai/Records/*Tools.cs` | No report pages, filters or exports |
| Questions about data | Part | `RecordAssistant`: server picks a fixed query, values inserted by server | Active year only, no comparison, Development only |
| Report interpretation, engagement | Missing | `RecordAnswerValidator` pattern | All of it |

### Data available for reports (ORBIT_Development, 22 December)

| Data | Rows | Consequence |
|---|---|---|
| Students / enrollments / teachers | 33 / 33 / 28 | Reports are possible; 8 schools have enrollments |
| Academic years | 64 | Year comparison is possible in structure, thin in content |
| Assignments / submissions / results | 13 / 7 / 7 | Small numbers: percentages must show their counts |
| Attendance records | 0 | Report must say "No attendance recorded" |
| Vacancies / applications / interviews | 4 / 3 / 3 | Possible |
| AI usage log / jobs | 94 / 18 | Possible |
| AI credit transactions | 0 | Report must say "No credit activity" |
| Sign-in history | Not stored | "Platform activity" can use recorded actions only |

## 4. Phases

Every phase ends the same way: build check only, then a report with changes, URLs, configuration, manual test steps, expected results and limitations. The owner tests and accepts. Database changes are written as migrations but applied to `ORBIT_Development` only after explicit approval, with a verified backup.

### Phase 0: finish what is pending
- **Existing:** school verification workflow, workspace redesign and lesson correction fix, all uncommitted. The school code needs three new tables.
- **Work:** apply the approved migration, publish the redesign, commit with approval.
- **Dependency:** every later phase edits some of the same files. Starting before this is settled makes review and undo harder.
- **Risk:** the current source must not run against the main database until its migration is applied.
- **Accepted when:** the owner confirms the pages work and the work is committed.

### Phase 1: NVIDIA evaluation kit
- **Reuse:** hosted adapter, `TokenPacer`, the synthetic Arabic evaluation tool from 19 December, existing verification rules.
- **Backend:** add one option for extra request fields (`enable_thinking`); add an `nvidia` example entry; close the student-text gap with a switch that is off by default.
- **Evaluation tool:** 12 synthetic cases per model: 3 tutor turns, 2 answer evaluations, 2 misconception cases, 2 lesson parts, 1 calculation, 1 "not covered", 1 report interpretation. Half Arabic. Hard cap of 60 requests per model.
- **Recorded:** accepted by ORBIT's rules, valid JSON, right language, median and slowest time, tokens, errors.
- **Database:** none. **Tests:** adapter request and privacy guard checks are written, not run.
- **Dependency:** the owner creates the key, stores it encrypted outside Git and runs the tool.
- **Risks:** no official Arabic support; trial limits; model withdrawn without notice.
- **Accepted when:** the owner has a results table and chooses a model per workload, or keeps the local one.
- **Suggested bar for switching:** no accepted scientific error, at least 90% valid JSON, Arabic readable to the owner, median tutor turn under 10 seconds.

### Phase 2: adaptive tutor
> Approved for the experimental demonstration on 2026-12-23, with [documented content limitations](AI-SCIENTIFIC-CONTENT-LIMITATIONS.md).

- **Reuse:** sessions, retrieval, citations, verifier, `CalculationCheck`, `PracticeKeyVerifier`, `ShortAnswerMatches`, charge-after-save rule.
- **Backend:** a small `TutorService`. The server owns the state; the model only writes one short piece at a time.

```
Explain -> Example -> Question -> Evaluate
  correct -> harder question, or next concept -> ... -> Summary
  wrong   -> name the gap -> explain differently -> new example -> new question
  3 wrong in a row -> suggest a break or a simpler concept, never an endless loop
```

- **Evaluation:** choices and numbers are checked by C#. Short and conceptual answers are first compared with the verified answer, then judged by the model against it. If the judgement is unclear, the result is "not assessed" and does not affect mastery.
- **Question safety:** only questions whose answer passed verification are shown. If none passes, the tutor continues with a source-based reflection question that is not scored.
- **Mastery (configurable):** last 8 scored answers per concept; newer answers and harder questions weigh more; an answer after a hint counts half. Fewer than 3 answers shows "Not enough evidence". Always labelled an estimate, never a grade.
- **Turns** run as direct requests with a timeout and a turn ID, not in the job queue, so a long teacher lesson does not block a student.
- **Database (additive):** `ai.LearningSteps` (what was shown) and `ai.LearningAnswers` (concept, kind, difficulty, answer, result, misconception, attempt). Mastery is calculated from answers, not stored, so it can always be explained.
- **Tests written:** loop transitions, owner and school isolation, key never sent to the browser, no charge on failure, mastery formula.
- **Dependencies:** Phase 1 result. Local-only is possible but slow.
- **Risks:** speed; strict verification rejects many questions; one textbook limits topics.
- **Accepted when:** the owner completes a session with a deliberate mistake, gets a different explanation and a new question, leaves, resumes, and sees recorded progress.

### Phase 3: unified lesson creator
> Backend compiled on 2026-12-23, waiting for the owner's test ([steps](MANUAL-TEST-4-UNIFIED-LESSON.md)). Two changes from the plan below: no database migration was needed (the teaching plan and the link are stored in the lesson's existing JSON), and the preparation is filled from the lesson without a second generation, so it cannot contradict it and adds no waiting time. Teaching strategies with timed phases were added.

- **Reuse:** `TeacherStudioService`, `TeacherLessonOptions`, `LessonPreparationTemplate`, PowerPoint renderer, sharing, job tracker.
- **Backend:** one request with `outputs: [preparation, pptx]`. The lesson runs first and is saved. Each optional output then runs separately with its own status and retry.
- **Consistency:** the preparation receives the saved lesson's objectives, activities, assessment and source passages. Duration, strategy, class and teacher instructions are carried over. If the lesson is edited later, the preparation is marked "based on an older version".
- **Database (additive):** link and source-version columns on `ai.TeacherStudioDrafts`. Existing drafts stay valid with no link. A failed PowerPoint can simply be built again, so it needs no table.
- **Routes:** `/teacher/lessons/prepare` redirects to the unified page with preparation selected. Old drafts still open.
- **Tests written:** lesson kept when an optional output fails, same evidence used, another teacher denied, template file unchanged.
- **Dependencies:** Phase 0; the owner's feedback on the failed 45-minute lesson.
- **Risks:** a long lesson can still be refused; two generations double the local waiting time.
- **Accepted when:** one form produces a lesson, and each chosen document succeeds or fails on its own.

### Phase 4: standard reports (no AI)
- **Reuse:** `SchoolAccess`, `SchoolChannelAccess`, `RecordScopes`, `AcademicMonitoringQueries`, the admin report query, Open XML (already installed), the LibreOffice PDF conversion.
- **Backend:** one interface, `IReport`: name, allowed role, filters, and a method that returns a dataset. One `ReportsController` handles page, data, print, Excel and PDF for all of them. Pages inside other modules link to the same report with filters set.
- **No duplicated logic:** when a report and a record tool need the same query, the tool calls the report.
- **Order:** 4a structure, exports, students, classes, teacher workload. 4b assignments, participation, recruitment, timetables, years. 4c teacher and student reports. 4d platform, AI usage, jobs, credits. 4e attendance and academic performance, only if approved.
- **Database:** none expected; indexes only if a query proves slow.
- **Security:** role and school checked on the server for page, data and every export; exports capped and spreadsheet formulas neutralised (existing `AdminCsvCell` rule).
- **Tests written:** each role against each report, other-school access, export equals screen data, empty data.
- **Dependency:** none on AI. This phase can start while the NVIDIA key is pending.
- **Risks:** report count is large; small numbers mislead without counts.
- **Accepted when:** reports work with AI switched off and exports match the screen.

### Phase 5: AI report analysis
- **Reuse:** `RecordAssistant` routing, `RecordAnswerValidator` (the model writes placeholders, the server inserts values), Phase 4 datasets.
- **Backend:** the question is matched to a report and filters, the server produces the dataset, the model explains it. No SQL is ever produced or run by the model. A report always appears even if the explanation fails.
- **Engagement (configurable):** share of active weeks, plus counts of completed sessions, submissions, assessments and channel activity. Each part is shown separately with period, definition and missing data. Never merged with achievement.
- **Privacy:** local model by default. A hosted model may receive only aggregates and codes such as "Student 3", never names, and never groups smaller than 5. The trial terms still apply.
- **Safety:** suggestions are worded as follow-up for a person to consider; no ranking of teachers as good or bad and no automatic action.
- **Database:** none for the first version. **Tests written:** invented value refused, other-school question refused, AI-off behaviour.
- **Dependencies:** Phase 4; a chosen model for good speed.
- **Risks:** convincing but weak interpretation of small data. The server states when data is insufficient, before the model is asked.
- **Accepted when:** the six example questions return the right report with an explanation the owner confirms against the numbers, in both languages.

## 5. Recommended order

0, then 1. While the NVIDIA evaluation runs, do 4a and 4b, which need no AI. Then 2, 3, the rest of 4, and 5.

The reason: the tutor depends on choosing a fast enough model, while reports do not. If the original order is preferred, only Phase 2 waits for the evaluation.

## 6. Risks across the plan

| Risk | Response |
|---|---|
| The latest teacher lesson failed after 28 minutes, and 5 of 7 recorded teacher lesson jobs did not complete | Treat reliability as part of Phase 3, starting from the owner's feedback. Verification is not weakened |
| The project rules in `AGENTS.md` still defer adaptive learning, advanced analytics, attendance and grade reports | Update that file once this plan is approved, so both agents follow the same scope |
| Final acceptance requires all tests to pass, but Claude no longer runs them | New tests are written and compiled; the owner runs them with supplied commands. Results stay "unverified" until then |
| Several features share one computer and one local model | Tutor turns bypass the queue; long jobs keep their limits and cancellation |

## 7. Owner decisions (2026-12-22)

**Order:** 1. pending school and workspace work; 2. NVIDIA integration and evaluation tool; 3. standard school reports, without waiting for NVIDIA results; 4. adaptive tutor; 5. unified lesson creator; 6. remaining role reports; 7. AI report analysis.

- No new attendance system. Official grades and examinations stay hidden, so report step 4e is not built.
- Student AI learning progress and adaptive assessments are in scope.
- Teacher recruitment is a core feature and stays active.
- Video and speech work is deferred.
- Reports use existing, authorized data. Excel and PDF come first. Missing statistics are never invented.
- Educational sources and verification logic are preserved.
- No actual student data or confidential information goes to NVIDIA trial endpoints.
- Claude runs build checks only. The owner tests each phase and gives feedback before the next one.
- Codex owns frontend design and implementation.

**Progress, 2026-12-22:**
- Item 1: the owner confirmed the validation and e-mail work as completed. Gmail activation is deferred because Google blocks app passwords for now.
- Item 2: evaluated by the owner. Nemotron Super is the primary experimental model; the false acceptances found with Lightning are corrected in the verifier.
- Item 3: the backend for the School role is live and waits for manual testing (`MANUAL-TEST-2-SCHOOL-REPORTS.md`). Codex builds the pages.
- Item 4: the tutor backend is live and waits for manual testing (`MANUAL-TEST-3-STUDENT-TUTOR.md`; with Nemotron Super: `MANUAL-TEST-3B-TUTOR-WITH-NEMOTRON.md`). It needed no migration. Codex builds the page.
- Item 7: contracts, calculated figures and answer checks exist. The written explanation stays off until a model is approved.

**Still open:** what teachers may see from a student's tutor sessions, and whether textbook passages may ever be sent to a hosted provider (blocked unless a source is listed by name).
