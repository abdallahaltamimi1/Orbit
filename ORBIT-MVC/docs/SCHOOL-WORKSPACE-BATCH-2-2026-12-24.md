# School workspace improvements, batch 2 (2026-12-24)

Uncommitted. No migration, no hosted AI request, not opened in a browser.

## What changed

| Area | Now | Main files |
|---|---|---|
| Student promotion | Next grade and matching section are suggested, one or many students can be decided, missing destinations are named with a link, the choices survive the way back from the preview. Execution is unchanged and still needs a confirmed preview. | `Data/StudentPromotionPlan.cs`, `Areas/School/Controllers/StudentPromotionsController.cs`, `Areas/School/Views/StudentPromotions/`, `wwwroot/shared/school-promotions.js` |
| Back button | `<a orbit-back href="...">Label</a>` above the heading. Keeps the filters of the page the reader came from. | `TagHelpers/OrbitBackTagHelper.cs`, `.o-back` in `orbit-components.css` |
| Academic Monitoring | `/schools/{id}/academic-monitoring?tab=overview\|assignments\|engagement\|ai`, and `/schools/{id}/evaluations` as the Evaluations tab (school managers only). | `Controllers/AcademicMonitoringController.cs`, `Areas/School/Controllers/SchoolEvaluationsController.cs`, `Views/Shared/_MonitoringHead.cshtml`, `_FilterForm.cshtml`, `Models/MonitoringPages.cs` |
| Channels | A channel opens on `/channel-workspace/{id}`. `/school-channels/{id}` redirects there after the same permission check. Editing and transfer are on `/school-channels/{id}/settings`. | `Controllers/SchoolChannelsController.cs`, `Controllers/ChannelWorkspaceController.Posts.cs`, `TagHelpers/TeacherChannelLinkTagHelper.cs` |

## Rules worth knowing

- The figures come from `ParticipationMetrics` and `ReportService`. There is no second calculation.
- The Assignments and Student Engagement tabs show the existing reports through `reports.js` with `embedded: true`. `names` maps the report filters to the address of the page, `fixed` holds the page's own values. Exports stay in Reports.
- `figures.js` draws figures and charts that a controller has already calculated.
- The period is the day an assignment was published.
- Overview shows active students only without a teacher filter, because activity is counted per student of the school.
- The filter "Waiting for evaluation" lists submissions without any evaluation. The figure "Waiting for evaluation" also counts drafts, because the student has no result yet.
- Follow-up records (older notes, some about attendance or behaviour) are kept behind a secondary button. Nothing was added to them.
- A student sees only the own class in the channel header.

## For Codex

- The channel settings page still uses the older channel layout (`Views/SchoolChannels/Details.cshtml`).
- The follow-up record pages (`Views/AcademicMonitoring/Create`, `Details`, `Error`) also use older layouts. Only the language and the back button were changed.
- The promotion table is wide on a phone and scrolls sideways.

## Checks

`AiIntegrationChecks --school-pages --part 3` runs only the school workspace checks. `ReportFigureChecks.Monitoring.cs` also writes the pages out as HTML in both languages.
