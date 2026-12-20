# Educational video studio

## Design discovery

The student lesson player had an inactive video step. Teachers could download a presentation or open assessments, but could not request a video from the same content. The lesson workspace had room for one entry next to resources. The shared job tracker understood lesson generation and treated every result as a document link. The new experience follows the existing lesson workspace, draft tools and student player. Recruitment navigation remains in the shared rail.

## Interaction design

- Teachers can use Lessons → Video studio, enter from the AI studio, or open the selected saved lesson from the draft toolbar. Only active Create content is listed. The existing source checks apply. A preparation is not a presentation. The lesson link, PowerPoint export and questions stay with the selected source.
- Students can open the studio from personal learning or select Educational video in the player. Direct entry keeps that session selected, even outside the recent list. Choose another lesson opens recent sessions with lesson content. The page links back to the lesson, quiz or results as available. No quiz progress is changed by watching a video.
- The cover identifies the source. It is an illustration, not a playable preview. The single primary action starts generation. The user chooses an existing lesson, never retypes its title, and sees the voice, language, caption status and credit policy before submitting. A single matching choice is selected automatically. On narrow screens the controls move below the cover.
- Only actual completed results receive thumbnails, playback controls, a caption switch and downloads. Playback uses the browser's accessible native controls and does not autoplay. Loading a video never replaces a lesson or starts another generation.
- The existing feature gates and video switch control the entry points. The backend picks the voice. The page calls the existing CanSpeak check and respects AllowSilentVideo. Arabic Piper is labeled evaluation only in a permitted evaluation environment. It is never offered as a production choice. No voice names, file paths, commercial configuration, credentials, model changes or production switches are shipped.

## How to follow a request

1. Start in the teacher and student index views or student session. They project their existing authorized model into `Models/VideoStudioPage.cs`, a small presentation model. The query selects a view or an existing choice. It grants no access.
2. `Views/Shared/_VideoStudio.cshtml` renders a common layout and `_VideoCover.cshtml` renders the source artwork. `_VideoStudioHead.cshtml` loads page assets. All copy comes from the shared English and Arabic resources. `wwwroot/shared/video-studio.css` uses ORBIT tokens and logical layout properties.
3. `wwwroot/shared/ai-jobs.js` reuses the existing anti-forgery token, idempotency handling, polling, cancellation and retry. It sends TeacherLessonVideo with draftId or StudentLessonVideo with sessionId to POST /ai/jobs. It does not submit a voice or a role. The existing worker checks the lesson again, writes progress and produces the files. The UI does not write to the database.
4. The tracker publishes the latest status through a page event. `wwwroot/shared/video-studio.js` updates the library without creating another poller. It binds the returned result URL to a video element and loads its captions.vtt. It uses an owner-scoped local source ID to match a job to a title already visible on this device. Unknown matches use the kind and completion date. It never stores lesson text or media.
5. The owner-only video controller checks every request. A seek can request a byte range. The download links use the same protected endpoints. Downloads leave the application and should be handled as private files.

## Contract requests for Cloud

| Gap | Requested contract |
| --- | --- |
| Complete library and cross-device titles | A paginated, owner-authorized video list with stable ID, source type and ID, safe display title, language, actual narration mode, duration, creation and expiry dates, availability, caption tracks and result URL. Respect deleted, archived or revoked sources. The current recent job list has only 20 entries across all job types. |
| Lesson availability in the chooser | Return a renderable flag and localized reason code with each history item. The current job handler can refuse an item after sources change. |
| Narration settings | Provide a capability list of permitted languages, licensed voices and optional modes. Accept and validate selected IDs only if configurable. Today the lesson language and server voice are fixed. Do not expose local paths. |
| Delivery and sharing | No share button until an explicit permission and audience contract exists, including student privacy, revocation and expiry. Lesson sharing does not confer video sharing rights. |
| Media accessibility | Provide caption language and transcript metadata, media descriptions for essential non-verbal information and a poster endpoint for efficient thumbnails. These require content-level validation beyond automated page audits. |

## Verification

Run `node tests/video-studio-browser.cjs` against the already migrated isolated Phase527 host described in AI-JOBS-UI.md, with Cloud's video options enabled for this test host, an installed English voice and FFmpeg. The suite uses real rendering and creates isolated test accounts. It never provisions or resets a catalog. The existing AI job regression remains runnable through `node tests/ai-jobs-browser.cjs`. Production configuration and authenticated test state do not belong in Git.
