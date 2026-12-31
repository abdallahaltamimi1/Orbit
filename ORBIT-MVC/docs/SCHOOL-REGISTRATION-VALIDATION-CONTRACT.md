# School registration: validation contract for Codex

Server rules are live and final. The browser may repeat them for faster feedback, but it never replaces them.
Source: `Data/SchoolApplicationService.cs` (`SchoolApplicationRules`). Messages: `RegistrationResource.resx` (Arabic) and `.en.resx` (English).

| Form | Address |
|---|---|
| Registration | POST `/school-registration/school-registration.html` (multipart, antiforgery token) |
| Resubmission | POST `/school-application` (same fields, without the account fields and logo) |

Success is a redirect. A refused form returns **200 with the same page**, the typed values and one message per field in `ModelState`.

## Fields

All text is trimmed. Arabic digits are accepted and stored as Western digits.

| Field | Required | Rule | Message key |
|---|---|---|---|
| `Name` | Yes | 2 letters or more, up to 160 characters | `SchoolApplication.TextInvalid`, `SchoolApplication.TooLong` |
| `SchoolType` | Yes | `Private`, `Public` or `International` | `Registration.SchoolTypeInvalid` |
| `Governorate` | Yes | One of the 12 codes in `SchoolApplicationRules.Governorates` | `SchoolApplication.GovernorateInvalid` |
| `EducationDirectorate` | Yes | 2 letters or more, up to 120 | as `Name` |
| `Address` | Yes | 2 letters or more, up to 300 | as `Name` |
| `Phone` | Yes | Jordanian number, see below | `SchoolApplication.PhoneInvalid` |
| `ApplicantName` | Yes | Letters, spaces, `.` `'` `-`; no digits; up to 160 | `SchoolApplication.PersonNameInvalid` |
| `ApplicantJobTitle` | Yes | 2 letters or more, up to 120 | as `Name` |
| `LicenseNumber` | Private, International | Up to 40: digits, optionally letters, with single `/` or `-` between parts; at least one digit; no leading sign | `SchoolApplication.LicenseNumberInvalid` |
| `NationalNumber` | Private, International | Digits only, 6 to 15, not all zeros | `SchoolApplication.NationalNumberInvalid` |
| `Evidence` | Yes (on resubmission only if none is stored, or the school type changed between government and licensed) | File, see below | `SchoolApplication.EvidenceRequired` |
| `AuthorizationLetter` | No | File, see below | file keys |
| `Logo` | No | PNG, JPEG or WebP, up to 5 MB | `Registration.LogoInvalid` |
| `email` (`OfficialEmail` on resubmission) | Yes | One address with a full domain, up to 256 | `Registration.EmailInvalid`, `Registration.EmailExists` |
| `password` | Yes | 10 to 256, with an uppercase letter, a lowercase letter, a digit and a symbol | `Registration.PasswordInvalid`, `Registration.PasswordRules` |
| `confirmPassword` | Yes | Same as `password` | `Registration.PasswordMismatch` |

An empty required field uses `Registration.FieldRequired`. `TooLong` takes the limit as `{0}`.
This form has no quantity field, so no minimum and maximum apply. A minus sign is refused in the phone, license and national number.

**Phone.** Accepted: `0791234567`, `079 123 4567`, `+962791234567`, `00962791234567`, `962791234567`, `065001234`, `+962 6 500 1234`.
Mobile: 077, 078, 079 and 0722. Landline: 02, 03, 05, 06 and seven digits. Stored as `+962…`. Letters, foreign numbers and wrong lengths are refused.

**Documents.** PDF, PNG, JPEG or WebP, up to 5 MB each. The server checks the extension, the declared type and the file content.
Keys: `SchoolApplication.DocumentInvalid` (type or damaged), `SchoolApplication.DocumentTooLarge`.
A whole request over 32 MB (24 MB on resubmission) is refused before the page can answer, so check sizes in the browser.

**Duplicates.** `SchoolApplication.Duplicate` is a form-level message (key `""`). It covers the same name with the same governorate and directorate, the same license number, or the same national number, among applications that are not rejected.

## Requested frontend work
1. Show each message beside its field, link it with `aria-describedby`, set `aria-invalid`, and move focus to the first error.
2. Open the wizard step that contains the first error. The view already chooses a step; keep that.
3. Repeat the phone, name, number, email and password rules while typing or on leaving a field, with the keys above.
4. Use `inputmode="numeric"` for `NationalNumber` and `inputmode="tel"` for `Phone`. Do not use `type="number"`.
5. Show the password rules before submission.
6. Browsers never refill file and password fields after a refused form. Say clearly that files must be chosen again, and check everything possible before sending.
7. Keep field names, `data-for-type`, `data-step` and `data-review`.
