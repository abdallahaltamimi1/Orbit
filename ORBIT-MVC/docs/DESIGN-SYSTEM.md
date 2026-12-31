# ORBIT — Mandatory UI/UX Design Standards

**Status:** Approved by the owner, 2026-12-15. Permanent and mandatory across every ORBIT surface — Student,
Teacher, School, Admin, AI, Payments, Subscriptions, and all future modules. Referenced from `AGENTS.md`
("Design system rules"), which remains the file Codex and Claude read before any task.

**How this document relates to the other two design files** (do not duplicate them — read all three together):
- **This file** — the *mandatory standards themselves*: the principles, rules and checklist every interface
  must satisfy. The "what" and "why."
- **`docs/ORBIT-UI.md`** — the *component reference*: exact markup, CSS classes (`o-*`), JS data-attributes, and
  where each shared component lives. The "how." When this file says "use a modal," `ORBIT-UI.md` shows the
  actual `<dialog class="o-modal">` markup.
- **`Orbit.Web/wwwroot/shared/orbit-tokens.css`** — the single source of truth for every color, spacing, radius,
  type-scale and motion value (the `--ds-*` tokens). Never a literal color anywhere else.

**Scope note (2026-12-15):** adopting these standards does **not** trigger a mass redesign. They apply to all
*new* development and to any page that is modified for another reason from now on. Existing pages that don't
yet meet a standard are tracked in `docs/DESIGN-SYSTEM-AUDIT-2026-12-15.md` as a prioritized backlog, fixed
opportunistically, not as a dedicated rewrite project. This document does not change anything already approved
in `AGENTS.md`'s Product direction, AI integration rules, or the existing component catalogue — it makes the
UX principles that were already partly stated there explicit, complete, and mandatory, and adds the categories
(forms, navigation/data display, accessibility target, AI-assisted UX, design review) that weren't written down
as rules yet.

---

## 1. Core UX principles

- **Simplicity first.** The simplest interface that correctly does the job wins over a more "complete" one.
- **Selection first, typing last.** Offer lists, searchable selects, calendars, chips, radios, toggles and
  checkboxes before a free-text field. Typing is the last resort, for the one piece of information that
  genuinely cannot be selected from a known set (see `docs/ORBIT-UI.md` §"Searchable select (`o-combo`)" and
  §"Choice tiles").
- **Enter data once, reuse it everywhere.** Nothing ORBIT already knows is ever asked for again in the same or
  a later step of the same flow.
- **Auto-populate known information.** Derive and pre-fill from the authenticated identity, the user's own
  profile, their role/school/subscription, and prior records — never from a form field, query string or
  request body the client could have altered (this matches the existing AI-principal-resolver rule in
  `AGENTS.md` and must hold for every feature, not only AI).
- **Minimize clicks, manual input and unnecessary navigation.** If a step can be removed, default, or inferred,
  remove it.
- **Context-aware defaults.** A default should reflect who is asking and what they were just doing (their role,
  their school, the filter they had open, the item they came from) — not a generic, context-blind default.
- **Show only what's relevant.** Hide actions, fields and sections that don't apply to this user, this role,
  this record's state, or this subscription plan, rather than showing them disabled or irrelevant.
- **Progressive disclosure.** Advanced or rarely-needed options stay collapsed/secondary until asked for; the
  common path is never cluttered by the uncommon one.
- **Never ask for information the system already knows.** This is the test behind the four rules above: if the
  answer is already in the database or the session, it is a bug to ask the user for it again.

## 2. Forms and data entry

- Prefer searchable dropdowns (`o-combo`), selectors, date/calendar pickers, chips, radios and other predefined
  controls over a manual text box, per §1. A free-text field needs a reason, not the other way around.
- Auto-populate related fields the moment enough is known to determine them (e.g. choosing a school fills its
  current plan/limits context; choosing a subject/grade narrows the next list) — see `ORBIT-UI.md`'s dependent
  curriculum lists (subject → grade → unit → lesson) for the existing pattern to follow.
- Never require the same piece of data to be entered twice in one flow, or re-entered in a later flow when it
  was already captured.
- Required vs. optional fields are always visually distinguished (and not only by color — a label text cue or
  icon too, for colorblind and screen-reader users).
- Validation is immediate and the message says what to do, not just that something is wrong ("Enter a date
  before the end date," not "Invalid input").
- **A validation failure never discards what the user typed.** Re-render the submitted values with the
  specific field errors attached (ASP.NET Core `ModelState` + returning the `View(model)`), never a redirect
  back to a blank form. This is a hard rule, not a style preference — losing a half-filled form is one of the
  worst things an interface can do to a user.

## 3. Navigation and data display

- Navigation and the actions shown are role-based and contextual: a user only ever sees entries and buttons
  that apply to their role and to the current record's state.
- Page hierarchy is clear and consistent: one page title, one primary action per area (already in `AGENTS.md`),
  and the same navigation shape across every role's workspace (`_OrbitLayout` / `_OrbitWorkspaceLayout`).
- **Filters, search terms, sort order and page number survive navigation.** A GET-form list page keeps its
  query string through pagination links, through opening and returning from a detail/record, and through
  "back." Losing the user's filter because they clicked into a row is a bug.
- **Newest first**, except where the data has its own functional order that matters more (a timetable, a
  step-by-step wizard, a sequential curriculum) — those are deliberate exceptions, not omissions, and should say
  so in a comment where the ordering is chosen.
- **Pagination for any list that can grow large.** No query that can return an unbounded number of rows feeds
  directly into a page with no `Take`/page size and no paging control.
- **Never show a raw internal ID to a user.** URLs may contain a GUID (that's normal and not user-facing
  reading material); visible page text, option labels, and messages never do — use a name, a human-readable
  reference number, or a short code instead.
- Every page that lists something which can legitimately be empty has a real empty state (`_EmptyState.cshtml`
  / `UiState`, per `ORBIT-UI.md`), a loading state where a request can be slow, and success/error feedback via
  the shared toast — never a silently blank list or an unhandled failure.
- Avoid unnecessary pages, cards, buttons and repeated information — if two places show the same fact, decide
  which one is authoritative and link to it rather than duplicating it.

## 4. Visual identity

**The approved identity (owner, 2026-12-27) is Aqua Horizon in light mode and Midnight Orbit in dark mode.** Positioning: Intelligent Education Ecosystem. Tagline: Where Education Meets Intelligence / حيث يلتقي التعليم بالذكاء. Education and AI lead; orbits and stars only support. Lagoon, Meridian, Emerald and Aqua & Teal are retired. The only source of the values is `orbit-tokens.css`; this table is a summary of it.

| Role | Aqua Horizon (light) | Midnight Orbit (dark) |
|---|---|---|
| Page / space background | `#F3F9FA` | `#07141F` |
| Surface | `#FFFFFF` | `#102630` |
| Sidebar | `#FFFFFF` | `#06212D` |
| Primary (actions) | `#006B73` | `#20D5CF` |
| Orbit aqua (accent, glow) | `#20D5CF` | `#20D5CF` |
| Soft aqua / selected | `#DDF5F4` | `#0D3F46` |
| Deep petrol | `#062F3B` | `#062F3B` |
| Primary text | `#102F3B` | `#DDF5F4` |
| Secondary text | `#617D86` (small text: `#54707A`) | `#9BB7C2` |

- **Semantic states:** success green, warning amber, error red, each with a soft background, plus disabled and focus, only through their tokens. Green never stands for the brand and red only for errors and destructive actions (the documented logout and recording indicator stay).
- **Logo:** the approved artwork only (`wwwroot/brand`, class `.orbit-logo`), in the light or dark variant.
- **Sidebar:** logo at the top, teal-to-aqua current item with white text, chevrons that follow the reading direction. Light: plain white. Dark: petrol with stars and a soft aqua light.
- **Assistant:** the official robot on a deep petrol circle with an aqua ring, fixed at the bottom of the reading end; compact panel with a petrol-to-teal header.
- **Centralized tokens, no exceptions.** Every color, spacing, radius, type size and motion value comes from
  `orbit-tokens.css`'s `--ds-*` tokens. No page or component ever writes a literal hex/`rgb()` color, and no
  page introduces its own spacing or radius scale.
- **One shared component system — never a page-specific design system.** Buttons, tables, forms, cards,
  badges, modals and every feedback state are the shared `o-*` components documented in `ORBIT-UI.md`. A page
  that needs a new visual pattern gets that pattern added to the shared system (with the owner's approval and
  an entry in the `/design-system` showcase), not a local reinvention.
- Typography and spacing stay consistent via the same token scale (`--ds-fs-*`, `--ds-s-*`, `--ds-r-*`) —
  no page sets its own font sizes or spacing values outside that scale.

## 5. Accessibility and responsiveness

- **Supported everywhere:** desktop, tablet and mobile; Arabic and English; RTL and LTR (logical CSS
  properties only, never `left`/`right`); light and dark themes. Re-theming never touches business logic or
  content.
- **Target: WCAG 2.2 AA.** The existing contrast rules already meet this for color (text ≥ 4.5:1, UI component
  borders ≥ 3:1, checked by `tests/design-contrast.cjs`). 2.2 adds a few criteria worth checking explicitly on
  any new or modified interactive component, since they weren't written down before:
  - **Target size (Minimum)** — a clickable/tappable control is at least 24×24 CSS px (or has equivalent
    spacing from its neighbors).
  - **Focus not obscured** — a focused element (e.g. inside a scrolling list or under a sticky header) is never
    fully hidden behind another element.
  - **Dragging Movements** — any drag interaction has a non-dragging alternative (a button, not just drag-to-
    reorder).
  - **Consistent Help** — a help/support entry point, where one exists on a page, appears in the same relative
    place across pages.
  - **Accessible Authentication** — no step in sign-in/registration requires a cognitive test (e.g. solving a
    puzzle) with no alternative.
- Keyboard navigation and a visible focus state (`--ds-focus-ring`) on every interactive element, with no
  keyboard trap (dialogs already restrict Tab/Shift+Tab to themselves per `ORBIT-UI.md`, which is correct).
- `prefers-reduced-motion` is respected everywhere motion is used (already the rule for `--ds-dur-*`
  transitions — keep it that way for anything new).
- Typography stays readable (the existing type scale and line-height tokens) and contrast stays sufficient in
  both themes for anything new, not only for what's already shipped.

## 6. AI-assisted UX

- AI exists to reduce manual work, not to add a new kind of complexity the user has to learn. If a feature is
  harder to use *with* AI involved than a plain form would have been, that is a design failure of the AI
  feature, not an acceptable tradeoff.
- Use contextual suggestions and intelligent autofill wherever AI can shorten a flow — but the non-AI path for
  the same task must still exist and still work (consistent with the existing `AiFeatureGate` rule: every AI
  entry point behaves as if it does not exist while its gate is closed, and nothing else on the page may depend
  on AI being enabled).
- **Any AI action with a real consequence requires the user's explicit confirmation before it happens** —
  generating content is fine to run automatically; anything that changes a record, spends a quota/credit,
  sends something to another person, or otherwise cannot be trivially undone is not. This generalizes the
  pattern already used for payments and admin actions (confirmation dialogs, the explicit "Confirm payment"
  step for JoPACC settlement) to every AI-assisted flow.
- AI assistance is woven into the existing workflow at the point it helps (a suggestion inline in a form, a
  draft the user edits before saving) — never a separate "AI mode" the user has to switch into and out of.
  **Never force AI to complete a standard operation**: every task AI can help with must remain fully completable
  without it.

## 7. Mandatory design review

Before implementing or modifying any interface, answer all seven honestly:

1. Can the number of clicks be reduced?
2. Can manual input be replaced with selection?
3. Can existing data be reused instead of asked for again?
4. Can any unnecessary element (page, card, button, repeated fact) be removed?
5. Is the interface built from the shared `o-*` components and `--ds-*` tokens — no local design system?
6. Is the workflow clear to someone using it for the first time, with no explanation needed?
7. Does it work across every supported language, theme and screen size?

A "no" to any of these is a reason to revise the design before writing code, not an acceptable tradeoff to note
and move past.

## 8. Implementation and rollout

- These standards apply to **all future development and any interface modification**, across every role and
  module, effective immediately.
- **No mass redesign.** Existing pages are not rewritten solely to satisfy this document. `docs/DESIGN-SYSTEM-AUDIT-2026-12-15.md`
  records the current component inconsistencies found and a prioritized list of existing pages that don't yet
  meet these standards, for opportunistic fixing (fixed when a page is touched for another reason, or when the
  owner explicitly schedules the fix), not as a standing project.
- Previously approved design decisions are preserved in full — nothing in this document overrides an existing,
  owner-approved choice in `AGENTS.md`, `ORBIT-UI.md`, or a page-specific design note already in `docs/`
  (e.g. the Phase 3 commercial UI/UX design, the Create Lesson page rules). Where this document adds detail
  those files didn't have, it is additive, not a replacement.
- A new shared component still needs the owner's approval and a `/design-system` showcase entry, per the
  existing rule in `AGENTS.md` — this document does not change that gate.
