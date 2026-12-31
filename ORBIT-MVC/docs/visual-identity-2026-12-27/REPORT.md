# ORBIT visual identity: implementation report (2026-12-27)

Aqua Horizon (light) and Midnight Orbit (dark) are implemented through the existing design system. Nothing was
committed, pushed or deployed. No database migration.

## 1. Palette

Source of truth: `Orbit.Web/wwwroot/shared/orbit-tokens.css`.

| Role | Light | Dark |
|---|---|---|
| Page / space | `#F3F9FA` | `#07141F` |
| Surface | `#FFFFFF` | `#102630` |
| Sidebar | `#FFFFFF` | `#06212D` |
| Primary actions | `#006B73` | `#20D5CF` |
| Aqua accent and glow | `#20D5CF` | `#20D5CF` |
| Soft aqua / selected | `#DDF5F4` | `#0D3F46` |
| Deep petrol | `#062F3B` | `#062F3B` |
| Primary text | `#102F3B` | `#DDF5F4` |
| Secondary text | `#617D86` | `#9BB7C2` |

Two derived values were needed for contrast; the approved colours are unchanged.

- Small secondary text uses `#54707A`: `#617D86` is 4.4:1 on white and 4.1:1 on the page colour.
- The current-menu gradient ends at `#00828A`, not full aqua, so its white label stays readable.

## 2. Logo

In `Orbit.Web/wwwroot/brand/`: `orbit-logo.svg`, `orbit-logo-dark.svg`, `orbit-symbol.svg`, `orbit-symbol-dark.svg`,
`orbit-symbol-small.svg`, `favicon.svg`, `favicon.ico`, and `png/` (logo at 4 widths in both variants, symbol from 16
to 512, Apple touch icon). `wwwroot/favicon.ico` was replaced. Pages use the `.orbit-logo` class
(`shared/orbit-brand.css`); sources and rebuild steps are in `tools/brand/`.

The vector was traced from your raster reference. Overlaid on it, 2.9% of the outline and 3.7% of the colour differ
visibly. If the designer's original vector exists, replace the traced one with it.

## 3. Sidebar (all roles, one component)

Logo and divider at the top, teal gradient on the current item with a soft glow, end chevrons that mirror in Arabic,
symbol only when collapsed. Light is plain white. Dark has stars and an aqua light. Menu items, order, sizes, drawer,
logout and permissions are unchanged. A Student-only colour override was removed.

## 4. Assistant (all roles, one component)

The official robot on a petrol circle with an aqua ring, always at the bottom of the reading end, 56px (52px on
phones). Petrol to teal header, message bubbles with the robot, pill quick actions, round send button. Page styles
that moved or resized it were removed. Conversation logic, actions and permissions are unchanged. Nothing from the
illustration was added (no expand or new attach feature).

## 5. Also changed

- Dark workspace pages share one night sky (still on phones and with reduced motion).
- Old hand-drawn and text logos replaced on public, sign-in, registration, error and lab headers. Layouts unchanged.
- C#: `OrbitDeckTheme.cs` holds the new export colours, the PowerPoint theme is named "ORBIT Aqua Horizon", and
  `SlideRenderers.cs` picks the English subheading colour by background (aqua on dark slides, dark teal on light).
- Documents: `AGENTS.md`, `docs/ORBIT-UI.md`, `docs/DESIGN-SYSTEM.md`, `docs/UI-COMPONENTS.md`, two older
  export documents (marked retired) and the Codex handover.
- Guards: the approved palette, logo files and export colours are now checked; Lagoon and Aqua & Teal colour
  literals fail the palette scan.

## 6. Test and build results

- `ORBIT.sln` build to a separate folder: 0 errors, 1 warning that was there before
  (`SchoolEvaluationsController.cs:116`). Not a `devenv.com` build.
- Pass: design architecture, components, contrast (108 pairs, 0 failures), palette scan, teacher navigation,
  localization contract, teacher, student, classroom and profile guards.
- Every page of Student, Teacher, school member, School, Admin and public, in Arabic and English, light and dark,
  desktop and phone, before and after: 760 loads compared, no changed menu, status or redirect, no script error,
  no new failed request, sideways scroll or duplicate stylesheet. Screenshots were checked by eye on a sample.
- A sample PowerPoint validates with no issue and carries the new colours.
- Test copies only. The Admin assistant was switched on in one test copy for screenshots and switched back off.

## 7. Before and after (before on the left)

- [Desktop, light](01-desktop-light.jpg)
- [Desktop, dark, Arabic](02-desktop-dark-arabic.jpg)
- [Phone, dark, Arabic](03-phone-dark-arabic.jpg)
- [Assistant and phone menu](04-assistant-and-drawer.jpg)
- [Public pages](05-public-pages.jpg)

## 8. Limitations and remaining inconsistencies

- The Home page keeps its own night sky. Its "new world" words are ocean teal on a dark photograph and hard to
  read: worth fixing in the Home Page phase.
- In Arabic PowerPoint summary slides the bullet dots sit at the left, far from the right-aligned text. The layout was
  not changed by the identity work.
- In Arabic report PDFs a section name such as "9-A" is shown as "A-9" (text direction, not colour).
- `school-login/school-login.css` and `school-login-theme.css` are no longer linked. Not deleted without approval.

## 9. For learning

- **What and why:** a colour, logo or component is defined once and every page reads it, so the identity cannot
  drift page by page.
- **Files to study:** `orbit-tokens.css` (values), `orbit-brand.css` (logo and sky), `portal-shell.css` (sidebar),
  `ai-chatbot.css` (assistant), `OrbitDeckTheme.cs` (exports).
- **Request flow:** `_OrbitLayout.cshtml` adds the sidebar and assistant components, the browser loads the CSS, and
  each `var(--ds-...)` resolves to the light or dark value according to `data-theme`.
- **Concepts:** CSS custom properties, logical properties for right-to-left, one view component for many roles. In
  C#, `const` fields in a static class are the export equivalent of tokens, and `condition ? a : b` picks the
  subheading colour.

## 10. Corrections round (later on 2026-12-27)

Sections 1 to 9 describe the first round. This round fixed what it left open and two faults found on the way.

**School sign-in.** It was unstyled because its stylesheet only imported the Login styles, which had since been
rebuilt. The view now uses the approved Login layout and `login.css`, with the School texts, route, fields and
"Register your school" link. Three decorative lines are no longer shown: "Continue your journey", "Welcome back" and
"Learn. Teach. Discover.". The Login page itself is unchanged.

**Counters showing {0}.** `IHtmlLocalizer` fills arguments only when it writes to the page; its `.Value` returns the
raw template. The two Admin counters and the school section chips ("Section {0}") now use `IStringLocalizer`. The
numbers come from the same queries. `tests/localization-contract.cjs` now fails on that pattern.

**Laptop screen.** The eight sign-in pictures were rendered again with `tools/login-scene`, which photographs the
real assistant. Same desk, books and composition. The tool now skips Razor comments and serves `.webp`.

**Assistant, a fault from round one.** A minimum height on replies let a long conversation squash them over the next
message. Fixed in `ai-chatbot.css`; checked with 13 messages on desktop and phone.

**Exports, a gap from round one.** 140 slide icons still had the old teal `#4FA3A5` and old navy `#121A24` inside the
picture files. Repainted to `#006B73` and `#062F3B`, same shapes and transparency; the design guard now checks them.

**Export samples** (invented content, the application's own export code, no AI request):

- PowerPoint, Arabic and English: no validation issue; opened in PowerPoint; only approved colours plus the coral and
  amber accents that were kept.
- Lesson video, Arabic and English: one frame of each scene, drawn by FFmpeg from the app's video script. Sound and
  a full video file were not produced.
- Reports: Word, PDF (through LibreOffice) and Excel were produced. They use neutral grey borders and no brand colour.

**Checks.** `ORBIT.sln` builds with 0 errors and the 1 earlier warning (not a `devenv.com` build). The ten guards
pass. In the browser on isolated copies: both sign-in pages in both languages, both themes and at phone width, with a
refused and a successful School sign-in; the Admin counters; the section chip (a test section was added and deleted);
and the long conversation. The full 760-page comparison was not repeated.

Pictures: [laptop before and after](06-sign-in-laptop.jpg), [export samples](07-export-samples.jpg),
[school sign-in](08-school-sign-in.jpg).

**C# concept:** `IHtmlLocalizer` returns HTML that is formatted late, while being written; `IStringLocalizer` returns a
finished string. Use the second when the text goes into a `string`, such as a model property.
