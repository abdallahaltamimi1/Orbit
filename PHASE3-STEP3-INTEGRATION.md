# Phase 3.3 integration notes

- Add **My Resources** to the Teacher sidebar after Lesson Planner in `ORBIT-MVC/Orbit.Web/Models/WorkspaceNavigation.cs`: `new("/teacher/resources", "Nav.MyResources", "learn", "^/teacher/resources")`. Add `Nav.MyResources` to both `WorkspaceResource.resx` and `WorkspaceResource.en.resx`. The guarded route and page are implemented in this branch. Navigation and shared localization were left untouched while the Student Workspace branch is active.
- The shared timetable presentation remains Phase 3.4. Teacher dashboard links to the existing timetable route.
- Shared account, settings, and notification views remain owned by the Student Workspace branch. Existing routes are linked from the Teacher Workspace.
- Phase 4 profile candidates: structured credentials, verified achievements, and a dedicated public portfolio control. Current profile uses only stored identity fields and public independent channel contributions; no unsupported ratings or metrics are displayed.
- AI Lesson Studio stays separate from the manual Lesson Planner. AI generation and approved Word, PDF, and PowerPoint generation requirements remain Phase 5 work.
- Deferred official exams, grades, reports, and lesson preparation monitoring remain in backend code but are not linked from the Teacher Workspace.
