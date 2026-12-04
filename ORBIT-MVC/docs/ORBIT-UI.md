# ORBIT interaction components (modal-first standard)

Files: `orbit-ui.css` (imported by `orbit-components.css`), `orbit-ui.js`, layout `Views/Shared/_OrbitWorkspaceLayout.cshtml`
(used by the School and Admin workspaces). Everything is progressive enhancement: forms and links keep working without JavaScript.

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

## Toast
`OrbitUI.toast("Message", { tone: "success|danger|warning|info", detail: "optional" })`, `OrbitUI.flash(message)` (shown on the next page load).
`<div hidden data-o-toast data-tone="success">Message</div>` rendered by the server becomes a toast on load.

## Other
`select[data-o-autosubmit]` submits its form on change. `OrbitUI.confirm({title, message, ok, tone})` returns a promise for script-driven confirmations.
Patterns in `orbit-ui.css`: `.o-kpi`, `.o-attn`, `.o-todo`, `.o-fold`, `.o-pipe`, `.o-bars`, `.o-toolbar`, `.o-formgrid`, `.o-def`, `.o-action`, `.o-gridcards`, `.o-link-card`, `.o-rowactions`, `.o-table-foot`, `.o-pages`.
