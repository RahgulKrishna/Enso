// Google sign-in and cloud saving through Firebase (Authentication + Cloud Firestore).
// The Firebase SDK is loaded from Google's CDN only when this module starts, so the app
// still opens offline; sync simply waits until the network is back.
//
// Data layout: users/{uid}/state/main = { json, updatedAt, savedAt }
// Security rules allow each signed-in user to read and write only users/{their uid}/**.

const VERSION = '10.14.1';
const CDN = `https://www.gstatic.com/firebasejs/${VERSION}/`;

let A, F;           // firebase-auth and firebase-firestore modules
let auth, db;       // instances
let dotnet;         // C# JsCloud
let unwatch = null; // stops the live listener
let firebaseApp;    // the initialized app
let vapidKey = null; // Cloud Messaging web push key (reminders)
let M;              // firebase-messaging module, loaded only when reminders are used

export async function start(configJson, ref) {
    dotnet = ref;
    if (auth) return;   // started already
    const [app, authModule, storeModule] = await Promise.all([
        import(CDN + 'firebase-app.js'),
        import(CDN + 'firebase-auth.js'),
        import(CDN + 'firebase-firestore.js'),
    ]);
    A = authModule;
    F = storeModule;

    const { vapidKey: key, ...config } = JSON.parse(configJson);
    vapidKey = key || null;
    firebaseApp = app.initializeApp(config);
    auth = A.getAuth(firebaseApp);
    try {
        // keep a copy of the data on the device so reads work offline and writes queue up
        db = F.initializeFirestore(firebaseApp, {
            localCache: F.persistentLocalCache({ tabManager: F.persistentMultipleTabManager() }),
        });
    } catch {
        db = F.getFirestore(firebaseApp);
    }

    A.onAuthStateChanged(auth, user => {
        const info = user ? JSON.stringify({
            uid: user.uid, name: user.displayName, email: user.email, photo: user.photoURL,
        }) : null;
        dotnet.invokeMethodAsync('OnAuth', info);
    });

    try { await A.getRedirectResult(auth); } catch { /* no redirect in progress */ }
}

export async function signIn() {
    const provider = new A.GoogleAuthProvider();
    provider.setCustomParameters({ prompt: 'select_account' });
    try {
        await A.signInWithPopup(auth, provider);
        return 'ok';
    } catch (e) {
        const code = e && e.code || String(e);
        if (code === 'auth/popup-blocked' || code === 'auth/operation-not-supported-in-this-environment') {
            await A.signInWithRedirect(auth, provider);
            return 'redirect';
        }
        if (code === 'auth/popup-closed-by-user' || code === 'auth/cancelled-popup-request') return 'cancelled';
        return code;
    }
}

// The Android app signs in natively (Google blocks sign-in pages inside apps) and hands over the ID token.
export async function signInWithIdToken(idToken) {
    try {
        await A.signInWithCredential(auth, A.GoogleAuthProvider.credential(idToken));
        return 'ok';
    } catch (e) {
        return e && e.code || String(e);
    }
}

export async function signOut() {
    if (unwatch) { unwatch(); unwatch = null; }
    // this device stops getting the account's reminders
    // (offline, Firestore waits for the network: a few seconds at most, then signing out goes on)
    if (auth.currentUser) { try { await within(3000, disableReminders(auth.currentUser.uid)); } catch { /* offline */ } }
    await A.signOut(auth);
}

const docFor = uid => F.doc(db, 'users', uid, 'state', 'main');

// Returns the saved JSON, '' when the account has nothing saved yet,
// or null when it could not be read (offline with nothing cached).
export async function load(uid) {
    try {
        const snap = await F.getDoc(docFor(uid));
        return snap.exists() ? snap.data().json : '';
    } catch {
        return null;
    }
}

const within = (ms, work) => Promise.race([work, new Promise((_, no) => setTimeout(() => no(new Error('timeout')), ms))]);

// Saves over the copy this device knows (expected: its updatedAt, 0 for an empty account, null for any).
// Returns ['saved'], ['conflict', the account's json] when another device saved since, or ['failed'] (offline).
export async function save(uid, json, updatedAt, expected) {
    try {
        return await within(20000, F.runTransaction(db, async t => {
            const snap = await t.get(docFor(uid));
            const there = snap.exists() ? snap.data().updatedAt || 0 : 0;
            if (expected !== null && there !== expected && there !== updatedAt)
                return ['conflict', snap.exists() ? snap.data().json : ''];
            t.set(docFor(uid), { json, updatedAt, savedAt: F.serverTimestamp() });
            return ['saved'];
        }, { maxAttempts: 3 }));
    } catch {
        return ['failed'];
    }
}

// Fire and forget, for signing out offline: Firestore keeps the write and sends it later.
export function queue(uid, json, updatedAt) {
    F.setDoc(docFor(uid), { json, updatedAt, savedAt: F.serverTimestamp() }).catch(() => { });
}

// Live updates from other devices. Our own pending writes are skipped.
export function watch(uid) {
    if (unwatch) unwatch();
    unwatch = F.onSnapshot(docFor(uid), snap => {
        if (snap.exists() && !snap.metadata.hasPendingWrites) {
            dotnet.invokeMethodAsync('OnRemote', snap.data().json);
        }
    }, () => { /* permission or network error: next sign-in retries */ });
}

// ---------- reminders (web push through Firebase Cloud Messaging) ----------
// This device saves its push token and time zone to users/{uid}/devices/{id}.
// A scheduled job (scripts/reminders) reads the account's habits and sends a reminder
// at each habit's time when it isn't done yet.

const TOKEN_KEY = 'enso-push-token';

const isIos = () => /iPad|iPhone|iPod/.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
const isInstalled = () => window.matchMedia('(display-mode: standalone)').matches || navigator.standalone === true;

export async function remindersStatus() {
    if (!vapidKey) return 'not-configured';
    if (isIos() && !isInstalled()) return 'install';   // iPhone: web push only works from the Home Screen app
    if (!window.isSecureContext || !('Notification' in window) || !('serviceWorker' in navigator) || !('PushManager' in window)) return 'unsupported';
    if (Notification.permission === 'denied') return 'denied';
    return Notification.permission === 'granted' && localStorage.getItem(TOKEN_KEY) ? 'on' : 'off';
}

async function deviceId(token) {
    const bytes = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(token));
    return [...new Uint8Array(bytes)].slice(0, 16).map(b => b.toString(16).padStart(2, '0')).join('');
}

export async function enableReminders(uid, ask) {
    const status = await remindersStatus();
    if (status !== 'off' && status !== 'on') return status;
    M ??= await import(CDN + 'firebase-messaging.js');
    if (!(await M.isSupported())) return 'unsupported';
    if (Notification.permission !== 'granted') {
        if (!ask) return 'off';
        const answer = await Notification.requestPermission();
        if (answer !== 'granted') return answer === 'denied' ? 'denied' : 'off';
    }
    const registration = await navigator.serviceWorker.ready;
    const token = await M.getToken(M.getMessaging(firebaseApp), { vapidKey, serviceWorkerRegistration: registration });
    const old = localStorage.getItem(TOKEN_KEY);
    if (old && old !== token) { try { await F.deleteDoc(F.doc(db, 'users', uid, 'devices', await deviceId(old))); } catch { } }
    await F.setDoc(F.doc(db, 'users', uid, 'devices', await deviceId(token)), {
        token,
        timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone,
        updatedAt: F.serverTimestamp(),
    });
    localStorage.setItem(TOKEN_KEY, token);
    return 'on';
}

export async function disableReminders(uid) {
    const token = localStorage.getItem(TOKEN_KEY);
    localStorage.removeItem(TOKEN_KEY);
    if (!token) return;
    try { await F.deleteDoc(F.doc(db, 'users', uid, 'devices', await deviceId(token))); } catch { }
    try {
        M ??= await import(CDN + 'firebase-messaging.js');
        await M.deleteToken(M.getMessaging(firebaseApp));
    } catch { }
}

// Shows a notification right away through the app's service worker (the same way a reminder is shown),
// so the user can check this phone lets Ensō show notifications.
export async function testNotification() {
    try {
        if (!('Notification' in window) || Notification.permission !== 'granted') return 'Notifications are not allowed for Ensō.';
        const registration = await navigator.serviceWorker.ready;
        await registration.showNotification('Ensō', {
            body: 'Test notification. Your reminders will look like this.',
            icon: 'icon-192.png',
            tag: 'enso-test-' + Date.now(),   // a new one each tap, so each tap alerts
            vibrate: [120, 80, 120, 80, 360],
            renotify: true,
            data: { url: '/' },
        });
        return 'shown';
    } catch (error) {
        return String(error?.message || error);
    }
}

// The account's photo as a data: URL, small enough to keep on the device (null when it can't be read).
export async function photo(url) {
    try {
        const response = await fetch(url, { referrerPolicy: 'no-referrer' });
        const blob = response.ok ? await response.blob() : null;
        if (!blob || !blob.type.startsWith('image/') || blob.size > 200_000) return null;
        return await new Promise((done, failed) => {
            const reader = new FileReader();
            reader.onload = () => done(reader.result);
            reader.onerror = failed;
            reader.readAsDataURL(blob);
        });
    } catch {
        return null;
    }
}

// When a reminder last reached this device: sw-push.js writes it on every push.
export async function lastReminder() {
    try {
        const response = await caches.match('/__enso/last-reminder', { cacheName: 'enso-meta' });
        const ms = response ? Number(await response.text()) : 0;
        return ms > 0 ? ms : null;
    } catch {
        return null;
    }
}
