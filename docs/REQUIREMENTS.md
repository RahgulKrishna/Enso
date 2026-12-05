# Habit Tracker — Requirements (v2)

Name: **Ensō** (was the working name Small Steps). Tagline: "Small steps, full circle."
Type: Blazor WebAssembly web app, mobile-first, installable on phones (PWA), hosted live on Vercel
Goal: Portfolio project — small, polished, professional, zero running cost
Updated: 2026-12-03 (v2: Blazor instead of Next.js, no AI, monochrome Apple-style design)

---

## 1. Product vision

A calm, professional habit tracker that feels like a top App Store app.
Open it, tap your habits, close it. Very little data on screen, and that is
the point. Thin line icons give each habit its identity; everything is black,
white and gray. Sign in with Google and your habits follow you to any device.

**Design principles**
- Monochrome; Lucide line icons (free, ISC license), no emoji
- Apple-like typography: SF Pro on Apple devices, Inter elsewhere, large bold titles
- Lists with hairline separators, not boxes; generous white space
- One main action per screen, within thumb reach
- Professional, never childish: no confetti, mascots, badges or bright colors

Reference for feel: minimal App Store trackers such as "Grid – Habit Tracker"
(inspiration for tone only; the design is our own).

---

## 2. Functional requirements

### 2.1 Account (must have)
- FR-1 Sign in with Google
- FR-2 Stay signed in until sign-out
- FR-3 Sign out
- FR-4 Delete account and all data
- FR-5 "Try without an account": data stays on the device and moves to the account on first sign-in

### 2.2 Habits (must have)
- FR-6 Create a habit: name, icon (picker of ~24 monochrome line icons: book, water drop, run, leaf, moon, heart, pill, pen, music, sun, sprout, phone …), optional short note ("20 min", "8 glasses")
- FR-7 Repeat: chosen weekdays (default every day)
- FR-8 Edit, archive, delete (delete asks to confirm)
- FR-9 Reorder by drag / long-press
- FR-10 Up to 20 active habits

### 2.3 Today (must have, home screen)
- FR-11 Large "Today" title, date, and a one-row week strip to switch days
- FR-12 Habit list: icon tile, name, one hint line (note or streak), round check button
- FR-13 Tap to complete; tap again to undo. Done = black circle with white check; icon tile turns black, name turns gray
- FR-14 "2 of 5 done" line; "All done today" when finished
- FR-15 Check in for past days in the current and previous week; future days are locked

### 2.4 Habit page (must have)
- FR-16 Current streak, best streak, 30-day %
- FR-17 Dot history for the last 10 weeks (filled = done, empty = missed, dashed = not scheduled)

### 2.5 Summary tab (must have, replaces AI)
- FR-18 Period switch: **7D · 30D · 3M · 1Y** (segmented control, default 30D)
- FR-19 Show the exact date range under the switch, e.g. "4 Nov – 3 Dec 2026"
- FR-20 Headline: completion % for the period + change vs. the previous period of the same length (▲ green / ▼ red, the only non-gray color in the app)
- FR-21 Stat row: check-ins done / scheduled, perfect days, best streak in the period
- FR-22 Three rule-based insights: Strongest habit, Needs care, Hardest weekday
- FR-23 Per-habit list: icon, name, thin bar, %, "27 of 30"; sorted best first
- FR-24 By weekday: 7 small columns with %, the lowest one in gray
- FR-25 By month: one row per calendar month (3M and 1Y only)
- FR-26 All-time card: total check-ins, days tracked, perfect days, start date

#### Calculation rules (implemented in `SummaryService`, fully unit-tested)
| Term | Rule |
|---|---|
| Period | Ends **today**, inclusive. 7D = last 7 days, 30D = last 30 days, 3M = same date 3 months ago + 1 day, 1Y = same date 1 year ago + 1 day. Clipped to the day the user started tracking. |
| Scheduled | For each habit, each day in the period that is one of its repeat weekdays, from the habit's creation date, while not archived |
| Today | Counted only if done (so the % doesn't drop during the day) |
| Completion % | done ÷ scheduled × 100, rounded to a whole number. 0 scheduled → show "–" |
| Previous period | Same length, directly before. Hidden if it has no scheduled days ("First year") |
| Perfect day | Every habit scheduled that day was done (days with nothing scheduled don't count) |
| Best streak | Longest run of consecutive scheduled days done, for any habit, inside the period. Unscheduled days don't break a streak |
| Current streak | Same rule, counting back from today (or yesterday if today isn't done yet) |
| Strongest / Needs care | Highest / lowest habit %. Needs at least 3 scheduled days. Ties: more scheduled days wins, then name |
| Hardest weekday | Weekday with the lowest %, needs at least 2 scheduled occurrences |
| By month | Each calendar month inside the period; partial first/last months use only their days in the period |
| Dates | All in the user's local time zone; weeks start on the user's setting |

### 2.6 Sync and backup (must have)
- FR-27 Data stored in the cloud under the user's Google account
- FR-28 Changes appear on other signed-in devices within seconds
- FR-29 Works offline; syncs when back online
- FR-30 Export data as CSV

### 2.7 Settings (must have)
- FR-31 Appearance: light / dark / system (dark = inverted monochrome)
- FR-32 Week starts Monday or Sunday
- FR-33 Archived habits, export, sign out, delete account

### 2.8 Later (v2+)
- FR-34 Daily reminder notifications
- FR-35 Native Android/iOS/Windows app with .NET MAUI Blazor Hybrid, reusing the same Razor components

---

## 3. Non-functional requirements

| ID | Area | Requirement |
|---|---|---|
| NFR-1 | Mobile | Fully usable at 360px width; tap targets ≥ 44px; safe-area aware (iPhone notch) |
| NFR-2 | Installable | PWA: add to home screen, full-screen, app icon, offline after first visit |
| NFR-3 | Load time | First visit < 4s on 4G (Blazor download); repeat visits < 1s from cache; branded loading screen |
| NFR-4 | Lighthouse | Accessibility, Best Practices, SEO ≥ 90; Performance ≥ 80 (Blazor WASM first load is heavier) |
| NFR-5 | Accessibility | WCAG 2.2 AA; screen-reader labels on icons and check buttons |
| NFR-6 | Security | Database rules: each user reads/writes only their own data |
| NFR-7 | Privacy | Privacy page; no ads or trackers; deleting the account removes all data |
| NFR-8 | Cost | $0/month |
| NFR-9 | Browsers | Latest Chrome, Safari (iOS 16.4+), Edge, Firefox |
| NFR-10 | Dates | "Today" uses the user's local date |
| NFR-11 | Consistency | Same icon look on every device (inline SVG icons, no emoji) |

---

## 4. Screens (6)

1. Welcome / sign in
2. Today (tab)
3. Habit page
4. New / edit habit (sheet)
5. Summary (tab)
6. Settings (tab)

See [wireframes.html](wireframes.html).

---

## 5. Data model (Firestore)

```
users/{uid}
  displayName, photoUrl, createdAt, settings { theme, weekStart }

users/{uid}/habits/{habitId}
  name, icon (Lucide name, e.g. "book-open"), note, days: [1..7], order, archived, createdAt

users/{uid}/checkins/{yyyy-MM-dd}
  { [habitId]: true }          // one document per day keeps reads low
```

---

## 6. Answers to open questions

**Can Blazor be hosted on Vercel?** Yes, but only Blazor **WebAssembly (standalone)**.
After `dotnet publish` it is just static files (HTML, JS, .wasm), which Vercel serves for free.
Blazor Server or "Interactive Server" mode needs a running .NET server, which Vercel does not provide.

**Does it work on mobile?** Yes, in any phone browser, and it can be installed to the
home screen as a PWA, where it opens full-screen like an app. That is not *native* (not in the App Store).
For native later, .NET MAUI Blazor Hybrid can reuse the same Razor components.
That is the real "write once, run anywhere" story, so we keep the UI in a shared Razor Class Library from day one.

**Google sign-in and sync with zero cost?** Yes, with Firebase Authentication + Firestore (free Spark plan),
called from Blazor through a small JavaScript interop file. Firebase has no official .NET SDK for the browser,
and the JS SDK gives us offline sync for free.

---

## 7. Out of scope (v1)
AI, social features, leaderboards, badges, charts, paid plans, App Store apps.

## 8. Definition of done
- Live `*.vercel.app` URL works on a phone and installs to the home screen
- Sign in with Google on phone, tick a habit, see it on laptop within seconds
- Works in airplane mode and syncs afterwards
- Tests pass in CI on every push
- README with screenshots, architecture, and live link
