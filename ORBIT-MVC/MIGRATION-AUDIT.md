# ORBIT MVC migration audit

## Readiness

All 42 original paths now have MVC endpoints. Functional parity remains partial. The final five paths require Identity, and planner entitlement, publishing, meeting admission and shared exchange remain blocked. Signed-in MVC tests were not run. No SQL Server data or schema was changed.

## Inventory

[audit-route-status.txt](audit-route-status.txt) lists all 42 original HTML entry points, the source HTTP status and the final MVC HTTP status from an anonymous browser with no configured provider. All 42 source requests returned 200. MVC returned 200 for 18 paths and 302 for 24 paths (one navigation alias and 23 Identity challenges). No inventoried paths returned a route-level 404. Source HTTP 200 means the HTML document was served. Browser-side role gates can redirect afterward.

The MVC route aliases and MVC-only routes are below. Paths with braces use GUID route constraints. The inventory records endpoint availability separately from visual fidelity.

| Area | MVC endpoints |
| --- | --- |
| Landing | GET /, /home, /index.html, /hompage/hompage.html |
| About and contact | GET /about, /about/about.html, /contact, /contact/contact.html. POST /api/contact |
| Public catalogues and experiences | GET /pricing, /lessons, /lesson, /lab, /car-lab, /channels, /channel, /jobs. Each has a matching /slug/slug.html canonical path |
| Supplemental public pages | GET /shared/presentation-guide.html, /palette-preview/index.html and /class-details/class-details.html. The class-details route redirects to /lessons/lessons.html |
| Student learning | Student-only GET /practice/practice.html, /quiz/quiz.html, /result/result.html and /achievements/achievements.html |
| Settings | Student, Teacher and School GET /settings/settings.html |
| Protected tour | GET /school-tour/school-tour.html |
| Sign-in | GET /login, /login/login.html, /school-login/school-login.html. POST /login, /school-login/school-login.html and /logout |
| Registration | GET /register, /registration/registration.html, /school-registration/school-registration.html. POST /register, /registration/registration.html and /school-registration/school-registration.html |
| Account | GET /account, /account-profile/account-profile.html, /access-denied. GET and POST /account/edit and /account/change-password |
| School review | GET /admin/school-reviews and /admin/admin.html. POST /admin/school-reviews/{id}/approve |
| School access | GET /schools/{schoolId}/access |
| Academic years | GET /schools/{schoolId}/academic-years. Under that prefix, POST /save and /{yearId}/activate |
| Sections | Under the academic years prefix, GET /{yearId}/sections. POST /{yearId}/sections/create and /{yearId}/sections/{sectionId}/maintain |
| Student roster | Under the academic years prefix, GET /{yearId}/roster and POST /{yearId}/roster/save |
| Subjects | GET /schools/{schoolId}/subjects. Under that prefix, POST /adopt and /{subjectId}/status |
| Teachers and assignments | Under the academic years prefix, GET /{yearId}/teachers and /{yearId}/teachers/{teacherId}. POST /{yearId}/teachers/{teacherId}/assignments |

HomeController's conventional Index, Privacy and Error actions lack mapped routes under the current attribute-only routing. The production exception handler points at /Home/Error, which needs separate verification and repair. The Bootstrap template layout is the default in _ViewStart, but the ORBIT views explicitly select either _OrbitLayout or _AccountLayout. Bootstrap does not cascade into those views. _ViewImports adds the MVC tag helpers. _OrbitLayout emits the imported HTML and body attributes and uses AssetBase to resolve relative paths from the source page's original folder.

## Baseline differences and repairs

- The 11 imported public views have source-matching head and body markup after Razor escaping. Shared navbar and footer are inherited from that markup. The asset hash comparison found three differing files among static files present on both sides, contact/contact.js and school-tour/tour-data.js and tour-ui.js. These support MVC contact submission and protected tour integration. Tour Razor markup also changes two account links.
- Login originally set theme on the HTML element and a wrapper. The source premium stylesheet selects the body. Views/Account/Login.cshtml now loads the existing public appearance script in the head. wwwroot/account-login.js keeps the keyboard-operable password reveal and leaves appearance to the shared script. That restores saved preference precedence and the body selector.
- The MVC-only RTL account layout had a separate operating-system-only dark mode. Views/Account/_AccountLayout.cshtml and wwwroot/account.css now follow the existing ORBIT appearance preference, including auto mode, with the shared palette for dark surfaces.
- Registration GET returned HTTP 500 without a configured provider. IsSqlServer initializes the context before it can return a result. Controllers/AccountController.cs now checks the registered context options first. With no provider the form can render with an empty subject list, and login and registration POST return HTTP 503 after antiforgery validation. The existing SQL query and Identity writes remain on the configured path.
- School login maps to the general login shell, and the registration aliases map to one simpler MVC form. Original registration scenes, full profile layouts, recovery delivery and external sign-in remain open. Existing academic and review screens use the MVC account shell.
- The Landing teacher-dashboard link points at an unported route. Other missing destinations in the route inventory include role dashboards and profiles, school management, applications, meetings, teacher studio, timetable-related UI, notifications and settings. Static browser-local workflow screens cannot substitute for server-authorized workflows and persisted data.

## Database configuration

OrbitAuthentication configures EF SQL Server for localhost with Windows authentication only when Development and Orbit__DevelopmentDatabase specify the isolated catalog ORBIT_Development (current Code First configuration). Otherwise a missing value leaves the context without a provider, and an invalid or non-development value is rejected. This audit used an unconfigured development host. It did not connect to SQL Server, run migrations, or modify data. The SQL-backed account smoke suite writes test records and was excluded.

## Baseline verification

- Baseline solution build passed. Final Orbit.Web build passed with zero warnings and errors using a separate output directory because an existing host locked the usual app executable.
- Edge ran the original Vite frontend and MVC side by side. [Baseline results](audit-browser-before.txt) record dark-mode loads at widths 1440, 768 and 390. The [public comparison log](audit-public-comparison.txt) records matched viewport and theme checks on the 11 imported pages. All 66 matched combinations returned 200 on both applications, with matching RTL direction, effective theme and document scroll width. No page exceptions or failed local HTTP responses were observed in those loads. On both applications the Landing mobile menu expanded and collapsed at 390 px, and a theme change at 1440 px persisted across reload.
- [Account regression results](audit-browser-after.txt) cover both themes at all three widths. Login and registration rendered in RTL within the viewport. Keyboard password reveal and hide worked, and the registration fields changed with the selected role. Anonymous requests to the tour, account, review and academic-year screens redirected to login. Account POSTs without a configured provider returned 503 with valid antiforgery tokens.
- audit-screenshots/ contains before images for original and MVC login and registration and after images of the repaired MVC pages. Registration before images for MVC show the HTTP 500. These are smoke checks and comparison captures. No full pixel-diff or authenticated visual pass was completed.
- Still unverified in this audit are authenticated role sessions, tenant and write behavior, the protected tour after login, contact submission, search and filters, drag-and-drop, pagination, notifications, and full keyboard navigation.

## Continuation batches

| Batch | Implemented | Verification and limits |
| --- | --- | --- |
| 1 | Imported presentation guide and palette preview into the existing Razor layout. Preserved the class-details destination as an MVC redirect. | Edge matched title, direction, width and background at 1440, 768 and 390 px. The palette toggle, language switch and illustrative search worked. The guide has a fixed appearance in the original. The first class-details check raced the original meta refresh. The rerun waited for the lesson catalogue. |
| 2 | Rebuilt school login from the original shell and styles. The existing Identity handler validates credentials, role, account status, lockout, antiforgery and local return URLs. | Both themes and all three widths, keyboard password reveal, HTTP 400 without a token and HTTP 503 with a valid token on the unconfigured host. Demo buttons and client-side account processing were removed from the form. School login defaults to Arabic RTL. Full bilingual and success-animation parity remain open. |
| 3 | Restored legacy registration and school registration with original layout CSS, the general page's role picker and scene bundle, and server-rendered forms for the existing Identity fields. Kept /register available. | Both themes and all three widths. Role controls update field visibility by keyboard or mouse. Legacy form endpoints reject missing antiforgery tokens and return 503 when unconfigured. The general page uses the real subject catalogue when configured. School website, logo, description and recruitment specializations are omitted because the existing handler does not persist them. |
| 4 and 5 | Added practice, quiz, results and achievements Razor views, requiring the Identity Student role. Quiz, result and achievement views share one script and stylesheet. Device-only progress is keyed by the authenticated account ID and begins with zero XP. Reused the existing Admin-only school-review action for the legacy Admin URL. | Original quiz-to-result flow produced 100% in a browser fixture. Anonymous MVC access was challenged, including with the original frontend's browser-only session fixture. Signed-in MVC rendering, quiz scoring and progress remain unverified. The admin alias covers school review only. |
| 6 | Added the original settings UI for Identity Student, Teacher and School roles. Settings change browser appearance, language and motion preferences without a server write. | Original settings preview and save worked. MVC challenged anonymous access. Signed-in MVC appearance and interaction remain unverified. |

Each batch built the solution using a separate output folder to avoid locking the existing development host. Final build passed with zero warnings and errors. Only ORBIT-MVC files changed. The original frontend served as the Vite reference and received no source edits. No database was created, no migrations were run, and no Figma files were edited.

### Files and ownership

- PublicController.cs, SchoolReviewController.cs and Views/Public implement the public imports, redirects and protected GET endpoints. wwwroot holds the corresponding original page assets, with shared quiz and settings adaptations.
- AccountController.cs and Views/Account implement the legacy account presentations with one Identity action per operation. The two registration views share credential and school-field partials. The school-login POST requires the School role. The satellite script skips hidden antiforgery fields and uses the MVC confirmation field name.
- tests/migration-appearance.cjs captures matched source/MVC PNGs and records browser state plus the percentage of viewport pixels whose RGB channels differ by more than 16. This is a screenshot difference signal. It includes differences from dynamic canvas content, fonts and time-dependent content. It does not prove visual equivalence.
- [Public screenshot comparison](audit-migration-public-final.txt), [final school login comparison](audit-migration-school-login-final.txt), [batch 1](audit-migration-batch-1.txt), [batch 2](audit-migration-batch-2.txt) and [batch 3](audit-migration-batch-3.txt) record verification. Batch 4's anonymous learning comparisons landed on login on both hosts. They are not comparisons of the protected page content. The final route log records the MVC authorization challenges.

### Previous remaining-route inventory

| Original URLs | Work remaining |
| --- | --- |
| /student-dashboard/student-dashboard.html, /student-profile/student-profile.html | Port the dashboard and profile against the existing Identity account and server-side enrollment scope. Move timetable, assignment and classroom UI off the browser-local account model. |
| /teacher-dashboard/teacher-dashboard.html, /teacher-index.html, /teacher-profile/teacher-profile.html, /teacher-profile/teaching-profile.html, /teacher-studio/teacher-studio.html, /lesson-planner/lesson-planner.html | Port teacher workspace, public/consented profile projections and publishing or drafting actions. Add the teacher-index redirect once its target works. |
| /school-dashboard/school-dashboard.html, /school-management/school-management.html | Compose the original school shell from the existing scoped academic routes. Bind the selected school through manager membership and reuse years, sections, rosters, subjects and assignments. Implement the missing timetable and monitoring services separately. |
| /teacher-directory/teacher-directory.html, /applications/applications.html, /meetings/meeting.html, /notifications/notifications.html | Use server-side profile visibility, application and participant relationships. The source uses local browser accounts and local recruiting, meeting and notification data. No server-backed success was simulated. |
| /exchange/exchange.html | Port listings, requests and ownership with a server-authorized workflow before enabling writes. |

Start with the student dashboard. Reuse AccountController.Profile and the existing Identity Student policy, wire real links to practice, quiz, settings and the protected tour, then bind enrollment-scoped views. After a valid Identity environment and authorized fixtures are available, compare the protected pages at the same widths and themes and exercise navigation, persistence, settings and role denial. The portfolio, admin controls beyond school review, original account profile shell, registration extras, and complete interaction and accessibility checks remain open.

### Final browser results

The public comparison completed all 108 combinations across 18 URL entries, two themes and three widths. All rendered routes returned 200 after redirects. The comparison runner reported no page exceptions or failed local HTTP responses during the runs. 73 comparisons registered zero changed pixels at the configured threshold. Final school-login captures ranged from 10.16% to 21.83% changed pixels, so that interface still has visible differences. The registration captures likewise show differences and are not marked equivalent.

[Native account form checks](audit-migration-form-submission.txt) verified that general registration, school registration and school login each submitted an antiforgery token through the actual form and rendered the unavailable message with HTTP 503 on the unconfigured host. These tests did not create accounts or exercise configured SQL behavior.

## Latest continuation

| Batch | Routes | Implemented and scoped |
| --- | --- | --- |
| Student | /student-dashboard/student-dashboard.html, /student-profile/student-profile.html | Reused the dashboard hero markup, original styles, mascot and observatory. Identity Students see their own active enrollments and effective placements at approved schools. The dashboard links to existing learning pages, settings, tour and antiforgery-protected logout. The legacy profile path redirects to the existing account-profile route, matching the original destination. |
| School | /school-dashboard/school-dashboard.html, /school-management/school-management.html | Reused the existing manager-membership query and ORBIT recruitment cards. Approved active managers can select their school and navigate to its existing academic-year and subject pages. Pending schools appear on the dashboard without a management link. Management rejects school IDs outside the caller's approved active memberships. |
| Teacher | /teacher-dashboard/teacher-dashboard.html, /teacher-index.html, /teacher-profile/teacher-profile.html, /teacher-directory/teacher-directory.html | Teachers see active assignments scoped to their Identity account. The legacy index redirects to the teacher dashboard. Profile access is limited to the owning teacher or an approved active school manager viewing an active, available teacher who opted into school sharing. The directory searches opted-in profiles by name or subject. CV files and private teaching content are excluded. |
| Activity | /applications/applications.html, /notifications/notifications.html | Teachers can read their submitted applications. Teacher and School users can read their own notifications, with an additional active-manager check for school-scoped notices. Application writes, status transitions, notification marking and resource navigation were not ported. |
| Public appearance | Existing registration, school-registration and school-login routes | Restored the original shared Back control in both registration views. Restored English school-login labels, headings, direction, password reveal labels and registration link text through the existing language preference. The prototype demo sign-in controls remain excluded. |

### Latest verification

- All batch builds and the final solution build passed with zero warnings and errors. No original source, database or Figma files were edited.
- Browser route checks verified anonymous Identity challenges for the ten new URLs on the batch and final hosts. A source browser role fixture was used on the original Vite app only. The original student profile and teacher index resolved to their expected destinations. The MVC dashboard image and CSS URLs returned 200. [Route and browser checks](audit-continuation-routes.txt)
- The public screenshot run completed 18 combinations over three routes, Light and Dark, and 1440, 768 and 390 px. No local response errors or page exceptions occurred. General registration now differs by 1.14% to 5.29% at the existing RGB threshold. School registration differs by 2.04% to 15.44%, and school login by 10.16% to 21.83%. School-login keyboard password reveal, registration role controls and account antiforgery/503 checks ran in the same matrix. [Appearance comparisons](audit-continuation-appearance.txt)
- Authenticated MVC navigation, SQL result materialization, scope denial between signed-in accounts, and protected screenshot comparisons were not run. The student and teacher dashboard search, timetable, tasks and meetings UI and the school recruitment workflows remain partial. The missing role and data integration cannot be replaced by the original browser-local account store.

### Previous remaining 404s

| Route | Blocker |
| --- | --- |
| /teacher-profile/teaching-profile.html | Needs a student-visible published teaching projection with verified channel or classroom membership. School recruitment consent alone does not authorize this view. |
| /teacher-studio/teacher-studio.html | Original publishing writes to browser-local channel and asset stores. Needs server-side channel ownership, posting and media handling. |
| /lesson-planner/lesson-planner.html | Drafts can remain local, but the original also hands worksheets to channel publishing and checks subscription entitlements. Separate device-only drafting from server-backed sharing and entitlement checks. |
| /meetings/meeting.html | Needs authorized organizer and recipient resolution plus a room provider that enforces admission. The original browser-only room link cannot protect private sessions. |
| /exchange/exchange.html | Needs a server-side model for listings, ownership, requests and visibility. Browser-only requests do not reach other members. |

**Next starting point.** Extract the existing lesson-planner draft, edit and export flow into an Identity Teacher route, isolate drafts by authenticated account, and gate worksheet sharing on a real owned-channel action. Then port studio and teaching-profile reads against the same channel authorization. Run signed-in comparisons with authorized existing dev accounts and an already configured catalog when available.

### Latest modified files

- Controllers/StudentController.cs, Controllers/TeacherWorkspaceController.cs, Controllers/ActivityController.cs and Controllers/AccountController.cs.
- Views/Student/Dashboard.cshtml, Views/TeacherWorkspace, Views/Activity, Views/Account/SchoolDashboard.cshtml, Views/Account/SchoolManagement.cshtml and Views/Account/Profile.cshtml.
- Views/Account/LegacyRegistration.cshtml, Views/Account/SchoolRegistration.cshtml, Views/Account/SchoolLogin.cshtml and wwwroot/school-login/school-login-language.js.
- MIGRATION-AUDIT.md, audit-route-status.txt, audit-continuation-routes.txt, audit-continuation-appearance.txt and the corresponding audit screenshots.

The protected source/challenge matrix completed 60 comparisons at the three widths and two themes. Neither the original fixture runs nor the anonymous MVC challenge loads reported page exceptions or failed local HTTP responses in that matrix. English-to-Arabic school-login switching and the translated keyboard password toggle passed. The English content check is separate from the Arabic screenshot comparison. No development account or database access was attempted.

## Final frontend route batch

| URL | MVC behavior | Remaining dependency |
| --- | --- | --- |
| /lesson-planner/lesson-planner.html | Teacher-only route with original planner styling and a 503 availability view. | The source planning and productivity checks consult the original browser subscription state, which MVC cannot trust. No configured server entitlement source exists in this project or its checked-in schema. Draft creation, editing, device-local storage and export are blocked behind that unresolved check. Nothing reads or rewrites the original storage keys. |
| /teacher-studio/teacher-studio.html | Teacher-only read of the caller's active independent channels using the server Identity ID. Dashboard links to the studio and planner. | Publishing, school-channel access, media attachment and entitlement checks require dedicated server actions. The original browser mutation scripts are excluded. |
| /teacher-profile/teaching-profile.html | Student-only read for a database teacher GUID. Shows public independent channels and private independent channels with an active, current membership for that student. Returns 404 for an invalid GUID or no visible channels. | School classrooms require effective placement and section grants. Legacy demo identifiers and channel links are not mapped to database-backed channel pages. Recruitment consent, private portfolio files and unpublished content are outside this projection. |
| /meetings/meeting.html | Read-only learning-meeting details for an authenticated organizer or captured recipient with current membership in an active independent channel. Missing or inaccessible records return 404. | School meetings, interviews and actual private room admission require separate authorization and a provider that enforces it. The response does not expose the room key or mount the original public room embed. |
| /exchange/exchange.html | Student-only 503 availability view using the original exchange stylesheet and hero title. | No server-backed listing, visibility, ownership or request lifecycle was found. No browser-only listing or request is presented as shared. |

The existing professional-profile header now uses the original portfolio initials styling when no verified image is available. The original CSS is reused on all five new views. These are partial presentations, with no pixel parity claim.

### Verification

- The final solution build completed with zero warnings and errors. The route inventory contains 42 paths, with no unmapped 404s. All five new URLs returned the Identity login challenge for anonymous requests. Five original stylesheets and the shared appearance script returned 200. [Final browser log](audit-final-frontend.txt)
- Edge loaded the original reference and anonymous MVC destinations at 1440, 768 and 390 px in Light and Dark modes. The source role fixture was used as a frontend reference only. Its storage data did not authenticate the MVC request. The original studio resolved to the teacher dashboard in that fixture. Browser checks confirmed the login appearance and mobile keyboard password reveal. These are challenge comparisons, not authenticated layout comparisons of the new pages.
- No configured development provider or authorized credentials were available. The authenticated 503 responses, SQL materialization, allowed and denied resource cases, and full protected visual parity remain unverified. No database connection or schema change was attempted. The original frontend and Figma were left unchanged.

### Files and next step

Changed Controllers/LearningWorkspaceController.cs, Views/LearningWorkspace/*.cshtml, Views/TeacherWorkspace/Dashboard.cshtml and Views/TeacherWorkspace/Profile.cshtml. Added original styles in wwwroot/lesson-planner, wwwroot/teacher-studio, wwwroot/teacher-profile, wwwroot/exchange and wwwroot/shared/meetings.css if absent. Updated MIGRATION-AUDIT.md, audit-route-status.txt and audit-final-frontend.txt.

Next, connect a trusted planner entitlement lookup to the existing Identity Teacher account. Once a verified entitlement is available, migrate the original manual draft, edit and print-to-PDF flow under its account-specific browser storage key. Keep worksheet publishing gated on a separately verified owned-channel action. Run authenticated positive and negative tests against an already configured development catalog before claiming parity.
