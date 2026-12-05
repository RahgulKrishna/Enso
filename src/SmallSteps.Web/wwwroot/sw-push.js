// Shared by both service workers (development and published).
//  - Reminders arrive as web push messages from Firebase Cloud Messaging and are shown as notifications.
//  - "skip-waiting" lets the page switch to a newly downloaded version when the user taps Refresh.

self.addEventListener('message', event => {
    if (event.data === 'skip-waiting') self.skipWaiting();
});

self.addEventListener('push', event => {
    let payload = {};
    try { payload = event.data ? event.data.json() : {}; } catch { /* not JSON */ }
    const data = payload.data || {};
    const shown = payload.notification || {};
    const title = data.title || shown.title || 'Ensō';
    event.waitUntil(Promise.all([
        self.registration.showNotification(title, {
            body: data.body || shown.body || '',
            icon: 'icon-192.png',
            tag: data.tag || 'enso',          // a newer reminder for the same habit replaces the older one
            renotify: true,
            vibrate: [120, 80, 120, 80, 360],   // Ensō's own pattern: two taps and a long one (Android)
            data: { url: data.url || '/' },
        }),
        // Settings shows "Last reminder here", so it's easy to tell whether reminders reach this device
        caches.open(LAST_PUSH_CACHE)
            .then(cache => cache.put(LAST_PUSH_KEY, new Response(String(Date.now()))))
            .catch(() => { }),
    ]));
});

const LAST_PUSH_CACHE = 'enso-meta', LAST_PUSH_KEY = '/__enso/last-reminder';

self.addEventListener('notificationclick', event => {
    event.notification.close();
    const url = new URL(event.notification.data?.url || '/', self.location.origin).href;
    event.waitUntil((async () => {
        const windows = await clients.matchAll({ type: 'window', includeUncontrolled: true });
        for (const win of windows) {
            if (new URL(win.url).origin === self.location.origin) {
                await win.focus();
                if ('navigate' in win) await win.navigate(url);
                return;
            }
        }
        await clients.openWindow(url);
    })());
});
