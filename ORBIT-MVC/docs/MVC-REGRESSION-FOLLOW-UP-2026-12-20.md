# Outstanding MVC regressions from the December 20, 2026 recruitment review

The wider verification run used synthetic data in the isolated FinalVerification catalog. This record separates unresolved issues from the recruitment acceptance checks. The diagnostic runs below used temporary copies of the test scripts. They did not change application behavior or the checked-in MVC runners.

## Investigate application behavior

- **Enrollment concurrency** — In school-review-phase4.cjs, two simultaneous placement changes returned 302 and 500. The losing request should return 409. A repeat passed unchanged. Capture the server exception on another isolated run before deciding whether a fix is needed.
- **Subscription expiration** — A diagnostic run of final-isolated-smoke.cjs reached the school subscription assertion at line 674 and failed to find the literal English label “Free School” in the default Arabic session. Check the effective plan independently of translation, then check both localized labels. Expiration and subsequent smoke steps remain unverified. No entitlement changes were made.

## Fixture and test compatibility

| Area | Evidence | Next check |
| --- | --- | --- |
| Monitoring and promotions | academic-monitoring-phase14.cjs expects 33.33% while Arabic rendered 33٫33% for 4 of 12. Both workflows passed in a diagnostic run that recognized the Arabic decimal separator. | Match the localized number and keep the exact count assertion. The alternate Windows NLS experiment returned 500 and was abandoned. |
| Account profile | accounts-phase17.cjs posts a random subject ID and expects 302. The existing active-subject validator returned 400. A diagnostic run checked that rejection and then successfully saved a real active subject. | Keep both negative and positive coverage. Prevent other test schools adopting a temporary subject during parallel setup. Foreign keys protected linked fixture data during cleanup. |
| Meeting and settings audit | phase18-audit.cjs expects an unavailable service response for an unknown meeting. An initialized catalog returned 404. After this expectation was adjusted in a diagnostic run, the legacy Arabic appearance selector timed out. | Separate missing records from missing service checks. Locate the current settings control by its accessible name and role. |
| School channels and assignments | The channel link selector at school-review-phase4.cjs line 1082 matched a menu item, heading and action. Both workflows passed with a visible link selected in a diagnostic run. | Scope the locator to the intended action and confirm the destination. |
| Broad smoke fixture | The December 15 exam occurred before the December 20 enrollment. The roster excluded that student. After adjusting dates the teacher channel route redirected to the current teacher channels page. | Derive dates from enrollment and test the redirect separately. With the current destination the diagnostic run passed vacancy creation, publication, application and notification privacy. |
| Fixture bootstrap and cleanup | On a fresh catalog the bootstrap created Admin only. The three other role rows were supplied for the previous test setup. Admin insights also left 32 test schools after its cleanup failed. Those exact rows were subsequently cleaned up. | Verify all required roles and scope cleanup to the current run. Preserve data with dependent records. |

## Accessibility evidence

The wider diagnostic scan completed 741 authenticated visits in Arabic and English. The initial Arabic pass recorded the same undersized teacher channel link at two URLs. All navigation, focus and overflow checks passed. The dashboard target height was corrected and both routes passed focused Edge and axe rechecks with a populated channel, in both languages at desktop and mobile widths. The aggregate scan was not repeated in full after that change.

The original wider suite remains non-passing. These observations do not authorize database resets, changes to grading, subscription or account policies, or changes to the verification engine.
