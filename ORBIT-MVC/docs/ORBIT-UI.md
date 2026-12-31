# ORBIT design system (Aqua Horizon and Midnight Orbit) and interaction components

This document explains the shared look and how the interaction components behave. The list of every component, its files and its users is in [`UI-COMPONENTS.md`](UI-COMPONENTS.md). The live showcase is at **`/design-system`** (Admin only), and `AGENTS.md` holds the permanent rules for Codex and Claude.

## 1. Identity and tokens
- Single source of truth: `Orbit.Web/wwwroot/shared/orbit-tokens.css`. Sections: **Palette** (the only place with brand hex values), **Semantic** (what a colour is *for*, light theme then dark theme), **Shape** (spacing, radius, type scale, fonts, motion, layout sizes).
- Approved identity (owner, 2026-12-27). **Aqua Horizon** (light): Deep petrol `#062F3B` · Ocean teal `#006B73` · Orbit aqua `#20D5CF` · Soft aqua `#DDF5F4` · Page `#F3F9FA` · Surface `#FFFFFF` · Text `#102F3B` · Secondary `#617D86`. **Midnight Orbit** (dark): Space `#07141F` · Surface `#102630` · Sidebar `#06212D` · Glow `#20D5CF` · Text `#DDF5F4` · Secondary `#9BB7C2`. Darker and lighter steps (`--ds-brand-50 … 950`) carry text and fills where 4.5:1 contrast is needed: small secondary text is `--ds-muted` `#54707A`, because `#617D86` is only 4.1:1 on the page colour.
- Light: clean white sidebar, very light aqua page, white cards, ocean teal actions, deep petrol text, subtle shadows, no decorative background. Dark: petrol surfaces, a quiet star field behind the workspace and the sidebar (`orbit-brand.css`), aqua actions and light text. The theme button sets `data-theme` on `html` and `body`.
- Use semantic tokens everywhere: `--ds-bg --ds-surface --ds-surface-2 --ds-border --ds-ink --ds-muted --ds-link --ds-primary --ds-primary-hover --ds-on-primary --ds-primary-soft --ds-focus --ds-success/-warning/-danger/-info (+ -soft) --ds-sidebar-* --ds-space-*`, plus `--ds-s-*` spacing, `--ds-r-*` radius, `--ds-fs-*` type, `--ds-dur-*` motion, `--ds-shadow-1..3`.
- Legacy names (`--orbit-*`, `--identity-*`, `--orbit-green-*`) are aliases kept in `green-identity.css` / `tokens.css` so older pages follow the tokens. Do not add new legacy names.
- **To change the palette:** edit `orbit-tokens.css` only, then run `node tests/design-contrast.cjs` (WCAG pairs, both themes) and `node tests/design-palette-scan.cjs` (no retired colour literals). No view needs editing.
- Retired, do not reuse: the Lagoon, Meridian, Emerald/cyan and Aqua & Teal identities, then `footer-identity-boundary.css` (it froze old colours) and the old palette-preview page (now redirects to `/design-system`).

### Typography and illustration

Working surfaces stay opaque. Use a light foreground on deep petrol and ocean teal and a dark foreground on aqua, always through the paired tokens.

| Role | Arabic | English |
| --- | --- | --- |
| Display | Alexandria 550, 1.6 leading | Inter 660, 1.25 leading |
| Reading | IBM Plex Sans Arabic 400 and 600 | Inter 400 and 600 |
| Sizes | 30 / 24 / 20 px headings, 16 px reading, 14 px secondary | Same scale |

Both layouts use the local faces in `orbit-tokens.css`. The language switches the display family, weight, line height and control size together. Use `--ds-fw-display` and `--ds-lh-display` for headings. `meridian.css` (the file name is historical) applies the type to legacy and current MVC pages. The server-rendered sidebar owns selection, collapse and mobile navigation. Preserve the role-specific routes.

Use the shared `_PlanArtwork` partial inside a hero banner at most once per view. Its teacher, school, student and portfolio scenes are decorative. Give all actions and learning content their own text outside the illustration. Do not place it in data tables, forms or instructional figures.

Check the brand contract and contrast pairs with `node tests/design-contrast.cjs` and `node tests/design-palette-scan.cjs` from ORBIT-MVC. Then check both directions in real workflows, including sign-in, the phone drawer, tables, validation and keyboard focus. Screenshot comparisons alone cannot verify workflow access or accessibility.

## 2. Shared layout and component catalogue (reuse before creating)
| Area | Where it lives | Use |
|---|---|---|
| Sidebar, top bar, account menu, theme/language | `portal-shell.css`, `workspace-shell.css`, `workspace-shell.js`, `_OrbitLayout`, `Models/WorkspaceNavigation.cs` | every role gets the same frame; never restyle `#orbit-rail` in a page and never build a sidebar in JavaScript |
| Page header | `Views/Shared/Ui/_PageHeader.cshtml` (`UiPageHeader`) | one title, optional lead, eyebrow and actions |
| Statistic card | `_StatCard.cshtml` (`UiStat`), `o-kpi` | KPI with icon, semantic tone, optional link (list filter) and selected state; see "Statistic cards and fact list" |
| Fact list | `_Facts.cshtml` (`UiFact`), `o-facts` | structured information as icon + label + value |
| Loading / empty / success / error | `_EmptyState.cshtml` (`UiState`), `.o-skeleton` | same states on every page |
| Buttons, cards, badges, alerts, tooltips (`data-o-tip`), tables, search, filters (`.o-toolbar`), pagination (`.o-pages`), forms, dropdowns, checkboxes, radios, switches, chips | `orbit-components.css`, `orbit-ui.css` (`o-*` classes) | see the showcase for exact markup |
| Modal, drawer, confirmation, wizard, popover, toast | `orbit-ui.css` + `orbit-ui.js` | sections 3-8 below |
| AI chatbot | `ai-chatbot.css` + the `AiChatbot` view component | one widget for every role |

Button states: default, hover, `:active`, focus-visible, disabled and `aria-busy="true"` (shows a spinner while saving). Animations use `--ds-dur-*` and stop under `prefers-reduced-motion`.

## 3. Permanent UX principles
1. **Selection First, Typing Last** - lists, switches, chips and radios before free text.
2. **Modal First** where appropriate - create, edit, confirm and multi-step flows open in a dialog, drawer or wizard; pages stay short.
3. One consistent visual hierarchy: one page title, one primary action per area.
4. Minimal unnecessary navigation.
5. Reuse before creating; no duplicated component designs and no conflicting CSS. A new component needs approval and an entry in the showcase.

---

## Interaction components (modal-first standard)

Files: `orbit-ui.css` (imported by `orbit-components.css`), `orbit-ui.js`, layout `Views/Shared/_OrbitWorkspaceLayout.cshtml`
(used by the School and Admin workspaces; the Student and Teacher workspaces use `_OrbitLayout`, which loads the same tokens and components). Everything is progressive enhancement: forms and links keep working without JavaScript.

## Rules
- Main pages stay short: lists, summaries and navigation. Creating, editing, confirming and multi-step flows happen in a **modal**, **drawer** or **wizard**.
- Destructive or irreversible actions always go through a **confirmation dialog**. Success and failure messages are **toasts** (or the inline error of the open dialog).
- Dialog text is localized (`SchoolPagesResource` / `AdminPagesResource` / `SharedResource`). Generic strings (Close, Cancel, errors) come from `Ui.*` in `SharedResource`.
- Only `o-*` classes and `--ds-*` tokens; logical CSS properties; no inline colours.

## Modal / drawer
```html
<button class="o-btn" type="button" data-o-open="#year-dialog">New year</button>

<dialog id="year-dialog" class="o-modal" aria-labelledby="year-dialog-t">   <!-- class "o-drawer" for a side panel; add sm / lg for width -->
  <form method="post" action="/x/save" data-o-async data-o-success="Year saved.">  <!-- data-o-async: post with fetch, follow the redirect, show a toast -->
    @Html.AntiForgeryToken()
    <div class="o-modal-h"><h2 id="year-dialog-t">New year</h2><button class="o-iconbtn" type="button" data-o-close aria-label="Close">…</button></div>
    <div class="o-modal-b">
      <div class="o-alert danger o-modal-error" role="alert"><span class="o-modal-error-text"></span></div>   <!-- server errors appear here -->
      …fields…
    </div>
    <div class="o-modal-f"><button class="o-btn secondary" type="button" data-o-close>Cancel</button><button class="o-btn" type="submit">Save</button></div>
  </form>
</dialog>
```
- `data-o-open="#id"` on a button or a link (keep an `href` as the no-JavaScript fallback page). `?dialog=id` in the URL opens a dialog on load; `data-o-open-on-load` on the dialog does too.
- Row actions with one shared dialog: put `data-o-set-<name>="value"` on the trigger; in the dialog use `data-o-bind="<name>"` (text) and `data-o-field="<name>"` (input value / checkbox) and `<form data-o-action="/x/{name}/delete">` (URL template).
- Opening from a trigger resets the form unless the trigger or dialog has `data-o-keep`.
- Escape, the close buttons and a press on the backdrop close the dialog (`data-o-modal-static` on the dialog disables the backdrop press). Focus returns to the trigger.

## Confirmation
Add `data-o-confirm="Message"` to a form (or a submit button, or a link). Optional: `data-o-confirm-title`, `data-o-confirm-ok`, `data-o-confirm-tone="danger"`.
Server-side confirmation pages that already exist stay as the no-JavaScript fallback.

## Wizard
`<dialog class="o-modal lg" data-o-wizard>`: put each step in `<div class="o-step">`; footer buttons `data-o-back`, `data-o-next`, and the submit button with `data-o-submit hidden`.
`<span data-o-step-label class="o-step-count">` shows "Step n of m". On the last step `[data-o-review="fieldName"]` elements show the entered values. Each step validates before moving on.

## Popover (row menus)
```html
<div class="o-pop"><button class="o-iconbtn" type="button" data-o-pop-toggle aria-haspopup="menu" aria-expanded="false" aria-label="Actions">…</button>
  <div class="o-menu" role="menu"><a role="menuitem" href="…">Open</a><button role="menuitem" type="button" data-o-open="#x">Edit</button></div></div>
```

## Detail dialogs loaded on demand (remote dialogs)
```html
<button type="button" data-o-open="#grade-details" data-o-url="/schools/…/grades/{id}/details">Details</button>
<dialog id="grade-details" class="o-modal" data-o-remote data-o-loading="Loading…" data-o-failed="Could not load the details."></dialog>
```
The dialog starts empty. On open, `orbit-ui.js` shows a title and a close button, fetches `data-o-url` and puts the answer inside the dialog. The server returns only the inner markup
(`.o-modal-h` with an `<h2>`, `.o-modal-b`, `.o-modal-f`) from a partial view that checks the user's permission. A failed or redirected answer shows `data-o-failed`. Dialogs can stack: a button inside one dialog may open another.
Closing any dialog returns the focus to its opener; Tab and Shift+Tab stay inside the top-most dialog.

## Choice tiles (select several at once)
```html
<form method="post" action="…" data-o-async data-o-tiles>
  <div class="o-seg"><button type="button" data-o-mode="ready" aria-pressed="true">Ready</button><button type="button" data-o-mode="custom" aria-pressed="false">Custom</button></div>
  <div data-o-mode-panel="ready">
    <button type="button" data-o-select="all">Select all</button> <button type="button" data-o-select="none">Deselect all</button>
    <div class="o-tiles"><label class="o-tile"><span class="o-tile-top"><input type="checkbox" name="levels" value="1" /><span class="o-tile-badge">01</span></span><span class="o-tile-name">Grade 1</span><span class="o-tile-note">Added before</span></label>…</div>
  </div>
  <div data-o-mode-panel="custom" hidden><input name="customName" data-o-required /></div>
  <button type="submit" data-o-count-label="Add ({0})" data-o-custom-label="Add">Add (0)</button>
</form>
```
A tile that already exists is rendered `checked disabled data-o-taken` inside `label.o-tile.is-taken` (the `.o-tile-note` tag then shows). The hidden mode panel is disabled, so only one source is posted. The submit button shows the live count and is disabled at zero.
`select[data-o-taken-from]` with `<option data-taken="A,B">` disables the tiles that the chosen option already has and fills `[data-o-taken-list]`.

## Attachment picker
```html
<form method="post" action="…" enctype="multipart/form-data" data-o-async data-o-needs-file>   <!-- data-o-needs-file: submit stays disabled until a file is chosen -->
  <partial name="~/Views/Shared/Ui/_AttachmentPicker.cshtml" model='new UiAttachmentPicker("my-prefix", limits.FileCount, limits.FileBytes)' />
  …
</form>
```
Replaces the bare browser file input wherever files are attached (school, teacher and student pages). The partial renders its localized text (`Ui.*` in `SharedResource`) and the limits as `data-*` attributes, so it works in every layout. `orbit-ui.js` (`data-o-picker`) lists the chosen files with their real sizes, lets the user remove one and warns about type (PDF, JPG, PNG, WebP), size and count before upload. The real `<input type="file" name="files">` stays in the form, so existing endpoints receive the files unchanged. Pass the server's own upload limits so the warning matches the server rule; the server still validates every file.

## Channel post card
`<partial name="~/Views/Shared/Channel/_ChannelPostCard.cshtml" model="new ChannelPostCardModel(page, post)" />` with `shared/channel-feed.css` (and `channel-feed.js` for the tabs, comments and in-place like/comment). One card for school, teacher and student channels: author, time, type badge, text, attachment cards, like and comment row, collapsible comments and a three-dot menu. Every button is shown from the channel grant (`ChannelGrant`) and the server re-checks it on every POST. The edit, attach, delete, report and comment dialogs are the shared modals, declared once by the page (see `Views/ChannelWorkspace/Details.cshtml`).

## My channels page (Teacher and Student)
Route `/channel-workspace`. Files: `Views/ChannelWorkspace/Index.cshtml`, `wwwroot/channel-workspace/channel-list.{css,js}` (layout and behaviour only; every component is shared: `o-card`, `o-btn`, `o-badge`, `o-seg`, `o-search`, `o-tile`, `o-pop`, `o-modal`, `o-pages`, `o-state`), strings `Channels.*` in `WorkspaceResource`, data from `ChannelWorkspaceController.Index` (`ChannelCard`: real student and post counts from two grouped queries).
- A teacher sees the channels they own (each card has Open, Manage and a three-dot menu); a student sees the public channels plus the private ones they joined, with a "Join a private channel" button that opens the existing channel-ID form in a modal.
- Filter (All / Public / Private, with counts), search (ignores Arabic diacritics and alef/yeh/teh-marbuta variants) and paging (9 per page, shown only when there is more than one page) run in the browser over the cards the server rendered.
- Create channel is one centered modal that posts to the existing `POST /channel-workspace/independent`. Public or private is chosen with two `o-tile` radio cards (field `privateChannel`, default public). The plan rules, subject check and private-channel limit stay on the server; its plain-text refusal is shown in the dialog.
- A public channel answers with a redirect (the page reloads and the new card appears). A private channel, and "Change invitation code" in the Manage dialog, answer with `JoinCode.cshtml`; `channel-list.js` reads the `data-join-code` / `data-join-channel-id` attributes from that answer and shows the code once in its own dialog, then reloads so the list and the channel version are fresh. The old full page remains the no-JavaScript fallback.
- Subject icons: `OrbitIcons.ForSubject(code)` maps the catalogue code (physics, chemistry, math, biology) to the shared icons `atom`, `flask`, `sigma`, `leaf`; anything else uses `book`. No image upload.

## Statistic cards and fact list
Live examples: `/design-system` (section "Statistics & facts"). Files: `Views/Shared/Ui/_StatCard.cshtml`, `Views/Shared/Ui/_Facts.cshtml`, `Models/UiComponents.cs` (`UiStat`, `UiFact`), `wwwroot/shared/orbit-ui.css`.

**Statistic card (`o-kpi`)**
```html
<div class="o-statgrid compact">   <!-- "compact": narrower cards that fit a side column; without it the cards are larger -->
  <partial name="~/Views/Shared/Ui/_StatCard.cshtml" model='new UiStat(label, value, hint, "mail", "info", href, selected)' />
</div>
```
- `UiStat(Label, Value, Hint, Icon, Tone, Href, Selected)`. Without `Href` the card is a `div`; with `Href` it is a link (`a.o-card.o-kpi`) with hover, a visible focus ring and the link text (value + label) as its accessible name.
- Tone: `brand`, `info`, `success`, `warning`, `danger` tint the whole card (icon on a surface chip, value in the ink colour, so contrast stays high); `ai`, `gold`, `neutral` only colour the icon (the original behaviour); empty keeps the plain card.
- Filtering: point `Href` at the same page with a query string and let the server filter. Set `Selected` on the card that matches the active filter; it renders `aria-current="true"` and the selected outline. Keep the unfiltered totals on the cards so the numbers do not jump.
- Layouts: `o-statgrid` (auto-fit), `o-statgrid compact`, or an `o-grid` with a column class around each card. On phones the cards stack their icon above the value; `compact` keeps two columns.

**Fact list (`o-facts`)**
```html
<partial name="~/Views/Shared/Ui/_Facts.cshtml" model='new List<UiFact> { new("pin", label, value), new("calendar", label, "2026-11-17", "ltr") }' />
```
- `UiFact(Icon, Label, Value, Dir)`: an icon chip, a quiet label and the value (`Dir="ltr"` for dates and numbers inside Arabic text). The list wraps to as many columns as fit; add the class `stack` to the `<ul>` for one column. Put your own card and heading around it. Unlike a `dl`, it is a list, so it passes the accessibility rules without nested wrappers.

## Vacancy details page (School > Teaching vacancies)
`Views/Recruitment/Job.cshtml` (school manager branch) with `wwwroot/school-recruitment/vacancy-details.css`. The CSS only lays the page out (`vd-*`: header, two columns, description columns, skill chips, phone table); every component is shared: `o-card`, `o-badge`, `o-btn`, `o-table`, `o-search`, `o-select`, `o-avatar`, `o-pop` menu, empty state, modals, **`o-kpi` statistic cards and `o-facts`**.
- Header card (icon, title, status badge, employment and experience chips, small token-coloured illustration, Edit and Publish/Close buttons; the history menu appears only when history exists), an information card (`_Facts`), a description card (overview, skill chips, qualification list; only the parts the school filled in) and four statistic cards (`_StatCard` links).
- A statistic card filters the applications table (`?status=Pending|Shortlisted|Rejected`) and the active card has `aria-current="true"`. The toolbar is a GET form (`search`, `status`, `sort=newest|oldest`), so search, filter, sort and paging work without JavaScript and the server validates every value. Counts come from one grouped query over the real application statuses.
- On phones the table becomes a list of small cards. Edit uses the shared modal; Close and Publish use the shared confirmation (`data-o-confirm`).
- **Pending localization cleanup:** the new `Jobs.V.*` strings (29 keys, Arabic and English) are temporarily in `PublicPagesResource` because `SchoolPagesResource` carried another session's uncommitted announcements edits. Once those are committed, move the `Jobs.V.*` keys from `PublicPagesResource(.en).resx` to `SchoolPagesResource(.en).resx` (School pages belong there), add the matching `SP[...]` lookups in `Job.cshtml`, and run `node tests/localization-contract.cjs`.

## Instant filter and collapsible cards
`<input type="search" data-o-filter="#list">` narrows `#list` while typing (no Apply button): items carry `data-o-filter-item data-o-filter-text="…"`, optional children `data-o-filter-child data-o-filter-text="…"`,
and `[data-o-filter-empty hidden]` is the "no match" message. Matching ignores case, Arabic diacritics and alef/yeh/teh-marbuta variants.
`<button data-o-collapse aria-expanded="true" aria-controls="body-id">` hides or shows `#body-id` (give the body `data-o-collapse-body`).

## Toast
`OrbitUI.toast("Message", { tone: "success|danger|warning|info", detail: "optional" })`, `OrbitUI.flash(message)` (shown on the next page load).
`<div hidden data-o-toast data-tone="success">Message</div>` rendered by the server becomes a toast on load.

## Other
`select[data-o-autosubmit]` submits its form on change. `OrbitUI.confirm({title, message, ok, tone})` returns a promise for script-driven confirmations.
Patterns in `orbit-ui.css`: `.o-kpi`, `.o-attn`, `.o-todo`, `.o-fold`, `.o-pipe`, `.o-bars`, `.o-toolbar`, `.o-formgrid`, `.o-def`, `.o-action`, `.o-gridcards`, `.o-link-card`, `.o-rowactions`, `.o-table-foot`, `.o-pages`.

## Searchable select (`o-combo`)
Files: `wwwroot/shared/orbit-combo.js`, `wwwroot/shared/orbit-combo.css` (imported by `orbit-components.css`). Live example: `/design-system` ("Searchable select").
```html
<div class="o-field">
  <label class="o-label" for="subject">Subject</label>
  <select id="subject" class="o-select" data-o-combo data-o-combo-empty="No matching results"><option value="">Choose</option>…</select>
</div>
<script src="/shared/orbit-combo.js" defer></script>
```
- Progressive enhancement: the native `<select>` stays in the form (hidden) and is the source of truth. The script moves the select's `id` to the visible input (the select becomes `<id>-native`), so the label points at the input. The first option with an empty value is the placeholder.
- ARIA combobox pattern (`role="combobox"`, `aria-expanded`, `aria-controls`, `aria-activedescendant`, listbox of options). Keyboard: Down/Up, Home/End, Enter, Escape. Matching ignores case, Arabic diacritics and alef/yeh/teh-marbuta variants.
- To change the options from script, replace the `<option>`s and call `OrbitCombo.refresh(select)`; set `select.disabled` before refreshing to disable the control. A change made by script should dispatch `change` so listeners run.

## Create Lesson pages (Teacher)
Routes `/teacher/lessons` (entry: exactly two cards), `/teacher/lessons/create` (Create Lesson Content) and `/teacher/lessons/prepare` (Prepare Lesson); the result opens on the saved-lesson page `/teacher/ai-studio/{id}` (preview, edit, regenerate a section, save, download). Files: `Controllers/TeacherLessonsController.cs`, `Views/TeacherLessons/*`, `Views/TeacherAiStudio/Draft.cshtml`, `wwwroot/teacher-lessons/lesson-forms.{css,js}` (layout and behaviour only; every component is shared: `o-card`, `o-btn`, `o-chip`, `o-check`, `o-field`, `o-textarea`, `o-alert`, `o-badge`, `o-crumbs`, `o-combo`). Strings: `TeacherAiResource` (`Lesson.*`), nav label `Nav.CreateLessonHub` in `SharedResource`.
- Rules: no timelines, step lists or progress cards. Selection first: the four curriculum lists are searchable and dependent (subject > grade > unit > lesson), duration/format/language are chips, strategy is ORBIT AI or a tick list, components are checkboxes; the only typing is one optional instructions box. While the AI works the main button shows its busy state and one friendly line.
- Data is never hardcoded: `TeacherLessonCatalog` builds the lists from the real curriculum tree (active nodes, subjects with approved sources the teacher may read) and the teacher's own teaching assignments (matched to a curriculum grade by grade level and subject name; no match means the teacher chooses). An independent teacher has no assignments and uses the same lists.
- Components map to the engine's fixed sections (see `TeacherLessonOptions`); unticked parts are dropped after generation, images/experiments/videos/homework are requested as suggestions inside the existing sections (no images are inserted, no video links are produced).
- Prepare Lesson fills the school's official Word template (`LessonPreparationTemplate`): the AI writes structured sections, the teacher reviews them, and a NEW `.docx` is produced by replacing Word content controls tagged `orbit.<Field>` (fields: the ten Prepare sections plus `Topic`, `Subject`, `Grade`, `DurationMinutes`). The template file is `App_Data/lesson-templates/lesson-preparation.docx` or `Orbit:TeacherStudio:PreparationTemplate:Path` (optional `:Name`, `:Language`); an optional `<template>.mapping.json` (`{"controls":{"TagInTemplate":"Outcomes"}}`) maps other tags. With no valid template the page explains it and generation is blocked on the server as well. `dotnet run --project tests/LessonTemplateChecks` checks the pipeline with a fictional fixture (not the official template).
