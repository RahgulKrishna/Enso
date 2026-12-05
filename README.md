# Ensō

*Small steps, full circle.* A calm, monochrome habit tracker. Ensō (円相) is the Zen circle painted in one brush stroke.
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
| CI/CD | GitHub Actions → Vercel |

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

## Deploy (Vercel)
The workflow in `.github/workflows/ci-deploy.yml` tests every push and pull request, then on `main` publishes
the app and deploys `out/wwwroot` to Vercel. Vercel's build machines have no .NET SDK, so GitHub Actions does the build.

One-time setup:
1. Create a Vercel project (Framework preset: **Other**, no build command).
2. Create a token at vercel.com/account/tokens.
3. In the GitHub repo → Settings → Secrets and variables → Actions, add `VERCEL_TOKEN`, `VERCEL_ORG_ID`, `VERCEL_PROJECT_ID`
   (the IDs are in the Vercel project's settings, or in `.vercel/project.json` after running `vercel link`).

Until the secrets exist, CI still runs and the deploy step is skipped with a notice.
`src/SmallSteps.Web/wwwroot/vercel.json` adds the single-page-app fallback and caching headers.
