# ORBIT e-mail through Gmail

E-mail is **off** until you do this. Nothing is sent before then, and in-app notifications work either way.

## 1. Prepare the Gmail account
1. Create or choose a Gmail account used only for ORBIT. Do not use your personal account.
2. Open https://myaccount.google.com/security and turn on **2-Step Verification**.
3. Open https://myaccount.google.com/apppasswords, enter the name `ORBIT`, and choose **Create**.
4. Copy the 16-letter app password. Google shows it once.

If the app password page is missing, the account may be a work or school account, use security keys only, or have Advanced Protection.
Changing the Google password cancels app passwords; create a new one and repeat step 2 below.

## 2. Store it on this computer
Run this yourself and enter the address and the app password when asked. The password is hidden while typing.

```powershell
& "C:\Projects\ORBIT-tools\orbit-dev\Set-GmailSmtp.ps1"
```

It is encrypted for your Windows account, outside Git. Never send the app password in chat or put it in `appsettings`.

## 3. Restart ORBIT
Make sure no AI lesson is generating. Stop the running copy, then start it:

```powershell
Get-Process Orbit.Web | Stop-Process
```

```powershell
& "C:\Projects\ORBIT-tools\orbit-dev\Start-OrbitDev.ps1"
```

Expect the line `E-mail delivery: Gmail is configured.` Starting from Visual Studio does not load these settings.

To turn e-mail off again, run the setup script with `-Remove`, open a **new** PowerShell window and restart ORBIT from it.

## Settings (for another server later)

| Setting under `Orbit:SecurityMail` | Gmail value |
|---|---|
| `EnableSmtp` | `true` |
| `SmtpHost`, `SmtpPort` | `smtp.gmail.com`, `587` (encrypted with STARTTLS) |
| `SmtpUser`, `From` | The Gmail address |
| `SmtpPassword` | The app password, as an environment variable only |
| `Origin` | `https://localhost:5153`, used for links in messages |

## What is sent

| Event | Recipient |
|---|---|
| School application submitted or resubmitted | Applicant |
| Missing information requested | Applicant |
| Application approved or rejected | Applicant |
| School invites an existing teacher or student | That person |
| School creates a teacher or student account (one by one or from Excel) | That person |
| Password reset requested | Account owner |

Messages are in Arabic and English. Review notes, rejection reasons and temporary passwords are never e-mailed.

## When delivery fails
The data is saved first, so a mail problem never undoes an application, a decision or an account.
- Connection problems and temporary refusals are tried again after 1, 5 and 15 minutes.
- A final refusal (wrong password, unknown address, daily limit) is not repeated.
- Results are in `C:\Projects\ORBIT-tools\orbit-dev\logs`, without addresses or content. Search for `Mail`.
- Waiting messages are kept in memory only. Restarting ORBIT loses them; the in-app notification remains.

## Limits
- Links open only on this computer, because ORBIT runs on `localhost`.
- Demo accounts ending in `.test` or `example.com` are skipped on purpose.
- Gmail limits how many messages an account may send per day (commonly reported as 500). A large Excel import could reach it.
