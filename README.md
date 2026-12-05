# Ensō

*Small steps, full circle.* A calm, monochrome habit tracker. **Live: https://enso-gray.vercel.app** Ensō (円相) is the Zen circle painted in one brush stroke.
The code still uses the working name `SmallSteps` for projects and namespaces.

A calm, monochrome habit tracker. One tap a day.
Built with **Blazor WebAssembly (.NET 10)**, installable on any phone as a PWA, hosted free on **Vercel**.

> Status: **Working app, saved on the device.** Add/edit/archive/delete habits with quick-start ideas and 55 icons,
> count goals (e.g. 8 glasses, one tap each; partial days count toward completion %), tap sounds and vibration,
> a greeting with your name, drag to reorder, a habit page with its own summary (swipe up),
> Summary (7D/30D/3M/1Y) with completion ring, trend line and share pie, Settings (name, sounds, theme, week start,
> export CSV, JSON backup and restore, sample data, erase), and Google sign-in with cloud sync (Firebase).
> See [docs/PLAN.md](docs/PLAN.md) for milestones and [docs/REQUIREMENTS.md](docs/REQUIREMENTS.md) for the spec.

## Features (planned for v1)
- Sign in with Google; habits sync across devices and work offline
- Today screen: tap to check in, week strip, streaks
- Summary: 7D / 30D / 3M / 1Y completion, perfect days, best streak, by weekday, by month
- Light and dark mode, installable to the home screen

## Tech
| Layer | Choice |
|---|---|
| UI | Blazor WebAssembly standalone, Razor Class Library, custom CSS |
| Logic | Plain C# (`SmallSteps.Core`), unit tested |
| Auth and data | Firebase Authentication + Firestore via JS interop (M1) |
| Icons | [Lucide](https://lucide.dev) line icons, inline SVG (ISC license) |
| Tests | xUnit, bUnit |
| CI/CD | GitHub Actions (tests) · Vercel (build and hosting) |

## Project layout
```
src/
  SmallSteps.Web    Blazor WebAssembly host (PWA, index.html, design tokens in css/app.css)
  SmallSteps.UI     Pages and components (reusable later in a .NET MAUI Blazor Hybrid app)
  SmallSteps.Core   Models and rules: periods, completion %, streaks
tests/
  SmallSteps.Core.Tests   xUnit
  SmallSteps.UI.Tests     bUnit
docs/               Requirements, plan, wireframes
```

## Run locally
Requires the .NET 10 SDK.

```powershell
dotnet run --project src/SmallSteps.Web
```

Open http://localhost:5044.

```powershell
dotnet test
```

### Open it on your phone (same Wi-Fi)
```powershell
dotnet run --project src/SmallSteps.Web --launch-profile lan
```
Then on the phone open `http://<your-PC-IP>:5044` (find the IP with `ipconfig`).
Windows Firewall must allow ".NET Host" on your network. On a home network, set the Wi-Fi to **Private**
(Settings → Network & internet → Wi-Fi → your network → Private) and allow access when Windows asks.
For a link that works anywhere, deploy to Vercel (below).

**Long folder paths on Windows:** if the build fails with "Could not copy the file … webcil … because it was not found",
the project folder path is too long (Windows' 260-character limit). Move the repo to a short path such as `C:\dev\SmallSteps`,
or set `SMALLSTEPS_ARTIFACTS` to a short folder before building:

```powershell
$env:SMALLSTEPS_ARTIFACTS = "C:\b\ss"
```

## Sign-in and sync (Firebase)
- **Auth:** Google sign-in through Firebase Authentication (popup, or a full-page redirect where popups are blocked).
- **Data:** one Firestore document per user, `users/{uid}/state/main` = `{ json, updatedAt, savedAt }`.
  The rules in [docs/firestore.rules](docs/firestore.rules) let each user read and write only their own document.
- **Offline first:** the app always saves to the browser first. Firestore keeps a local cache and queues writes while offline.
- **Conflicts:** first sign-in on a device merges the device and account data (union of habits, highest count per day).
  After that the newer copy wins (`updatedAt`); other devices' saves arrive live.
- **Sign-out** removes the data from that device only. It stays in the account.
- **Backup:** Settings → Download backup gives a JSON file; Restore from backup loads it.
- The Firebase web config in `src/SmallSteps.Web/Program.cs` is not a secret; the rules enforce access.
- Sign-in works only on domains listed in Firebase → Authentication → Settings → **Authorized domains**
  (`localhost` is there by default; add your PC's LAN IP for phone testing and your Vercel domain after deploying).

## Reminders (push notifications)
- Each habit can have a reminder time (Edit → Reminder). Settings → **Habit reminders** turns them on for a device.
- The device asks for notification permission, gets a push token from **Firebase Cloud Messaging**, and saves
  `{ token, timeZone }` to `users/{uid}/devices/{id}`.
- `.github/workflows/reminders.yml` runs every 15 minutes. `scripts/reminders/send-reminders.mjs` reads each user's
  habits and sends a reminder when the time has passed (up to 90 minutes late), the habit is due today and isn't done yet.
  It remembers what it sent in `users/{uid}/meta/reminders`, so nothing is sent twice. The rules are in `plan.mjs` (tested).
- The app's service worker (`sw-push.js`) shows the notification; tapping it opens the app.
- iPhone: web push works only after **Add to Home Screen** (iOS 16.4+).
- GitHub may run scheduled jobs a few minutes late, and pauses them after 60 days without commits.

One-time setup:
1. Firebase → Project settings → **Cloud Messaging** → Web Push certificates → **Generate key pair**.
   Put the public key in `Program.cs` (`VapidKey`).
2. Firebase → Project settings → **Service accounts** → **Generate new private key**. In GitHub → Settings →
   Secrets and variables → Actions, add it as `FIREBASE_SERVICE_ACCOUNT` (paste the whole JSON). Never commit this file.

## New versions
A new version downloads in the background. When it's ready the app shows "A new version of Ensō is ready · Refresh".

## Deploy (Vercel)
Vercel builds and hosts the app straight from GitHub. Its build machines have no .NET SDK, so
`scripts/vercel-build.sh` installs .NET 10 for the build and runs `dotnet publish`; Vercel serves `out/wwwroot`.
`vercel.json` (repo root) holds the build settings, the single-page-app fallback and the caching headers.

One-time setup:
1. Sign in at vercel.com with GitHub.
2. **Add New → Project →** import this repository. The settings come from `vercel.json`, so just press **Deploy**.
3. Add the Vercel domain (this project: `enso-gray.vercel.app`) in Firebase → Authentication → Settings → **Authorized domains**.

After that every push to `main` goes live, and every pull request gets its own preview link.
GitHub Actions (`.github/workflows/ci.yml`) runs the tests on every push and pull request.
