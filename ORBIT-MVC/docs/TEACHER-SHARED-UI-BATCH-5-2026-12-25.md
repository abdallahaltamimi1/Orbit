# Batch 5: teacher workspace and shared UI (2026-12-25)

No migration, no commit, no hosted AI request. The lesson and tutor engines were not changed.

## Create lesson
- The page shows the details of the lesson and four tiles (strategy, components, phases, outputs) with a summary and an Edit or Preview button. Additional settings are a fifth dialog.
- The dialogs are inside the same `<form>`, so closing one keeps the choice and the request carries the same fields as before.
- An error in a closed dialog is repeated on its tile, and the dialog with the first error opens.

## Channels
- Every list opens `/channel-workspace/{id}`. `ChannelHeader` reads the header once for the posts and the assignments.
- The settings are a dialog behind the gear. `/school-channels/{id}/settings` still works and opens it (`?settings=1`) for who may change something, otherwise the posts.
- `ERR_CONNECTION_REFUSED`: the application had stopped at startup (missing PayPal credentials, fixed in Batch 4). No route or redirect was at fault. Port 5153 speaks HTTPS only.

## Timetable
- One grid, two tabs (`?view=draft|published`). Changed periods are marked and counted.
- `restore` copies the publication into the draft. The publication stays as it is until the next confirmed publication.
- Several periods: subject, teacher (chosen by itself when there is one), periods, one button. Drag and drop and the period dialog change the same hidden fields, and all wait for "Save draft".
- The server checks the assignments and every conflict of a teacher with the drafts and publications of the other sections, and names the periods and the section. A refused save leaves the page as it is.
- ORBIT records no required number of weekly periods, so only the allocated number is shown. The database allows one active teacher per subject and section.

## Reports and files
- `report.js` draws all report pages. `figures()` is shared with Academic Monitoring and the evaluations.
- Definitions, notes and exact chart values are behind the "i". What has no data gets one line and no card.
- `.o-file.pdf` and `.o-file.excel` in `orbit-ui.css` are the colours of every download button (red and blue). CSV downloads use the blue one.
- The assistant no longer explains how it works. Warnings about missing data and limits stay visible.
