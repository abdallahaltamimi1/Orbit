# ORBIT-MVC localization contract (Phase 3, v1)

Owner: Phase 3 (Claude). Consumers: Phase 4 (Codex) and every later view. Baseline: Phase 2 snapshot `f69373c`, branch `phase3-localization`.
Status: **published before implementation**; the infrastructure lands in the next commits on `phase3-localization` without changing anything below.

## 1. Cultures and defaults
- Supported: `ar` (default, right-to-left) and `en` (left-to-right). Nothing else.
- Unknown or missing preference means `ar`. `Accept-Language` is **not** used.

## 2. How the culture is chosen
- Cookie `.AspNetCore.Culture` (the ASP.NET default), value `c=en|uic=en` or `c=ar|uic=ar`, `Path=/`, 1 year, `SameSite=Lax`, `HttpOnly`, `Secure` on HTTPS.
- Set it only through **`GET /culture?culture=<ar|en>&returnUrl=<local url>`**. It answers `302` to `returnUrl` when that is a local URL (`Url.IsLocalUrl`), otherwise to `/`. Any other culture value changes nothing (still `302`). No other code should write the cookie.
- The language switcher in the workspace top bar (and any new switcher) is a plain link to that endpoint. No browser storage is authoritative.

## 3. Resources (.resx)
- Folder `Orbit.Web/Resources/`. Marker classes live in namespace `Orbit.Web.Resources`:
  - `SharedResource` - words used everywhere (shell, navigation, buttons, statuses, errors).
  - `WorkspaceResource` - Phase 3 role pages (dashboards, profile, settings, channels, exchange, studio, planner).
- **Arabic is the neutral file** (`Name.resx`), English is `Name.en.resx`. A key must exist in the neutral file; the English file may lag (the Arabic text is shown until it is translated).
- New feature areas add their **own pair** (`Resources/<Area>Resource.resx` + `.en.resx` and an empty marker class `public sealed class <Area>Resource;`). Do not edit Phase 3's files; this avoids merge conflicts.
- Key format `Area.Page.Element` in PascalCase, for example `Teacher.Dashboard.Title`, `Common.Save`. Use `{0}` placeholders, never string concatenation of translated fragments.

## 4. Using them
- Views: `@inject IHtmlLocalizer<SharedResource> L` then `@L["Common.Save"]`, `@L["Teacher.Dashboard.Welcome", name]`.
- Controllers and view components: `IStringLocalizer<T>` with the same marker type.
- Validation messages: `AddDataAnnotationsLocalization` is on, using `SharedResource`.
- Never hard-code user-visible Arabic or English in new views; keep technical text out of resources.

## 5. Direction and layout
- `<html lang dir>` is derived from the request culture. `_OrbitLayout` rewrites the `lang` and `dir` values of `ViewData["HtmlAttributes"]`, so existing views need no change; `_AccountLayout`, the workspace layouts and the error pages use the same helper.
- Helper: `OrbitCulture.Current` (`Code`, `IsRtl`, `Dir`) in `Orbit.Web.Models`.
- CSS must use logical properties (`margin-inline-start`, `inset-inline-end`, `text-align: start`) so one stylesheet serves both directions.
- Legacy pages that still build their DOM in JavaScript read `localStorage["orbit.student.v1"].lang`. `shared/culture-sync.js` (loaded by `_OrbitLayout`) overwrites it from `<meta name="orbit-culture">` on every page load, so the server culture always wins.

## 6. Formatting
- Numbers and dates use the request culture (`ar` and `en` both render Western digits). Do not format with `CultureInfo.InvariantCulture` unless the value is not shown to people.

## 7. What Phase 4 must do
1. Add only new resource pairs for new text; use the `/culture` endpoint for any language control.
2. Leave `_OrbitLayout`, the shell components (`WorkspaceRail`, `WorkspaceActions`), `Program.cs` localization registration and the Phase 3 resource files to Phase 3. If a change is needed, ask for it in the integration notes.
3. Run `tests/localization-contract.cjs` (added by Phase 3) before integrating: it fails on missing neutral keys and on keys referenced in views that do not exist.
