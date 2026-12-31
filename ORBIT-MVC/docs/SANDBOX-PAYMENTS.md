# Sandbox payments (PayPal and JoPACC)

`Orbit:Commercial:PaymentProvider` takes one provider or a comma-separated list, for example `PayPalSandbox,JopaccSandbox`.
Teacher Pro, School Premium and every other order use the same checkout page. It offers PayPal and shows JoPACC as coming soon: a
JoPACC request is refused by the server, and only payments that were already pending can still be settled. Both sandboxes are refused outside Development and the
isolated AreaMigrationTest environment. Production stays off until a real provider is approved.

| Setting | Needed for |
|---|---|
| `Orbit:Commercial:PayPal:ClientId`, `Orbit:Commercial:PayPal:Secret` | PayPal Sandbox app. Environment or secret store only, never a committed file. |
| `Orbit:Commercial:PayPal:CredentialFile` | Development only, instead of the two above: the encrypted file of `Set-PayPalSandbox.ps1`, outside Git. Only the Windows account that stored it can read it. |
| `Orbit:Commercial:PayPal:PublicBaseUrl` | The https address PayPal returns the buyer to |
| `Orbit:Commercial:Jopacc:BaseUrl`, `Orbit:Commercial:Jopacc:InitiationPath` | JoPACC sandbox |

`Properties/launchSettings.json` selects PayPal Sandbox with that file, so Visual Studio and the start script offer the same payment
method. If the file is missing or unreadable, or nothing is configured, online payment is **unavailable**. The simulated provider,
with its made-up results, starts only with the explicit value `Simulated` in Development, or in AreaMigrationTest.

**PayPal** (Orders v2): Pay opens a PayPal order, the buyer approves on PayPal's page, ORBIT's server captures it, reads the
order again from PayPal and activates the plan only if the capture is completed and its amount, currency and ORBIT order id all
match. A payment can be continued, cancelled or retried, and is never activated by hand. No webhook is used, because PayPal
cannot reach a local address: a payment is settled when the buyer returns or presses Continue.

**JoPACC**: a request accepted by JoPACC is not proof of payment, so the plan is activated only after an administrator verifies
the settlement in Admin > Commercial > Payments. Unverified requests expire after 15 minutes. It needs the USD to JOD rate.

An order is only ever created by a POST. Opening an old upgrade address leads to the plan page.
