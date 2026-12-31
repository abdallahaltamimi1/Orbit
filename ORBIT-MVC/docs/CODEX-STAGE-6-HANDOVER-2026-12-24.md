# Stage 6 handover: frontend integration and design

2026-12-24. For Codex. The backend of reports and the assistant is finished and approved. Fields, routes and examples are in `CODEX-AI-REPORTING-FRONTEND-REQUIREMENTS-2026-12-22.md`, called "the contract" here.

Work in `C:\Projects\ORBIT`, branch `orbit-mvp-integration`. All recent work is uncommitted: do not reset, stash or discard anything.

## Build in this order
| # | What | Contract |
|---|---|---|
| 1 | School reports: `/reports` and `/reports/{key}` | Section 4 |
| 2 | Teacher reports: `/teacher/reports` and `/teacher/reports/{key}` | Section 4, "Teacher reports" |
| 3 | Admin reports: `/admin/reports` and `/admin/reports/{key}` | Section 4, "Platform admin reports" |
| 4 | The assistant as one shared component on these pages | Section 5b |
| 5 | The assistant on the other pages of the list, students included | Section 5b |

One report page design serves all three roles: the data has the same form. The addresses for data and exports exist. The page addresses do not: they need a view, an action that returns it, and a navigation entry. That part is yours.

## Rules that decide acceptance
- Summary and charts first, the table on demand.
- Filters are pickers filled from `filters[]`. No typed ids or codes. Choosing one narrows the next.
- Missing data looks different from 0. A null point in a chart is a gap.
- Show values as they arrive. No calculation in the browser.
- Exports use the same query string as the page.
- Arabic RTL and English LTR, light and dark, keyboard, 390 px and up.
- A 403, 400, 404 or 429 has its own message and a next step.
- Follow-up indicators are a sign to look. Never call them learning difficulties, rank students or colour them as good or bad.

## State of the assistant
- Written answers are **off**. Expect `Calculated`, `NoData` or `NoMatchingReport`, and design `Answered` as well.
- A written answer from the live model is still a pending manual check. Do not present the feature as finished AI text.
- No conversation history. Each question stands alone.
- Students have the assistant only. There is no report page or export for them.

## Not now
- **The tabs for the three engagement reports.** Deferred until the owner names the page. The three reports themselves are part of steps 1 and 2.
- Charts inside the PDF: not built.
- Removing `/reports/test` and `/teacher/reports/test`: only after the owner accepts the new pages.

## Do not change
The teacher lesson engine, the student tutor engine, `Orbit.Web/Reports` and the assistant backend. If a page cannot be built because of the backend, write down the route, the request, the answer and what was expected, and tell the owner. Only a defect that blocks integration reopens the backend.

No commit, merge, migration, main database change or hosted AI request without the owner's approval.
