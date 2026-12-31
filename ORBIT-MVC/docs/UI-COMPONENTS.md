# ORBIT UI component inventory

Read this before creating any user interface. The visual identity is the approved ORBIT one: Aqua Horizon (light) and Midnight Orbit (dark)
([ORBIT-UI.md](ORBIT-UI.md), [DESIGN-SYSTEM.md](DESIGN-SYSTEM.md)). The live showcase is `/design-system`.

Paths below are relative to `ORBIT-MVC/Orbit.Web`. Consumer counts were measured on 2026-12-27 and are
"uses / files", not counting the showcase and the shared partials themselves.

## 1. Workflow: reuse before creating

1. Find the need in this file.
2. Look at the live example on `/design-system`.
3. Use the existing partial, tag helper, view component, `o-*` class or `OrbitUI` function.
4. If it is nearly right, extend the shared one with an optional setting whose default keeps today's output.
5. If nothing fits, propose the new component to the owner first. An approved one gets a showcase entry and a row here.

Never: build a second sidebar, toast, dialog or picker; restyle `#orbit-rail`, `.o-*` or the chatbot from a page
stylesheet; write a colour or a new `z-index` number in a page; add a menu item anywhere but `Models/WorkspaceNavigation.cs`.

Before you finish, run from `ORBIT-MVC`:

```
node tests/design-architecture-guard.cjs
node tests/design-components-guard.cjs
node tests/design-contrast.cjs
node tests/design-palette-scan.cjs
node tests/teacher-navigation-guard.cjs
```

## 2. Foundations

| Foundation | Where | Notes |
|---|---|---|
| Colour, light and dark | `wwwroot/shared/orbit-tokens.css` (`--ds-*`) | Semantic names. Use a role together with its paired `on-` colour. |
| Logo | `wwwroot/brand/`, class `.orbit-logo` in `shared/orbit-brand.css` | `mark` = symbol only, `on-dark` = on a surface that is dark in both themes. Size with `block-size`. Rebuild with `tools/brand`. Retired: the text mark and the hand-drawn orbit icons. |
| Night sky | `shared/orbit-brand.css` (`--ds-stars`, `--ds-sky-glow`) | Dark theme only: signed-in workspace and sidebar. Still on phones and for reduced motion. The home page keeps its own `hompage/night-sky.css`. |
| Fonts | `orbit-tokens.css` `@font-face`, `--ds-font-body`, `--ds-font-display` | Arabic: IBM Plex Sans Arabic and Alexandria. English: Inter. |
| Type scale | `--ds-fs-*`, `--ds-fw-*`, `--ds-lh-*` | |
| Spacing, size | `--ds-s-*`, `--ds-control-height` | |
| Radius, shadow | `--ds-r-*` (6, 10, 14, 20, pill), `--ds-shadow-*` | |
| Motion | `--ds-dur-fast`, `--ds-dur-base`, `--ds-ease` | Add a `prefers-reduced-motion` rule to anything that moves. |
| Icons | `Models/OrbitIcons.cs` (`OrbitIcons.Svg(name, size)`), sizes `--ds-icon-sm/md/lg` | No icon library or emoji. |
| Layers | `--ds-z-dropdown 30`, `topbar 40`, `menu 60`, `chat 900`, `nav-shade 1050`, `nav 1100`, `nav-toggle 1190`, `nav-top 1191`, `nav-over 1200`, `toast 1400`, `skip 1500` | Native `<dialog>` sits above all of these by itself. |
| Breakpoints | Phone: `max-width:780px` is the shell breakpoint. Also common: 600, 900. | CSS variables cannot be used in `@media`. New code uses 600, 780 or 900. Older files use about a dozen other values. |
| Right to left | Logical properties (`inline-start`, `inline-end`), `<bdi>` for user text | |

Pages that keep their own local token values on purpose: `shared/meridian.css` (hero surfaces), `teacher-dashboard/home.css`
and `student-dashboard/journey.css` (dark hero and active menu), `physics-lab/lab.css` (simulation colours),
`registration/*.css` (larger controls on the approved registration design), `school-channels/channel-list.css` (focus ring on a dark band).

## 3. Application shell

| Component | Source | Consumers | Configuration and states | Accessibility and roles |
|---|---|---|---|---|
| Page shell | `Views/Shared/_OrbitLayout.cshtml`, nested `_OrbitWorkspaceLayout.cshtml` | All signed-in MVC pages | `ViewData["Shell"]` = `full` or `rail`; `Layout` | Skip link, `main` landmark |
| Sidebar | `ViewComponents/WorkspaceRailViewComponent.cs`, `Views/Shared/Components/WorkspaceRail/`, `wwwroot/shared/workspace-shell.css` and `.js` | 4 / 4 | Items only from `Models/WorkspaceNavigation.cs`. Active item by address pattern. Drawer below 780px. | One menu per role (student, teacher, member, school, admin). A link appears only when the server would allow the page. |
| Topbar | `_OrbitLayout.cshtml`, `Components/WorkspaceActions` | Full shell pages | Language, theme, notifications, account | Buttons have labels |
| Notifications | `Components/NotificationBell`, `shared/account-notifications.css` and `.js` | 4 / 3 | Unread badge | Menu is keyboard reachable |
| Back button | `TagHelpers/OrbitBackTagHelper.cs` (`orbit-back`) | 65 / 60 | Keeps the list filters of the previous visit | Arrow follows text direction |
| Chatbot | `Components/AiChatbot`, `shared/ai-chatbot.css` and `.js` | Every shell page | One launcher for every role: official robot, 56px (52px on phones), fixed at the bottom of the reading end. Never move or resize it from a page stylesheet. Feature switched by the admin. | |
| Public guide and page companion | `Views/Shared/PublicSite/_Assistant.cshtml`, `wwwroot/public-site/assistant.js` (menu, tour, directions) and `companion.js` (one message for each page) | Public pages | Texts: `Visitor.Page.*` in `PublicSiteResource`. A new page needs one text and one entry in `SCENES`. A page without a fixed address sets `ViewData["VisitorPage"]`. Check: `tests/page-companion.cjs` | Never covers content, once in a session for each page, reduced motion supported |
| Official robot | `wwwroot/shared/orbit-ai-guide/` | Public guide, login, registration, assistant | Contract 1.0.0, do not change without the owner | Reduced motion supported |

Stylesheet rule: a shared stylesheet is linked once. When the shell is present, `_OrbitLayout` links
`portal-shell.css`, `workspace-shell.css` and `orbit-components.css` (which imports `orbit-tokens`, `orbit-ui`, `orbit-combo`).
A view that can also render without the shell wraps its own link:
`@if (!WorkspaceShell.Active(User, Context)) { <link ... /> }`.

## 4. Page building blocks

| Component | Source | Consumers | Configuration and variants |
|---|---|---|---|
| Page header | `Views/Shared/Ui/_PageHeader.cshtml`, `UiPageHeader` | Partial 18 / 18, direct `o-pagehead` 67 / 64 | `Title, Lead, Eyebrow, Actions, Class` |
| Statistic card | `Ui/_StatCard.cshtml`, `UiStat` | Partial 31 / 7, direct `o-kpi` 15 / 6 | `Label, Value, Hint, Icon, Tone, Href, Selected, Class` |
| Empty, success, error state | `Ui/_EmptyState.cshtml`, `UiState` | Partial 29 / 27, direct `o-state` 36 / 31 | `Kind, Icon, Title, Text, Action, Class` |
| Fact list | `Ui/_Facts.cshtml`, `UiFact` | 1 / 1 (also `o-def`, `o-facts` 30 / 25) | `Icon, Label, Value, Dir` |
| Buttons | `.o-btn` in `orbit-components.css` | 755 / 162 | `secondary, soft, ghost, danger, sm`. Disabled and pending states built in. |
| Card | `.o-card`, `.o-card-h`, grid `.o-grid` `.o-c-*`, `.o-statgrid` | 303 / 122 | |
| Badge, avatar, progress | `.o-badge`, `.o-avatar`, `.o-progress` | 194 / 94, 16 / 13, 8 / 7 | Badge tones: `brand, info, success, warning, danger, gold, ai` |
| Tabs, list, steps, tiles | `.o-tabs`, `.o-list`, `.o-stepper`, `.o-tile` | tabs 7 / 7, list 39 / 26 | Tiles support select all and a live count |
| Table | `.o-table` | 38 / 37 | Wrap wide tables so they scroll inside their card |
| Search, pagination | `.o-search`, `.o-pager`, `Views/Shared/_FilterForm.cshtml` | search 22 / 22, pager 7 / 7 | Filtering and paging happen on the server |

Examples:

```cshtml
<partial name="~/Views/Shared/Ui/_PageHeader.cshtml" model="@(new UiPageHeader(L["Page.Title"].Value, L["Page.Lead"].Value))" />

<partial name="~/Views/Shared/Ui/_StatCard.cshtml" model='@(new UiStat(L["Students"].Value, $"{Model.Students}", Icon: "grad", Class: "o-c-4"))' />

@* Class null = own card. Class "" = already inside a card. Class "o-card" = the state is the card. *@
<partial name="~/Views/Shared/Ui/_EmptyState.cshtml" model='@(new UiState("empty", "book", L["None"].Value, L["NoneText"].Value, Class: "o-card"))' />
```

Hand-written `o-pagehead` and `o-state` blocks that remain have rich content (badges, links, mixed text, action
buttons). They use the same CSS, so a visual change reaches them. Move one to the partial only when the output stays identical.

## 5. Forms

| Need | Use | Notes |
|---|---|---|
| Text, email, number, password, date, time | `.o-field` > `.o-label` + `.o-input` | 418 / 109 controls with `o-input`, `o-select`, `o-textarea` |
| Select, textarea | `.o-select`, `.o-textarea` | |
| Searchable dropdown | `data-o-combo` (`shared/orbit-combo.js`) | 23 / 9 |
| Multi-select | `.o-tile` checkboxes (`data-o-tiles`) | |
| Checkbox, radio, toggle | `.o-check`, `.o-switch` | 62 / 28 |
| Academic year | `select data-o-year-picker` (`shared/year-picker.js`) | Uses the shared dialog frame |
| Required field | `required` on the control and `<span class="o-req" aria-hidden="true">*</span>` in the label | |
| Errors | `asp-validation-for` with `.o-error`; dialog errors `.o-alert.o-modal-error` | Server validation stays the authority |
| Actions | `.o-modal-f` in dialogs; `.o-row` under forms | Primary action last |

### Files

`Views/Shared/Ui/_AttachmentPicker.cshtml` with `UiAttachmentPicker(Prefix, MaxFiles, MaxFileBytes, Types, Hint)`,
behaviour in `shared/orbit-ui.js` (`data-o-picker`). Used 5 times in 4 files.

- Choose by button or drag and drop. Image thumbnails. Remove one. With `MaxFiles` 1 a new choice replaces the old one.
- Type, size and count are checked in the browser with localized messages in a `role="alert"` line.
  This is a convenience only: the server checks every file again.
- Pass `Types` (for example `"xlsx"`) together with a `Hint` that names them.
- Posts with the normal form as `files`. There is no upload progress bar; only the video studio (`shared/videos.js`) has one.

Separate on purpose: video and thumbnail upload, profile photo cropper, CV reader, chatbot spreadsheet attach.
Legacy, still to move: the announcement form picker (`school-announcements/announcements.js`), the textbook drop zone
(`admin/textbook-workspace.js`), and plain `<input type="file">` fields on application and AI source forms.

## 6. Feedback and interaction

| Need | Use | Consumers |
|---|---|---|
| Dialog | `<dialog class="o-modal [sm lg]">` with `.o-modal-h`, `.o-modal-b`, `.o-modal-f`; `data-o-open`, `data-o-close` | 141 / 70 |
| Confirmation | `data-o-confirm` or `OrbitUI.confirm` | 112 / 38 |
| Details loaded on demand | `dialog data-o-remote` with `data-o-url` | |
| Toast | `OrbitUI.toast(text, { tone })`, `OrbitUI.flash` for after a reload | 21 / 14 |
| Inline alert | `.o-alert [info success warning danger]` | 197 / 91 |
| Popover menu | `.o-pop` with `data-o-pop-toggle` | |
| Loading | `aria-busy="true"` and pending button state; AI jobs `Views/Shared/_AiJobs.cshtml`, `shared/ai-jobs.js` | |
| Errors, access denied, session end | `Views/Shared/Error.cshtml`, `shared/error-pages.css`, account access pages | |

Legacy toasts: `quiz/quiz.js` (old quiz pages), `shared/assignments-ui.js` (old public channel page),
`car-lab/car-lab.js` (message inside the simulation, domain specific). Do not copy them.

## 7. ORBIT specific components (shared foundations, separate behaviour)

| Area | Source |
|---|---|
| Channel post, video cards and dialogs | `Views/Shared/Channel/` with `shared/channel-feed.js`, `videos.js` |
| Learning meetings | `Views/LearningMeetings/`, `shared/learning-meetings.css` |
| AI job progress | `Views/Shared/_AiJobs.cshtml` |
| Profile identity | `Views/Shared/_ProfileIdentity.cshtml`, `_ProfilePlacements.cshtml` |
| Application and approval status | `Views/Shared/_HiringStatus.cshtml` and `.o-badge` tones |
| Plans and payment artwork | `Views/Shared/_PlanArtwork.cshtml`, `shared/billing.css`, `subscriptions.css` |
| Lab and experiment cards | `Views/Lab/`, `wwwroot/physics-lab/` |
| Exports (PDF, Excel, Word, PowerPoint) | Server code; colours from `Ai/TeacherStudio/PresentationEngine/Theme/OrbitDeckTheme.cs` |

## 8. Classification

| Class | What |
|---|---|
| Already shared and compliant | Sidebar, buttons, dialogs, confirmations, toast (`OrbitUI`), form controls, searchable dropdown, back button, tokens |
| Shared but inconsistent | Page headers, empty states and stat cards written by hand; tables without `o-table` on exam result pages; public pages that stack older stylesheets |
| Duplicated, safe to move next | Announcement file picker, textbook drop zone, old quiz toast |
| Intentionally separate | Timetable grid (`sp-grid`), lesson planner table, lesson player table, lab simulations, charts, illustrations, export themes |
| Needs the owner's approval | Removing the older public stylesheets, merging the account layout (`Views/Account/_AccountLayout.cshtml`) into the shell, removing the old legacy colour aliases |

Known debt: exam result pages are Arabic only and not styled with `o-table`; `Views/CommercialCheckout` receipt print uses one neutral
hex colour inside a payment controller; school timetable and planner tables have their own responsive rules.

## 9. Changing the identity centrally

Only with the owner's approval.

1. Colour, radius, shadow and font values: `shared/orbit-tokens.css`, both themes. Do not rename tokens.
2. Update the same pairs in `tests/design-contrast.cjs` and run it.
3. Fonts: only the `@font-face` blocks in `orbit-tokens.css`.
4. Check the local token values listed in section 2 and the hero surfaces in `shared/meridian.css`.
5. Sidebar look: `shared/portal-shell.css` only (`workspace-shell.css` is the top bar). Assistant look: `shared/ai-chatbot.css`.
6. Logo: replace the artwork in `wwwroot/brand` with `tools/brand`; every page uses the class, so nothing else changes.
7. Exports: `OrbitDeckTheme.cs` (PowerPoint, Word, lesson video), same values as the web palette.
8. Update this file, `ORBIT-UI.md`, `DESIGN-SYSTEM.md` and the design section of `AGENTS.md` in the same change.
9. Update the approved palette list in `tests/design-architecture-guard.cjs` and the retired list in `tests/design-palette-scan.cjs`, then check all roles in both languages and both themes.

Known: the two photographs on the sign-in page show a laptop screen rendered before this identity; render them again with `tools/login-scene`.
