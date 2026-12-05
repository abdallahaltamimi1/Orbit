# Student Dashboard → AI Learning

## Confirmed cause

The Student Dashboard search form submitted `search` to `/lessons/lessons.html`. `PublicController.Lessons` rendered the legacy lesson catalog, and `wwwroot/lessons/lessons.js` handled its “Start learning” button with a static lesson match. When no static lesson matched and its unused `OrbitConfig.learningEndpoint` was absent, the script said that AI integration was still needed. It never called the implemented Student AI Learning controller or service.

## Request flow after the fix

With Student AI Learning enabled, the dashboard submits `topic` to `GET /student/ai-learning`. `StudentAiLearningController.Index` checks the feature switch and Student identity, pre-fills the topic, and lists only curriculum choices in an active hierarchy and the student's verified school grade. The student explicitly chooses an edition and a subject, unit or lesson in the existing modal. `POST /student/ai-learning/start` calls `StudentAiLearningService.CreateAsync` to create the existing private session; a manually authored lesson is not required. Subsequent actions use the same service and shared RAG engine. The existing source authorization, curriculum edition filter, quota, rate limit, and usage log remain in place. With no relevant approved sources, Explain reports `NoRelevantSources` and does not fabricate an answer.

The legacy lesson catalog still supports browsing. Its “Start learning” button now opens the same AI entry for an authenticated Student when the feature is on. When the feature is off, the catalog shows an accurate availability message instead of claiming that AI integration has not been built. The dashboard shows localized loading, cancellation, and error states while opening AI Learning.

## Focused verification and current data limit

Live HTTPS browser verification with an existing demonstration Student account passed 14/14 checks, including Arabic topic handoff, both entry buttons, loading/cancel/error behavior, and a 390px Arabic Deep Space layout without horizontal overflow. The Release build and localization contract passed. The existing AI integration checks already cover Subject-node session creation without a manually authored lesson, edition isolation, and insufficient-source behavior.

At verification time `ORBIT_Development` contained no curriculum nodes, two existing sources and five existing chunks. No curriculum or RAG content was uploaded, seeded, or modified. The live page therefore correctly explains that an eligible curriculum edition and subject must be configured before a session can start. End-to-end generation from this dashboard remains unverified against owner-approved content until the owner configures the curriculum and sources.
