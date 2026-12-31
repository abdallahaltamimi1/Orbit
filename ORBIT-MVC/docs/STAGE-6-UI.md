# Stage 6 frontend handoff

## Integration status, 2026-12-24

The sections below are the design rules of the components. This is what is connected now. Checked offline only, never opened in a browser.

| Page | Script in `wwwroot/shared/stage-six` |
| --- | --- |
| `/reports`, `/teacher/reports`, `/admin/reports` and `/{key}` below each | `reports.js` |
| `/teacher/lessons/create`: documents, phase preview, class that fits the lesson | `lesson-form.js` |
| `/teacher/ai-studio/{id}` of a created lesson: documents, phases, strategy | `lesson-plan.js` |

- `host.js` holds what the scripts share: calls to the server, error texts, focus and open details, and the clear rules of the filters.
- To place a component: `<partial name="_StageSixMount" model="@(new StageSixMount("reports", data))" />`. The partial adds the texts, the antiforgery token, the stylesheet and the script. The example with a script of the page's own, below, is no longer needed.
- There is one assistant in ORBIT: the `AiChatbot` view component of the layout (`/shared/ai-chatbot.js`, `Ai/Chat/PlatformAssistant.cs`). A page tells it what it is about with `<partial name="~/Views/Shared/_AssistantContext.cshtml" model="@(new Orbit.Web.Models.AssistantContext("school-students", schoolId, new { year, section }))" />`, which draws nothing. A report page keeps `window.orbitPage` up to date through `opened()` in `host.js`.
- Who answers is decided in `Ai/Chat/AssistantRouter.cs`. A hosted model (`Orbit:Ai:Assistant:Provider`, Development only) only names an entry of the list in `AssistantIntents`; names and titles are hidden first (`QuestionMask`), and every fact comes from a service that checks the person. A question about ORBIT never goes on to the educational model. A new kind of answer needs one entry there and one case in the router.
- Its guides are in `Ai/Chat/PlatformGuides.cs`. A step names a button by its text key, `{School:School.Roster.AddStudent}`, so it always matches the screen.
- A new page needs one line in `AssistantPages` (report and questions in both languages) and one `_AssistantContext`.
- The record table of a report is open by itself for lists of people and for reports without a chart. Elsewhere the charts come first and the table is closed.
- The Reports page opens a report at once and has no report index and no large head (SCHOOL-WORKSPACE-BATCH-3-2026-12-24.md).
- `lessonCreator()` is not used: the existing lesson form, its checks and the job tracker work, and were extended instead.
- `Orbit:TeacherStudio:UnifiedLessonPage` is `true`: `/teacher/lessons/prepare` leads to the create page with the preparation chosen.
- Open: removal of the four test pages after acceptance. The three engagement reports are now tabs of Academic Monitoring (SCHOOL-WORKSPACE-BATCH-2-2026-12-24.md).

## Mount a template

Use the existing workspace layout, its language, direction, theme, orbit-tokens.css and orbit-ui.css. Include ~/shared/stage-six/studio.css once. Render the shared partial _StageSixMount once per instance. In the page’s own ES module:

```js
import { report } from '/shared/stage-six/report.js';

const mount = document.querySelector('[data-orbit-stage-six]');
const labels = JSON.parse(mount.querySelector('[data-stage-six-labels]').textContent);
const content = mount.querySelector('[data-stage-six-content]');
content.replaceChildren(report(reportView, labels, handleReportAction));
```

Each factory returns a fresh DOM node. Strings are inserted as text. Pass trusted DOM nodes only for the teacher’s catalog fields and preview slot. StageSixResource supplies Arabic neutral and English labels. The page adapter owns transport, antiforgery, location, permissions, draft state and focus restoration. No component sends requests.

## Reports first

Use report(view, labels, action, {list, current}) on the Reports page and report(view, labels, action, {full}) inside another page, for all three roles. Keep the scope, report title and date together. Follow filters with figures, charts, definitions and the closed row disclosure. Keep evaluation and submission measures distinct. Use comparison(fact,labels) only for a server-supplied previous period. Keep signs neutral, currencies separate, count pairs visible and missing points discontinuous. Bar and stacked heights are display geometry. The chart table shows original values. Individual templates are chart(chartDto,labels), kpi(fact,labels), filters(filterDtos,labels,onChange) and detailedTable(view,labels,action).

Dispatch filter({key,value}), sort(columnKey), page(number), clear and export(format) from the action callback, whose arguments are the action name followed by the payload. Update one URLSearchParams instance for data, location and exports. Reset page on filter or sort. Clear dependent selections before loading: school clears subject; year clears grade, section, subject, teacher and student; grade clears section, subject, teacher and student; section clears subject, teacher and student; subject clears student. Apply returned options and restore focus to the changed picker. Keep details open through sorting and paging. Handle popstate and disregard stale responses. Keep the school from the teacher’s context. Open row and report destinations supplied by the server.

## Context-aware assistant

Mount `assistant` once; it draws the floating panel. Use the authorized person, section and subject filters where available. Suggested questions submit directly. Save the current question before rendering the pending state. Cancel via AbortController and ignore late results. Add each answer below the one before; send no earlier question. Render the assistant only after page discovery succeeds. Send only page, question, open report and nonempty filters. For students use sources as text when the URL is null. Keep the explanation, its evidence, missing data, sources, definitions and limits together. Never synthesize a written interpretation of Calculated.

## Teacher lesson studio

Use lessonCreator(model,labels,action). Supply existing curriculum, class, component, language, duration and instructions controls as catalogControls (a DOM subtree without an enclosing form). Supply strategies as {code,name} using the current language, maxStrategies, selected codes, strategyMode, customStrategy, availableResources and outputs. The create event returns FormData. Preserve the complete draft on validation. Filter classes by grade and clear the assignment on lesson change. Check the official preparation template and assignment requirements. The preview slot accepts phasePlan(plan,labels); update it using the strategy preview response, with the server’s total when available. For a preview without totalMinutes use the phase list and duration alone.

Submit validated job-input with the existing job tracker and idempotency key. Explain the wait and provide the return-to-job link. Keep ready content visible if a document fails. In the draft host retain the existing review forms, version, four ordered phases, strategy provenance, questions and evidence. Place each warning beside its download with a link to questions. Confirm replacement of edited preparation. Keep output and review actions local to their item.

## Student tutor

The interactive lesson is `/student/ai-learning/tutor?session={id}`: `Views/StudentAiLearning/Tutor.cshtml` with `wwwroot/student-ai/tutor.js` and `learn.css`. It uses `send` and `problem` of `host.js`, and no stage-six mount. The session comes from the setup dialog of `/student/ai-learning`, which also gives the consent. Use session-language labels (`TutorLabels`). One column shows the current idea: explanation, example, question, feedback. The open question stays last; earlier ideas are closed details; progress is one line. After a wrong answer the page asks for the new explanation by itself. Preserve typed text until success. Disable controls during a turn, announce the wait and prevent duplicate requests. Use one GUID per intentional turn, retain it on retry, and send the latest version. On Busy refresh the supplied view. After a failed start retry open with the returned sessionId. Ask for the consent again when the server answers ConsentNeeded. Use the existing questions and source text exactly as supplied.

## States and acceptance

Use notice(message,actionLabel,handler) for pending, disabled, failure and recovery states. For reports or assistant, 400 shows the validation text and clear filters, 403 returns to the workspace, 404 returns to the report list (hide an unauthorized assistant discovery), 429 retains the page and asks the user to wait one minute. For export 422 show detail and offer narrower filters; 503 show detail and offer XLSX. For tutor use the backend’s translated failure message and retry flag. The localized labels include Renew, Denied, Unknown, Limit, Retry, Loading and Unavailable.

Verify 390px and desktop, both directions and both themes. Tab through pickers, activate native disclosures with Space, scroll chart/table regions by keyboard, and restore focus after re-rendering. Check a null point next to a real zero, nonempty search, mandatory student selection, two currencies, long Arabic names, pending/cancel, an open misconception, a failed output and a retained draft. Use local fixtures first. Route wiring, authorization checks and endpoint acceptance belong to the integration pass.

