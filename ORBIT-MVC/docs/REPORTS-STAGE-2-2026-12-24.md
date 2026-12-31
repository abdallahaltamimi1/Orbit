# Reporting stage 2: teacher reports

2026-12-24. Uncommitted, no migration, no change to the main database, no hosted AI request, no browser test. Both AI engines are unchanged. The owner moved on to stage 4 the same day and removed stage 3 (see the roadmap).

## What a teacher gets
Six reports under `/teacher/reports`, each with data, Excel and PDF, in Arabic and English:

| Report | Key | New or reused |
|---|---|---|
| My classes | `my-classes` | New |
| Individual student | `student` | New |
| Assignments (performance) | `assignments` | The school report, limited to the teacher |
| Student Engagement | `participation` | The same |
| Section Engagement Comparison | `class-engagement` | The same |
| Student Engagement Trends | `participation-trend` | The same |

## Access
- The teacher must be active in an approved school, and the school's plan and its switch for this teacher must allow basic reports.
- The classes and subjects come from the active teaching assignments, with the query of Academic Monitoring. An ended assignment gives no access any more, also not to its earlier work.
- Class and subject belong together: a physics teacher of 9 A sees nothing of mathematics in 9 A.
- Work another teacher of the same subject gave to the same class is visible, as in Academic Monitoring.
- A student who left or changed class stays visible for the time in the teacher's class.
- The server refuses every filter value that is not among the offered ones, for data, Excel and PDF alike.

## Privacy
Nothing about the AI tutor is in a teacher report: no use, conversations or mistakes. The group number of tutor lessons, which managers see, is left out too, because its protection was checked for whole classes of a school and not for the classes of one teacher. Draft evaluations are not shown.

## Definitions
Submission and activity: [PARTICIPATION-REVIEW-2026-12-24.md](PARTICIPATION-REVIEW-2026-12-24.md). In addition:
- **Average evaluation**: mean of the released assignment evaluations in percent, each with the same weight. Not an official grade.
- **Waiting for evaluation**: submissions without a released evaluation.
- **Submission rate of the class** in the student report: the class on the same assignments as the student.

## Checks
`tests/AiIntegrationChecks/ReportFigureChecks.cs` (`--report-figures`): numbers worked out by hand for an invented school, sixteen refused requests, the teacher's figures against the manager's for one class and subject, and the files.

## PDF export returned 503 (found in the manual test, fixed 2026-12-24)
- **Cause**: the PDF converter only used LibreOffice when `Orbit:TeacherStudio:PreparationTemplate:Renderer:SofficePath` was set. The scripts of the trial sites set it, the Visual Studio profile and the settings files do not. The converter then gave up before it started LibreOffice and wrote nothing to the log.
- **Affected**: every PDF from this converter: teacher reports, school reports and the lesson plan in the Ministry form.
- **Why the checks passed**: they set the path themselves. They now read the application's own settings files and Visual Studio profile, and failed in the same way before the fix.
- **Fix**: without a setting, LibreOffice is found in its standard installation folder. A wrong setting stays an error. Every failure is an error in the log with its reason, the exception and the trace id. The change is in `LessonPreparationPagination.cs`.
- **For a server**: LibreOffice must be installed there, or the setting must name it.

## Limits
- No page yet: that is the Codex stage. The data, Excel and PDF addresses work.
- Charts are in the data and in the Excel file. They are not drawn in the PDF yet.
- Learning difficulties, common misconceptions, recommendations and questions are stage 5.
- The student report covers one school and one year at a time.

## Manual check
Rebuild and start ORBIT in Visual Studio, sign in as a teacher and open `/teacher/reports/test`. This page has no design on purpose, works in Development only and is removed when the Codex pages are accepted.

| Step | Expected |
|---|---|
| Open the page | Links to six reports |
| My classes | Only your own classes and subjects |
| Student Engagement | Only your own students. A name opens the report of that student |
| Individual student, without a choice | No figures and the request to choose a student |
| Choose a class, press OK, then open the student list | Only students of that class |
| Choose a student, press OK | Every assignment with its status, and the rate of the class beside the student's |
| Excel and PDF | The same rows as the page, with the chosen student at the top |
| Change the class to one without the chosen student | A message that the choices do not fit |
| Open `/reports/test` as a teacher | Refused |
