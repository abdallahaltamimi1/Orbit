# Shared workspace improvements, batch 4 (2026-12-24)

Uncommitted, waiting for the owner's manual test. No migration, no hosted AI request, no payment.

## Settings (`/settings/settings.html`)
- One page for Platform Administrator, School Manager, Teacher and Student: appearance and language, personal profile, account and security, notifications.
- Appearance stays a browser preference (`settings-page.js`), language stays the server culture (`/culture`). Profile, password and e-mail open the existing pages. The notification types are saved by the existing endpoint.
- Administrators could not open this page before. `/admin/settings` (workspace name, rows per page) is something else and is linked from here.
- No settings design was attached to the request. The page follows the written requirements and the style of the notifications design.

## Checkout
- Cause of the missing PayPal: Teacher and School always shared one checkout, but PayPal was configured only by the start script. Started from Visual Studio, ORBIT had no provider and Development silently used the simulated one, for both roles.
- `launchSettings.json` now selects PayPal Sandbox and points to the encrypted credential file outside Git. Nothing configured, or no readable file, means no online payment. Details: `SANDBOX-PAYMENTS.md`.
- JoPACC is shown as coming soon and refused by the server. Activation still needs PayPal's confirmed capture; that service is unchanged.
- Checkout, result, invoice and downloaded invoice say that the payment is a test.

## Notifications
- One bell (`_NotificationMenu`) and one row list (`_NotificationRows`) for all roles and both page frames; `NotificationText` gives icon, title, text in both languages and age.
- `NotificationReader.Owned` still decides which rows belong to the signed-in account. Marking all as read from the bell returns the new count from the server.
- Titles come from the stored event key, so older rows have them too. A sentence with a reviewer's own words stays in its original language.

## Checks
`AiIntegrationChecks --school-pages` (`ReportFigureChecks.SharedPages.cs`) and `PaymentProviderPolicyChecks`. Never opened in a browser: the look, both themes and phone widths need the owner's eyes, and so does one PayPal Sandbox payment for School Premium.
