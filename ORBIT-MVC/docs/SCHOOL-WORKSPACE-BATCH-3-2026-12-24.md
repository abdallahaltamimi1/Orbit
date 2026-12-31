# School workspace improvements, batch 3 (2026-12-24)

Uncommitted. No migration, no hosted AI request, not opened in a browser.

## What changed

| Area | Now | Main files |
|---|---|---|
| Academic years | `/schools/{id}/academic-years` opens the grades and sections of the active year. Year list, status and dates are at the top, with four tabs. `?year=&tab=` changes only what is shown. | `Areas/School/Controllers/AcademicYearsController*.cs`, `Areas/School/Views/Shared/_YearHead.cshtml`, `Areas/School/Views/AcademicYears/` |
| Student invitations | Removed: controller, pages, links, texts. The old addresses answer 404. The table and its rows stay as history (`Data/StudentLinkInvitation.cs`). Teacher invitations are unchanged. | `Controllers/StudentLinksController.cs` (deleted), `Views/StudentLinks/` (deleted) |
| Student file | Template with grade and section lists, preview of every row, confirmation, then all students or none. | `Data/StudentImportTemplate.cs`, `Data/StudentExcelImport.cs`, `AcademicYearsController.Excel.cs`, `ImportPreview.cshtml` |
| Report assistant | One floating button and panel. The large AI Reports sections and the AI tab of Academic Monitoring are gone. | `wwwroot/shared/stage-six/assistant.js`, `learning.js`, `Reports/Analysis/` |
| Reports | One workspace for the three roles: heading with exports, report type, filters, important figures, charts, closed details. | `wwwroot/shared/stage-six/report.js`, `reports.js`, `studio.css`, `Views/Reports/Index.cshtml` |

## Rules worth knowing

- The uploaded rows wait 20 minutes in the memory of the server, for the same manager, school and year. A restart loses them, and the file is then uploaded again.
- `CheckImport` is the only place with the rules of a row. The preview shows its reasons and the confirmation runs it again.
- The temporary passwords can be downloaded once, within 10 minutes.
- The assistant sends the question, the page, the open report and its filters. Nothing of the conversation is stored or sent again. It is lost when the page is left.
- `ReportQuestions.Direct` picks the figure that answers the question, and `PlaceOf` reads a named grade or section. A place that does not exist gives an explanation and no figure.
- The charts for submission status are donuts of the same counts as the submission rate (`SchoolReport.SubmissionChart`). There is no second calculation.
- Lists of people and administrative lists show their table directly.

## Checks

`AiIntegrationChecks --school-pages --part 3` runs only the school workspace checks. New: `ReportFigureChecks.YearWorkspace.cs`. The example questions are in `ReportFigureChecks.Assistant.cs`.
