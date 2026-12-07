// Sends due habit reminders. Run by .github/workflows/reminders.yml every 15 minutes.
//
// Reads, with a Firebase service account (secret FIREBASE_SERVICE_ACCOUNT):
//   users/{uid}/devices/{id}  = { token, timeZone }      saved by the app when reminders are turned on
//   users/{uid}/state/main    = { json }                 the user's habits and today's taps
//   users/{uid}/meta/reminders = { sent: { habitId: date or date@time } }  written here, so nothing is sent twice
// and sends one push notification per due habit to each of the user's devices.

import { initializeApp, cert } from 'firebase-admin/app';
import { getFirestore, FieldValue } from 'firebase-admin/firestore';
import { getMessaging } from 'firebase-admin/messaging';
import { dueReminders, localTime, message } from './plan.mjs';

const account = process.env.FIREBASE_SERVICE_ACCOUNT;
if (!account) {
    console.log('::notice::FIREBASE_SERVICE_ACCOUNT is not set, so no reminders were sent.');
    process.exit(0);
}

initializeApp({ credential: cert(JSON.parse(account)) });
const db = getFirestore();
const messaging = getMessaging();
const now = new Date();
const dryRun = process.env.DRY_RUN === 'true';

// group devices by user
const users = new Map();
for (const doc of (await db.collectionGroup('devices').get()).docs) {
    const uid = doc.ref.parent.parent?.id;
    const { token, timeZone } = doc.data();
    if (!uid || !token) continue;
    if (!users.has(uid)) users.set(uid, []);
    users.get(uid).push({ ref: doc.ref, token, timeZone: timeZone || 'UTC', updated: doc.updateTime?.toMillis() ?? 0 });
}

let sentCount = 0, failedCount = 0;
const errors = new Map();   // error code -> how many
for (const [uid, devices] of users) {
    try {
        const state = await db.doc(`users/${uid}/state/main`).get();
        if (!state.exists) continue;
        const data = JSON.parse(state.get('json') || '{}');

        // the most recently used device decides "today" for this user
        const timeZone = devices.reduce((a, b) => (b.updated > a.updated ? b : a)).timeZone;
        const local = localTime(now, timeZone);
        const metaRef = db.doc(`users/${uid}/meta/reminders`);
        const sent = process.env.SEND_AGAIN === 'true' ? {} : (await metaRef.get()).get('sent') ?? {};

        const due = dueReminders(data, local, sent);
        if (due.length === 0) continue;

        for (const item of due) {
            const { title, body } = message(item);
            if (dryRun) { console.log(`[dry run] ${uid.slice(0, 6)}… ${title}: ${body}`); continue; }
            const result = await messaging.sendEachForMulticast({
                tokens: devices.map(d => d.token),
                // data only: the app's service worker shows it (sw-push.js), the same on every browser
                data: { title, body, tag: `habit-${item.habit.id}`, url: '/' },
                webpush: { headers: { Urgency: 'high', TTL: String(60 * 60) } },
            });
            sentCount += result.successCount;
            failedCount += result.failureCount;
            for (const r of result.responses)
                if (r.error) errors.set(r.error.code, (errors.get(r.error.code) ?? 0) + 1);
            // forget devices that uninstalled or revoked permission
            await Promise.all(result.responses.map((r, i) => {
                const code = r.error?.code;
                return code === 'messaging/registration-token-not-registered' || code === 'messaging/invalid-registration-token'
                    ? devices[i].ref.delete() : null;
            }));
        }

        if (!dryRun) {
            const marks = Object.fromEntries(due.map(d => [d.habit.id, d.key]));
            await metaRef.set({ sent: marks, updatedAt: FieldValue.serverTimestamp() }, { merge: true });
        }
    } catch (error) {
        console.log(`::warning::Reminders for one user failed: ${error.message}`);
    }
}

const deviceCount = [...users.values()].reduce((n, d) => n + d.length, 0);
for (const [code, n] of errors) console.log(`::warning title=Not delivered::${n} × ${code}`);
console.log(`::notice title=Reminders::Checked ${users.size} user(s) with ${deviceCount} device(s). ` +
    `Sent ${sentCount} notification(s)${failedCount ? `, ${failedCount} failed` : ''}.`);
