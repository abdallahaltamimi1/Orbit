# Handover: shared UI consolidation (2026-12-27), for Codex and later sessions

Read [UI-COMPONENTS.md](UI-COMPONENTS.md) before further interface work, including the Student redesign.
Nothing was committed. Codex had no session activity after 00:14 while these edits were made.

## Files in the Student redesign area that changed

| File | Change |
|---|---|
| `Orbit.Web/wwwroot/shared/portal-shell.js` | Removed the sidebar, mobile toggle and page tidying built from `localStorage.orbitUser`, and the Student loader that depended on it. The server sidebar is the only one. Theme handling and the motion and presentation loaders stay. |
| `Orbit.Web/Areas/Student/Views/Student/Dashboard.cshtml` | `orbit-components.css` is linked only when the shell is absent (it was linked twice). |
| `Orbit.Web/Views/Lab/Library.cshtml`, `Views/Public/{CarLab,ForcesLab,Labs,Lesson,Lessons,Practice,Quiz,Result,Plans}.cshtml` | Same rule for the duplicated stylesheet link. |

`journey.css`, `journey.js`, `desk.css` and `_OrbitLayout.cshtml` were not edited.

## Rules that are now checked

`node tests/design-architecture-guard.cjs` fails on a second stylesheet link, a sidebar built in JavaScript,
a palette change, and on any increase in local colours, restyled shared classes or new `z-index` numbers in a page
stylesheet. If an approved design needs one, record it with `--update-baseline` in the same change and say why.

## Shared parts that changed

- `UiPageHeader`, `UiStat` and `UiState` accept `Class`. Defaults render the same markup as before.
- The attachment picker accepts drag and drop, shows image thumbnails and takes optional `Types` and `Hint`.
- New tokens `--ds-z-*` and `--ds-icon-*`. New class `.o-req` for the required-field asterisk.
- The year picker dialog uses the shared `.o-modal` frame.

## Later the same day: the approved identity (Aqua Horizon and Midnight Orbit)

The owner approved the final identity, so Lagoon is retired. Read `UI-COMPONENTS.md` sections 2, 3 and 9.
Nothing was committed. In the Student redesign area these changed:

| File | Change |
|---|---|
| `wwwroot/student-dashboard/journey.css` | Removed the Student-only sidebar colours and identity card, and the Student-only position and size of the assistant: both are now the shared ones for every role. The side column reserved for the launcher went from 4rem to 5rem. |
| `wwwroot/physics-lab/lab.css` | The focus ring uses the aqua token. |

Do not move or resize `#orbit-chat`, or restyle `#orbit-rail`, from a page stylesheet.
