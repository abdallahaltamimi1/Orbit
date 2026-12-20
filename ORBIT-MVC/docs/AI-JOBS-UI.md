# Lesson generation in the background

The planner, studio and student lesson forms share the tracker in `Views/Shared/_AiJobs.cshtml` and `wwwroot/shared/ai-jobs.js`. The workspace layout renders it for signed-in teachers and students with the corresponding AI feature enabled. The existing plain form actions remain as a fallback for browsers without JavaScript. Other AI actions, such as regenerating a section or answering a tutor question, keep their existing handlers.

## Request lifecycle

- The planner sends its form to `/teacher/lessons/{workflow}/job-input` for the same validation, template check and normalization as the original MVC submission. The studio submits the lesson fields directly. A new student lesson calls `/student/ai-learning/sessions` to create or reuse an owned Discover session. An existing session already has its ID.
- Generation goes through `POST /ai/jobs`. A browser lock covers the initial request. The browser uses an owner-scoped digest of the submitted job to reuse the idempotency key after an interrupted submission. It keeps no lesson text in browser storage.
- Server responses supply progress, allowed actions and result links. The workspace checks recent jobs on page entry and when visibility returns. It polls while a job is active and backs off on network errors. Pending cancellation can still end in a completed result. Opening a result or dismissing its notification leaves the job in recent history.
- Prices come from the current credit policy and service pricing. The UI never charges credits or estimates a balance. The API supplies the latest 20 requests and no lesson titles or historical charges. The tracker distinguishes them by kind, time, state and attempt.

## Browser checks

Use an existing isolated Phase527 host with the AiJobs migration present, the scripted verification provider enabled and real providers disabled. Verify the server and catalog before running. The test registers synthetic teacher and student accounts and retains their test data. It performs no database provisioning or cleanup.

Run `node tests/ai-jobs-browser.cjs` with Playwright, Edge and axe-core available. Set the following environment variables.

| Variable | Value |
| --- | --- |
| ORBIT_JOBS_FIXTURE | ORBIT_Phase527_TeacherAi_20261205 |
| ORBIT_JOBS_URL | HTTPS localhost origin for the isolated host |
| ORBIT_JOBS_SUBJECT | Active Physics subject catalog ID |
| ORBIT_JOBS_LESSON | Approved Force and acceleration curriculum lesson ID |
| ORBIT_AXE_PATH | Absolute path to axe.min.js |
| ORBIT_JOBS_SHOTS | Optional local screenshot directory |

For the scripted cancellation case set the test host's `Orbit__Ai__Jobs__HeartbeatInterval` to `00:00:00.500` and `Orbit__Ai__Jobs__PollInterval` to `00:00:01`. The scripted delay is eight seconds. Point the test host's preparation template configuration to the approved English and Arabic Word files.

The Arabic student flow selects the English source language of this fixture. The browser suite exercises RTL and LTR, dark and light modes, 320–1440 px layouts, duplicate submissions, refresh, cancellation, retry, background navigation, recruitment links, structured lessons, fallback, failed regeneration and cross-account isolation. It does not establish real model quality or metered credit deductions.
