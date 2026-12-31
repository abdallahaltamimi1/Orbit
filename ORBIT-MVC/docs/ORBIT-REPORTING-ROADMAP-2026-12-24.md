# ORBIT reports and AI analytics: official roadmap

Set by the owner on 2026-12-24 and changed by the owner the same day (section 8, "Roadmap change"). **This document supersedes earlier reporting instructions where they conflict**, including the reporting parts of `AI-REPORTING-IMPLEMENTATION-PLAN-2026-12-22.md` and the "teacher and admin reports come later" remark in `CODEX-AI-REPORTING-FRONTEND-REQUIREMENTS-2026-12-22.md`. The field-by-field contract for the pages stays in that second document, sections 4 and 5.

## Status

| Stage | State |
|---|---|
| 1. Existing school reports | Authorized 2026-12-24. Result: `REPORTS-STAGE-1-2026-12-24.md`. Approved by the owner |
| 2. Teacher reports | Authorized 2026-12-24. Result: `REPORTS-STAGE-2-2026-12-24.md`. The owner moved on to stage 4 on 2026-12-24 |
| 3. Learning analytics | **Removed as a stage of its own** on 2026-12-24. Its analysis moved into stage 5. No separate static reports for it |
| 4. Platform Admin reports | Authorized 2026-12-24. Result: `REPORTS-STAGE-4-2026-12-24.md`. Approved by the owner on the offline checks. Admin test page and manual test skipped for now |
| 5. AI reports and context-aware AI | Authorized 2026-12-24, Result: `REPORTS-STAGE-5-2026-12-24.md`. Approved by the owner. Pending manual check: a written answer from the live model |
| 6. Codex UI | **Authorized 2026-12-24.** Start: `CODEX-STAGE-6-HANDOVER-2026-12-24.md`. The three engagement tabs wait for the owner to name the page |

## 1. Reporting roles

**Platform Admin**, platform-wide:
- Users, accounts and account status
- Schools, registrations and approval requests
- Students and teachers
- Academic activity, lessons, assignments and presentations
- User engagement and platform growth
- Subscriptions, plans and renewals
- Payments, revenue and financial transactions
- Recruitment, vacancies, applications and interviews
- Security events and administrative audit logs
- Comparisons between schools and reporting periods

**School Manager**, own school only:
- Students and registrations; teachers and teaching assignments; teacher workload
- Academic years, classes and sections; timetables
- Assignments and submissions; shared lessons
- Student participation and engagement; academic activity trends. The three engagement reports also become tabs of the Student Participation page in the UI stage, with the same backend (owner, 2026-12-24; section 4 of the Codex document)
- Learning difficulties and common misconceptions
- Recruitment, vacancies, applications and interviews
- Reports about a single student, a single teacher, selected groups, classes, sections or the entire school

**Teacher**, own assigned classes and subjects and authorized students only:
- My classes and students; assignments and submissions
- Individual academic participation; student engagement; learning progress; participation trends
- Learning difficulties; common misconceptions
- Educational recommendations based on verified results

## 2. Standard reporting functionality

Reports work independently of AI. They provide individual and aggregate reports, summary statistics and KPIs, detailed tables, relevant charts, sorting, searching and pagination, Excel and PDF exports, comparisons between reporting periods, Arabic and English, and suitable empty, loading and error states.

- Reuse existing reporting functionality. Do not rebuild working components.
- Every figure comes from an actual, authorized database query. Statistics are never invented.
- Missing data is always distinguished from zero.

### Visual first (owner, 2026-12-24)
- A report opens with summary indicators and charts. Charts show trends and comparisons.
- The detailed table is there on demand, not as the first thing on the page.
- PDF exports contain the relevant charts. **Not built yet:** today the PDF has the summary and the table, and the Excel file has the chart values on their own sheet.
- Charts, tables and exports use the same figures from the same backend. A chart never calculates its own numbers.
- The page part belongs to the Codex UI stage. Charts in the PDF are backend work and need a stage of their own approval.

### Participation figures (owner, 2026-12-24)
Defined once in [PARTICIPATION-REVIEW-2026-12-24.md](PARTICIPATION-REVIEW-2026-12-24.md) and calculated once in `Orbit.Web/Data/ParticipationMetrics.cs`. Submission rate, late submission rate, active student rate and channel comments stay separate. There is no combined engagement score.

## 3. Filters and selection controls

Database-driven filters where relevant: school, academic year, semester, grade, section, subject, teacher, student, account status, subscription status, recruitment status, date range, and further domain-specific filters where appropriate.

Cascading:
- A school restricts its academic data; a year restricts grades and sections; a grade restricts sections; a section restricts students.
- Teacher and subject options reflect actual teaching assignments.

Rules:
- Searchable dropdowns for long lists. Single selection, multiple selection where appropriate, and "All".
- Sensible defaults, including the current academic year. Clear Apply Filters and Reset Filters actions.
- Nobody types the name of an existing student, teacher, school, grade, section or subject.
- Show only the filters that are relevant to the selected report.
- The same filtering and authorization for tables, charts, exports and AI analytics.
- The server validates every selected identifier and every combination.

## 4. AI analytics

Natural-language questions for Platform Admin, School Manager and Teacher, each within the authorized scope, for example:
- Who is the most academically engaged student this month?
- Which class has the lowest participation?
- Which teacher shares the most lessons?
- Which lesson causes the most learning difficulties?
- Has participation improved compared with last month?
- Which school has the highest academic activity?
- How many new users registered this month?
- How much revenue was recorded this month?
- What are the most common misconceptions?

Rules:
- ORBIT calculates all results with authorized database queries. AI may interpret, summarize and explain verified results, identify trends and suggest suitable actions.
- AI must not invent numbers, rankings, causes or unsupported conclusions.
- Arabic and English questions. Class, section, subject, student, teacher, school and date filters are respected.
- An ambiguous question gets a request for clarification or valid options to choose from.
- Generated explanations are checked for numerical values, number words, comparisons, trends and directions.
- Reuse the existing deterministic question matching and the explanation infrastructure.
- **Hosted AI receives approved synthetic data only** in the current experimental phase. Real student or school data must not be sent under the current approval.

## 5. Security and privacy

- Authorization is enforced on the backend, not only in the interface. No cross-school and no cross-teacher access.
- Authorized individual reports of academic activity are allowed, without exposing private AI tutor information.
- Never exposed: private tutor conversations, individual tutor misconceptions, private student messages, passwords or credentials, sensitive payment information.
- Tutor learning difficulties and misconceptions appear only as privacy-safe group aggregates.
- Keep the minimum group size, and address the documented risks: comparisons across periods, extreme percentages, and the number of AI lessons per named student.
- Platform Admin permissions do not bypass these protections.

## 6. Global ORBIT usability standard (permanent, every new feature)

- Prefer structured selection controls over manual text entry.
- Use searchable dropdowns, checkboxes, date pickers and cascading selectors.
- Automatically fill in information the system already knows.
- Prevent invalid combinations. Minimize unnecessary user actions.
- Clear navigation and understandable labels. Simple, responsive and accessible interfaces.
- Arabic RTL and English LTR.
- Avoid excessive cards, clutter and unnecessary complexity.
- Consistent actions and visual patterns across the platform.

**Codex** owns UI design and visual implementation. **Claude** owns backend functionality, authorization, data contracts, lookup endpoints, report calculations and integration.

## 7. Future work, not in this phase

- AI model performance monitoring
- AI token consumption and provider costs
- AI provider failure monitoring
- System health and server monitoring
- Application error monitoring
- Background job monitoring
- Attendance reports
- Official grade reports

Natural-language AI analytics for business and academic reports stays in the current scope.

## 8. Stages

| Stage | Content |
|---|---|
| 1. Existing school reports | Validate the 16 reports against known isolated data: calculations, filtering, sorting, charts, Excel and PDF. Fix actual defects and the documented privacy gaps |
| 2. Teacher reports | The missing teacher reports, with strict academic authorization, on the shared reporting infrastructure |
| 3. Removed | See "Roadmap change" below. The number stays unused so that the other stages keep theirs |
| 4. Platform Admin reports | Inspect and extend the existing Admin reporting. Complete the administrative, academic, operational and financial reports |
| 5. AI Reports and Context-Aware AI | Natural-language analytics for all three roles, including the academic performance and engagement analysis listed below. Validate calculations, filters, explanations and authorization. Hosted trials with approved synthetic data only |
| 6. Codex UI | Production reporting pages for all three roles: navigation, cascading filters, charts, tables, exports, AI analytics. The temporary test pages go only after the production pages are accepted |

### Roadmap change (owner, 2026-12-24)

There are no separate static reports for Academic Performance and Engagement Analytics. These capabilities belong to stage 5, AI Reports and Context-Aware AI, which reuses the existing report services and database calculations to provide:

- academic performance analysis;
- engagement trends;
- student follow-up indicators;
- comparisons between students, classes, sections and periods within authorized scopes;
- dynamic charts, summaries and recommendations based on actual data.

Rules for it:
- A missing backend calculation is added only when one of these capabilities needs it.
- Existing reports are not duplicated and no unnecessary pages are created.
- All privacy, authorization and accuracy rules of this document stay. Learning difficulties and common misconceptions, planned for the old stage 3, are also part of stage 5 and appear only as privacy-safe group aggregates.
- Stage 5 was authorized on 2026-12-24.
- Stage 5 was approved on 2026-12-24. Stage 6 (frontend) was started by Codex and handed to Claude the same day. The pages are connected and wait for the owner's manual acceptance test: see `STAGE-6-UI.md`.

### Deferred: recruitment improvements (owner, 2026-12-24)

Recorded only. Nothing of this is started. It begins after the reviews of the Teacher, Student and Platform Administrator workspaces, on the owner's word.

- Improve Teacher Discovery.
- A complete workflow for accepting and rejecting invitations.
- Connect invitations to interviews and hiring decisions.
- Show the teacher's complete authorized Professional Portfolio inside a job application.
- Improve the overall recruitment lifecycle.

Data needs that are already known: `RECRUITMENT-UI-DATA-REQUIREMENTS.md`.

### Deferred features (owner, Batch 6, 2026-12-25)

Recorded only. Nothing of this is started. Each one needs the owner's word.

1. The complete recruitment workflow redesign (details above).
2. Professional portfolio integration into recruitment applications.
3. AI CV extraction: fill the portfolio from an uploaded CV. The editor stores one skill per line and one record per line (parts joined with " · ", see `Models/PortfolioText.cs`), so extracted entries can be offered for review in the same dialogs. A CV holds personal data and may not go to a hosted model under the current approval.
4. Automatic timetable generation.
5. Username-based student registration.
6. MVC routing consistency.
7. Book exchange restoration. (Done in Batch 7, 2026-12-25.)
8. Virtual laboratory backend integration.
9. Educational video recommendations.
10. Student offline mode.
11. AI usage, monitoring and administration.
12. JoPACC integration.
13. Final documentation and presentation.
14. Student Achievements: XP, levels, badges and weekly challenges (owner, 2026-12-25). The page and its calculation are built and kept (`Views/Public/Achievements.cshtml`, `Data/StudentProgress.cs`), but no menu links to it. The tables `StudentXpAwards` and `StudentLabExperiments` are not created. See `STUDENT-WORKSPACE-BATCH-7-2026-12-25.md`, section 4.

## 9. Execution constraints

- The teacher and student AI engines are frozen. Do not reopen or redesign either one.
- Do not modify the main database. Use isolated test data. Avoid unnecessary migrations.
- No hosted AI request without explicit approval. No browser test unless approved. No commit or merge without approval.
- Do not rebuild working functionality. No extensive repeated testing and no unrelated improvements: bounded offline validation and targeted regression checks.
- Explain the actual C# changes and the programming concepts used.

## 10. What each stage ends with

Implemented functionality, actual C# changes, defects found and fixed, validation results, privacy and authorization results, remaining limitations, and manual acceptance steps. Then stop and wait for the owner's approval.
