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

export async function start(configJson, ref) {
    dotnet = ref;
    const [app, authModule, storeModule] = await Promise.all([
        import(CDN + 'firebase-app.js'),
        import(CDN + 'firebase-auth.js'),
        import(CDN + 'firebase-firestore.js'),
    ]);
    A = authModule;
    F = storeModule;

    const firebaseApp = app.initializeApp(JSON.parse(configJson));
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

export async function signOut() {
    if (unwatch) { unwatch(); unwatch = null; }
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

// Fire and forget: Firestore queues the write while offline and sends it later.
export function save(uid, json, updatedAt) {
    F.setDoc(docFor(uid), { json, updatedAt, savedAt: F.serverTimestamp() })
        .then(() => dotnet.invokeMethodAsync('OnSaved', true))
        .catch(() => dotnet.invokeMethodAsync('OnSaved', false));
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
