# Reporting stage 5: AI reports and context-aware AI

2026-12-24. **Approved by the owner on 2026-12-24. Backend development stops here.** Backend only. Uncommitted, no migration, no change to the main database, no browser test. One live check with invented data and five hosted requests (see below). The teacher lesson engine and the student tutor engine work as before. Written answers are switched **off** by default.

## How it works
One orchestrator, `ReportAssistant`, for all four roles.

1. The page sends the question, its page key, the open report and the selected filters. It never sends a user or a role.
2. The server takes the role from the sign-in and checks the page's filters exactly as the report would.
3. The model may ask for one tool at a time. Each tool is a call of the existing `ReportService`, which checks the access again and calculates in C# and SQL.
4. The figures come back with ids such as `E1`. The model writes text with `{{E1}}`, never with numbers.
5. Every sentence is checked. Then the server puts the real numbers and names in.
6. If the model is off, not allowed, does not answer or fails the checks, the person gets the calculated figures without a written text.

| File in `Orbit.Web/Reports/Analysis` | Content |
|---|---|
| `ReportAssistant.cs` | Orchestrator: gate, quota, conversation, answer check, fallback |
| `ReportTools.cs` | The read-only tools `run_report`, `compare`, `follow_up` |
| `ReportEvidence.cs` | The figures and the check of written sentences. The older single-report analysis uses it too |
| `QuestionPrivacy.cs` | Keeps names in a question away from external models |
| `AssistantPages.cs` | Pages, their report and suggested questions |

Also new: `StudentReports.cs` (one report, `my-progress`, over the signed-in student's own work), `ReportAssistantController`, and tool calling in the shared OpenAI-compatible provider. A request without tools has no tool field.

## Function calling
- **Native** when the provider entry has `ToolCalling: true`. On for `nvidia-super` after the live check.
- **JSON requests** `{"tool", "arguments"}` otherwise, for example for the local Gemma model. Same tools, same checks.

Limits of one question: 7 model calls, 5 tools, 2 corrected mistakes, 110 seconds.

### Live check, 2026-12-24
One run, five requests, the most the owner approved. Nemotron Super, an invented school, question "Compare the submission rate of Grade 9 A and Grade 9 B."

| Point | Result |
|---|---|
| Native tool calls | **Works.** 5 of 5 replies were valid tool calls, 1.4 to 3 seconds each |
| Report execution | **Works.** 3 of 5 calls ran a report. 2 were refused: "Grade 9 A" as a grade, "A" as a section |
| Written answer from the figures | **Not verified.** The five requests were used before the model wrote an answer. The second question, with a student's name, was not asked |
| Privacy | No name, account id or address in any request body |

Fixed afterwards and tested offline with the model's recorded words: both ways of writing a class are understood, the model is told the class names at the start, and it is told to use `compare` for two classes. **The effect on the live model is unknown.** Recording: `ORBIT-tools/orbit-dev/nvidia-evaluation/report-20261224`.

## Providers and models
The structure was there and is reused. What each setting under `Orbit:Ai:Providers` does:
- `Hosted:{name}`: one entry per model, with its capabilities (`StructuredOutput`, `StructuredLessons`, `ToolCalling`). Two models of one company are two entries.
- `Routes:{task}`: which entry answers a task. Without a route: `Chat`, by default the local model.
- `Fallbacks:ReportAnalysis` (new): entries to try next, in this order, for example `["ollama"]`. Only the report assistant uses it. Another task there stops the application at start, because the lesson and tutor engines have no second provider.

The privacy rule is applied to each model by itself. A local model may follow an external one. An external one follows a local one only if the question and the account may go there. The local `gemma3:4b` was not measured with this task and can be too slow.

## Access
- No tool has a parameter for a user or a role. An unknown argument such as `userId` is an error.
- The model writes filter values as names. The server looks them up among the choices this person has, so an id, another school or another teacher's class matches nothing.
- An account whose role the database does not confirm gets 403.
- The platform admin has no tool about single students. Teachers and students reach no tutor data. School managers keep the existing group report on learning topics, with its minimum group size.
- Tools only read. There is no SQL tool.

## Privacy
- Names of students, teachers and schools are not sent to the model. It sees "student 2" and may ask for `{{E4.name}}`.
- **Names typed in a question** (external models only): ORBIT finds the student, teacher or school among those the person may see and sends `[STUDENT_A]`. Every other word must be an ordinary report word, a subject or a class. If one is not, or two people fit, the question is not sent. The person gets the calculated figures and a note.
- So an unusual word also stops a question. Limits: a class whose name contains only a first name is sent as the school wrote it, and "على" is read as the word "on".
- A hosted model is used only when `Orbit:Reports:Analysis:SyntheticDataOnly` is true **and** the account is in `HostedTestUserIds`. The general approval of typed text is not enough. A local model needs neither.
- The question and the answer are not logged. The usage row holds the person, task, model, result, time and number of sources.

## Accuracy
Refused in a written text: digits, percent signs, amounts in words ("half", "نصف"), unknown figures, comparisons that are false or have no proof, "highest" or "lowest" for another row, a change between things that are not two periods, causes, and judgements about a person. One wrong sentence refuses the whole text.

- No data is listed under `missingData` and never becomes 0.
- The check works with word lists. It can refuse a harmless sentence, and an unusual wording without numbers could pass. The figures beside the text are always the calculated ones.

**Academic follow-up indicator** (accepted by the owner, shown to the person with its numbers): at least 3 assignments were due and less than 50% were submitted, or at least 50% of at least 3 submissions were late. It is not a diagnosis of learning difficulties and explains no cause. For a student: own assignments that are overdue and not submitted. Settings: `Orbit:Reports:Analysis:FollowUp` with `MinimumAssignments`, `SubmissionRateBelow`, `LateRateFrom`.

## Pages
| Role | Page key | Page | Report behind it |
|---|---|---|---|
| School | `school-dashboard` | Dashboard | `participation-trend` |
| School | `school-reports` | `/reports` | `class-engagement`, or the open report |
| School | `academic-monitoring` | Academic Monitoring | `participation` |
| School | `school-academic-year` | Academic years and classes | `classes` |
| School | `school-recruitment` | Vacancies and applicants | `recruitment` |
| Teacher | `teacher-dashboard`, `teacher-reports` | Dashboard, `/teacher/reports` | `my-classes`, or the open report |
| Teacher | `teacher-assignments` | Assignments and submissions | `assignments` |
| Admin | `admin-dashboard` | Dashboard, insights | `platform-growth` |
| Admin | `admin-reports` | `/admin/reports` | `academic-activity`, or the open report |
| Admin | `admin-commercial` | Commercial, subscriptions | `subscriptions` |
| Admin | `admin-schools` | Schools and requests | `schools` |
| Student | `student-dashboard`, `student-assignments` | Dashboard, assignments | `my-progress` |

Left out on purpose: sign-in and registration, payment and checkout, messages and moderation, official grades, settings, and the tutor and lesson pages, which have their own AI.

## Not included
Attendance, official grades and salaries (refused with a clear answer), conversation history (deferred by the owner), saving answers, exporting an answer (its reports have Excel and PDF), and the comparison of two named students.

## Pending manual acceptance check
**Not passed yet: a written answer from the live model.** The owner approved stage 5 with this point open. It does not block the pages, because written answers are off.

To check it, with new approval for the requests and an isolated trial with invented data:
1. Ask as a teacher: "Compare the submission rate of Grade 9 A and Grade 9 B."
2. `status` must be `Answered` and `writtenByAi` true. Every number in the text must be in `figures[]`, and the higher class must really be the higher one.
3. Ask in Arabic about one named student. The recorded request must hold `[STUDENT_A]` and no name. The page must show the real name.

Until it has passed, keep `Orbit:Reports:Analysis:Enabled` false.

## To try it later
Settings for an isolated trial with invented data only: `Orbit:Reports:Analysis:Enabled=true`, `SyntheticDataOnly=true`, the test accounts in `HostedTestUserIds`, a route for `ReportAnalysis`. Every further hosted request needs the owner's approval.
