# Reporting stage 4: platform admin reports

2026-12-24. Uncommitted, no migration, no change to the main database, no hosted AI request, no browser test. Both AI engines are unchanged. Waits for the owner's acceptance. Stage 5 is not started.

## What the platform admin gets
Ten reports under `/admin/reports`, each with data, Excel and PDF, in Arabic and English:

| Report | Key | Filters | New or reused |
|---|---|---|---|
| Users and accounts | `accounts` | search, school, role, status, dates | New |
| Platform growth and engagement | `platform-growth` | dates | New |
| Schools and comparison | `schools` | search, status, dates | New, with the submission rate of the school reports |
| School registration requests | `school-requests` | search, status, dates | New |
| Academic activity | `academic-activity` | school, dates | New |
| Subscriptions and plans | `subscriptions` | search, plan, status | New, with the plan rule of the application |
| Payments and revenue | `payments` | search, provider, status, dates | New |
| Administration and security log | `audit-log` | search, category, dates | The feed of `/admin/insights/audit`, plus price, refund and AI administration |
| Vacancies and recruitment | `recruitment` | search, school, dates, subject, status | The school report over all schools |
| Job applications | `applications` | search, school, dates, subject, status | The school report over all schools, without the applicant |

The existing admin pages (`/admin`, `/admin/insights`, `/admin/commercial`, `/admin/subscriptions`) are unchanged. Students and teachers are covered by `accounts`, `platform-growth` and `schools`; there is no third list of them.

## Access
- An active admin account that does not have to change its password. The database is asked each time; the role in the sign-in cookie alone is not enough.
- A school manager or teacher cannot open a platform report. The admin cannot open the reports with named students' work or tutor results.
- The server refuses every filter value that is not among the offered ones, for data, Excel and PDF alike.

## Privacy
- Never read by these reports: e-mail addresses, payment provider references, payment failure texts, refund details, information requests to schools, license numbers and documents.
- Nothing about the AI tutor, no messages, no named student's work.
- Names of applicants stay with the school that received the application.
- The submission rate of a school is hidden when fewer than five of its students had assignments due. The report says for how many schools.

## Definitions
- **Period**: days in Amman time. With a start date, figures also carry the one of the equally long period just before. A period that is still running is compared up to today only. Without a start date no comparison is claimed.
- **Active student**: submitted an assignment or wrote a channel comment. **Active teacher**: published an assignment, created a lesson plan, shared a lesson, or wrote a post or comment. No combined score.
- **Uploaded presentation**: a PowerPoint file attached to a channel post.
- **Submission rate**: the same rows and the same counting as in the school's own reports.
- **Test payments**: PayPal sandbox, JoPACC sandbox and the simulated provider. ORBIT has no live provider yet, so "Real revenue" is empty and not 0, and test money is named as such everywhere. An unknown provider also counts as a test. When a live provider is added, its name goes into `PaymentsReport.LiveProviders`.
- **Refund**: shown with its original payment, also when it was returned later. Currencies are never added together.
- **Subscription state**: as of now. Ends within 30 days, paid and active, expired, or free.

## What ORBIT does not record
- Sign-ins and failed sign-ins. The log says so; it does not show a zero. Recording them would need a new table and the owner's approval.
- Presentations a teacher generates with AI, because the files are not stored.
- When a school changed its status, except through a registration decision.

## Checks
`tests/AiIntegrationChecks/ReportFigureChecks.Admin.cs` (`--report-figures`): an invented school of February 2024 with figures worked out by hand, refused accounts, refused filter values, the files in both languages, and a search for forbidden values in everything that leaves the server.

## Limits
- No page yet: that is the Codex stage. The data, Excel and PDF addresses work.
- Charts are in the data and in the Excel file. They are not drawn in the PDF yet.
- Accounts, payments and log entries are read completely and then filtered in memory. That suits the present size. With several hundred thousand records the filters should move into the queries.
- Two schools with the same name look the same in the school filter.

## Manual check
There is no test page for the admin: a fifth one needs the owner's approval. Rebuild and start ORBIT in Visual Studio, sign in as a platform admin and open these addresses. The first two show plain data, the others download a file.

| Address | Expected |
|---|---|
| `/admin/reports/list` | Ten reports |
| `/admin/reports/schools/data` | `totalRows` is the number of all schools |
| `/admin/reports/accounts/export.xlsx?from=2026-12-01` | Accounts created this month; the Summary sheet has the figure before |
| `/admin/reports/payments/export.pdf` | The sandbox payments marked "Test", real revenue empty |
| `/admin/reports/audit-log/export.xlsx?category=Account` | Account actions only |
| `/admin/reports/accounts/data?role=Boss` | Refused with 400 |
| Any of them as a school manager or teacher | Refused |
