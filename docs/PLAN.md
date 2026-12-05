# Habit Tracker — Build Plan (v2, Blazor)

Companion to [REQUIREMENTS.md](REQUIREMENTS.md). Wireframes: [wireframes.html](wireframes.html).

---

## 1. Architecture

```
 Phone / laptop browser (installable PWA)
 ┌───────────────────────────────────────────────┐
 │ Blazor WebAssembly app (.NET 10, C#)          │
 │  ├─ Razor components (shared UI library)      │
 │  ├─ C# services: HabitStore, Stats, Summary   │
 │  └─ firebase.js (JS interop) ─────────────────┼──► Firebase Auth (Google sign-in)
 │        offline cache in IndexedDB ────────────┼──► Firestore (data + real-time sync)
 └───────────────────────────────────────────────┘
        ▲ static files (index.html, _framework/*.wasm)
        │
   Vercel (free, static hosting + HTTPS)  ◄── GitHub Actions builds with dotnet publish
```

- No server of our own. Blazor runs entirely in the browser; Firebase is the backend.
- All business logic (streaks, %, weekly summary) is plain C#, so it is easy to unit test.
- JavaScript is limited to one small `firebase.js` file that C# calls through `IJSRuntime`.

---

## 2. Solution structure

```
SmallSteps/
├─ src/
│  ├─ SmallSteps.Web/              # Blazor WebAssembly standalone, PWA (host project)
│  │  ├─ wwwroot/
│  │  │  ├─ index.html, manifest.webmanifest, service-worker*.js
│  │  │  ├─ js/firebase.js         # Auth + Firestore wrapper (JS interop)
│  │  │  ├─ (icons are inline SVG components, Lucide, ISC license)
│  │  │  └─ css/app.css            # design tokens (monochrome, type scale)
│  │  └─ Program.cs
│  ├─ SmallSteps.UI/               # Razor Class Library: all pages + components
│  │  ├─ Pages/   Welcome, Today, Habit, EditHabit, Summary, Settings
│  │  └─ Components/ HabitRow, WeekStrip, CheckButton, DotHistory, TabBar, IconPicker, Icon, PeriodSwitch
│  └─ SmallSteps.Core/             # Plain C#: models, StatsService, SummaryService, date helpers
├─ tests/
│  ├─ SmallSteps.Core.Tests/       # xUnit: streaks, %, summary rules, dates
│  ├─ SmallSteps.UI.Tests/         # bUnit: component behavior
│  └─ SmallSteps.E2E/              # Playwright for .NET, phone viewport
├─ firebase/firestore.rules
├─ vercel.json                     # SPA fallback + caching headers
├─ .github/workflows/ci-deploy.yml
└─ README.md
```

The `UI` and `Core` projects can later be reused, unchanged, by a .NET MAUI Blazor Hybrid app for native mobile.

---

## 3. Milestones

### M0 — Setup (½ day)
- [x] Blazor WebAssembly (PWA) + Razor Class Library + class library + xUnit and bUnit test projects, one `.slnx`
- [x] Design tokens in `app.css` (colors, Inter font, type scale, spacing)
- [x] Local Git repo (on `main`) · [ ] push to GitHub (needs your account)
- [x] CI + deploy workflow and `vercel.json` · [ ] first live deploy (needs Vercel secrets)
- [x] Extra: Today screen working with sample data, Welcome screen, tab bar, Core period + completion rules with tests

### M1 — Auth (1 day)
- [ ] Firebase project; enable Google sign-in and Firestore
- [ ] `firebase.js` interop: signIn, signOut, onAuthChanged
- [ ] `AuthService` in C# + `AuthenticationStateProvider`; protected pages
- [ ] Welcome screen; create user document on first sign-in
- [ ] Firestore security rules + emulator tests

### M2 — Habits and Today (2 days)
- [ ] Habit model + `HabitStore` (create, edit, archive, delete, reorder) with real-time listener
- [ ] Today screen: week strip, habit rows, check button, "x of y done"
- [ ] New/edit habit sheet with icon picker and weekday selector
- [ ] Offline persistence; test in airplane mode

### M3 — Progress and summary (1½ days)
- [ ] `StatsService`: current/best streak, 30-day %, respects scheduled days
- [ ] Habit page with dot history
- [ ] `SummaryService`: 7D / 30D / 3M / 1Y periods, %, change vs. previous period, perfect days, streaks, insights, by weekday, by month, all-time (rules in REQUIREMENTS §2.5)
- [ ] Summary tab with period switch

### M4 — Polish (1½ days)
- [ ] Settings: appearance, week start, archived, export CSV, sign out, delete account
- [ ] Dark mode (inverted monochrome), safe areas, branded loading screen
- [ ] Guest mode + migrate to account on sign-in
- [ ] Trimming + Brotli; accessibility pass

### M5 — Test and deploy (1 day)
- [ ] xUnit + bUnit + Playwright suites green in CI
- [ ] Production deploy; add Vercel domain to Firebase authorized domains
- [ ] Privacy page, README with screenshots and architecture diagram

**Total: about 8 working days.**

---

## 4. Deploying Blazor to Vercel

Vercel's build machines do not include the .NET SDK, so GitHub Actions builds the app and hands Vercel the finished files:

1. On push to `main`: `dotnet test`, then `dotnet publish src/SmallSteps.Web -c Release -o out`
2. Copy `out/wwwroot` into `.vercel/output/static`
3. `vercel deploy --prebuilt --prod` with a `VERCEL_TOKEN` secret
4. `vercel.json` rewrites every unknown path to `/index.html` so deep links like `/habit/123` work

Backup option if Vercel causes trouble: **Azure Static Web Apps** (free tier, made for Blazor) or **Cloudflare Pages**.

---

## 5. Test plan

| Level | Tool | What |
|---|---|---|
| Unit | xUnit | Streaks across gaps, unscheduled days, today not done yet, month/year edges, week start Mon/Sun, summary rules |
| Component | bUnit | Check button toggles, "x of y done" updates, picker selection, delete confirm |
| Rules | Firebase emulator | User A can't read/write user B; signed-out access denied |
| E2E | Playwright (.NET) | Add habit → tick → reload → still ticked, at 390×844 and 1280×800 |
| Manual | Real phones | Install to home screen on Android and iPhone; two-device sync; airplane mode |

---

## 6. Accounts you create (all free)
1. **GitHub**: code and CI
2. **Firebase**: project on the Spark plan; Authentication → Google; Firestore
3. **Vercel**: sign in with GitHub; create a token for the deploy action

(No AI key needed any more.)

---

## 7. Decisions locked

| Topic | Decision |
|---|---|
| Framework | Blazor WebAssembly standalone, .NET 10 (installed: SDK 10.0.102) |
| Mobile | PWA now; .NET MAUI Blazor Hybrid later, reusing `UI` + `Core` |
| UI | Custom CSS, no component library; monochrome, Inter / SF Pro, Lucide line icons |
| Auth + data | Firebase Auth (Google) + Firestore via JS interop |
| Summary | Rule-based C#, no AI |
| Hosting | Vercel (static, prebuilt from GitHub Actions) |
| Tests | xUnit, bUnit, Playwright for .NET |
