# ORBIT routing

How every address in ORBIT is built, how old addresses keep working, and what to do when adding a page.

## Convention

ORBIT uses **attribute routing** only (`app.MapControllers()`): each action states its own address. There is no
`{controller}/{action}` conventional route, and adding one would open a second address for every action.

| Kind of page | Shape | Example |
|---|---|---|
| Public page | `/{page}` | `/about`, `/pricing`, `/lessons` |
| Account and sign-in | `/account/{action}` | `/account/login`, `/account/register` |
| Page for one role only | `/{role}/{page}` | `/student/dashboard`, `/teacher/timetable`, `/admin/users` |
| Feature shared by roles | `/{resource}` | `/channel-workspace`, `/notifications`, `/jobs` |
| Inside one school | `/schools/{schoolId}/{resource}` | `/schools/{id}/academic-years` |
| Data and AI endpoints | `/api/...`, `/ai/...` | unchanged |

Addresses are lowercase words joined with `-`, with **no file extension**. Matching ignores letter case, so
`/Account/Register` also opens the registration page. ORBIT always writes the lowercase form.

## Adding a page

1. If the page is linked from C# or appears in navigation, add a constant to `Orbit.Web/Routing/AppRoutes.cs`.
2. Put it on the action: `[HttpGet(AppRoutes.MyPage)]`, with its `[Authorize]` rule. The address never protects a page; the attribute does.
3. In Razor, link with tag helpers: `asp-controller`, `asp-action`, `asp-area`, `asp-route-id`, `asp-fragment`.
   Add `asp-area=""` on a link to a controller outside an area, otherwise a view drawn inside an area looks for it in that area.
4. In C#, use `AppRoutes`, `RedirectToAction` or `Url.Action`. Never type the address a second time.
5. In JavaScript, prefer an address the server writes into the page (`data-*` attribute). If a script must name a page, use the current address.
6. Load scripts as `<script src="/folder/name.js" asp-append-version="true">`, so a change reaches browsers that cached the old copy.
7. Never create a new `.html` address.

Pages in `_OrbitLayout` set `<base href>` to the folder of their assets. `wwwroot/shared/page-anchors.js` keeps
`#section` links on the current page; without it the browser would read them against the base folder.

## Old addresses

`Orbit.Web/Routing/LegacyRoutes.cs` is the only place that knows them. It runs before routing, so sign-in, role
checks and ownership checks apply to the **new** address exactly as they would without it.

* **GET and HEAD** answer `302` to the new address, keeping the query string and the application's base path.
  The redirect is temporary on purpose, so a mistake is not stored by browsers. It can become `301` once the new addresses have been in use.
* **POST** is never redirected, because that could drop the body or change the method. The six old form addresses
  below are handled as the new address inside the same request, with the same anti-forgery check.
* `/channel?id={id}` goes to `/channel-workspace/{id}`.
* Sign-out is never used as a return address after sign-in.
* To retire an old address, remove its line. To add one, add a line: do not add a second route attribute.

### Page addresses

| New address | Old addresses that lead to it |
|---|---|
| `/` | `/index.html`, `/home`, `/hompage/hompage.html` |
| `/about` | `/about/about.html` |
| `/contact` | `/contact/contact.html` |
| `/pricing` | `/pricing/pricing.html` |
| `/lessons` | `/lessons/lessons.html`, `/class-details/class-details.html` |
| `/lesson` | `/lesson/lesson.html` |
| `/lab` | `/lab/lab.html` |
| `/lab/forces` | `/lab/forces.html` |
| `/lab/simulations` | `/lab/simulations.html` |
| `/car-lab` | `/car-lab/car-lab.html` |
| `/presentation-guide` | `/shared/presentation-guide.html` |
| `/design-system` | `/palette-preview/index.html` |
| `/exchange` | `/exchange/exchange.html` |
| `/channel-workspace` | `/channels`, `/channels/channels.html`, `/channel`, `/channel/channel.html` |
| `/jobs` | `/jobs/jobs.html` |
| `/account/login` | `/login`, `/login/login.html` |
| `/account/school-login` | `/school-login/school-login.html` |
| `/account/register` | `/register`, `/registration/registration.html` |
| `/account/school-register` | `/school-registration/school-registration.html` |
| `/account/register/complete` | `/registration/complete` |
| `/account/access-denied` | `/access-denied` |
| `/account/profile` | `/account`, `/account-profile/account-profile.html`, `/student-profile/student-profile.html` |
| `/account/settings` | `/settings/settings.html` |
| `/notifications` | `/notifications/notifications.html` |
| `/meetings/details` | `/meetings/meeting.html` |
| `/lesson-planner` | `/lesson-planner/lesson-planner.html` |
| `/applications` | `/applications/applications.html` |
| `/student/dashboard` | `/student-dashboard/student-dashboard.html` |
| `/student/timetable` | `/student-dashboard/timetable` |
| `/student/achievements` | `/achievements/achievements.html` |
| `/student/practice` | `/practice/practice.html` |
| `/student/quiz` | `/quiz/quiz.html` |
| `/student/quiz-result` | `/result/result.html` |
| `/student/school-tour` | `/school-tour/school-tour.html` |
| `/teacher/dashboard` | `/teacher-index.html`, `/teacher-dashboard/teacher-dashboard.html` |
| `/teacher/timetable` | `/teacher-dashboard/timetable` |
| `/teacher/studio` | `/teacher-studio/teacher-studio.html` |
| `/teachers/profile` | `/teacher-profile/teacher-profile.html` |
| `/teachers/profile/cv` | `/teacher-profile/cv` |
| `/teachers/teaching-profile` | `/teacher-profile/teaching-profile.html` |
| `/school/dashboard` | `/school-dashboard/school-dashboard.html` |
| `/school/management` | `/school-management/school-management.html` |
| `/school/teachers` | `/teacher-directory/teacher-directory.html` |
| `/admin/dashboard` | `/admin` |
| `/admin/school-reviews` | `/admin/admin.html` |
| `/channel-workspace/{id}` | `/channel?id={id}`, `/channel/channel.html?id={id}` |

### Old form addresses that still accept a POST

| Old | Handled as |
|---|---|
| `/login` | `/account/login` |
| `/school-login/school-login.html` | `/account/school-login` |
| `/register` | `/account/register` |
| `/registration/registration.html` | `/account/register` |
| `/school-registration/school-registration.html` | `/account/school-register` |
| `/logout` | `/account/logout` |

## Addresses deliberately left unchanged

* PayPal return, cancel and webhook addresses under `/commercial/`: registered with the provider.
* Links sent by e-mail: `/account/reset-password`, `/account/set-password`, `/account/confirm-email-change`.
* `/api/...` and `/ai/...` endpoints, and static files (styles, scripts, images, models).
* `/culture`, downloads and media addresses.
* `/student/quiz` and `/student/quiz-result` answer "not found" while the older fixed quiz is switched off.
