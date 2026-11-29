// Shows an offline page if Hermes cannot be reached. It does nothing else:
// - Only page visits are handled, and they are always loaded from the network. API calls, scripts, styles, and images
//   bypass this worker, so neither user data nor outdated files can end up in its cache.
// - The cache only contains the public offline page, so it does not need to be cleared on logout.
// - The app itself deliberately does not start offline, because it has nothing to show without the API.
//
// hermes-pwa.js registers this file with "?v=<version>", which changes whenever the offline page changes.
// The browser then installs the worker again, which loads the new page and deletes the old cache.
const CACHE_PREFIX = 'hermes-';
const CACHE_NAME = `${CACHE_PREFIX}offline-${new URL(self.location.href).searchParams.get('v')}`;
const OFFLINE_PAGE = '/offline.html';

self.addEventListener('install', (event) => {
  event.waitUntil((async () => {
    const cache = await caches.open(CACHE_NAME);
    // "reload" bypasses the browser's HTTP cache.
    await cache.add(new Request(OFFLINE_PAGE, { cache: 'reload' }));
    // Replaces the previous worker right away instead of waiting until all tabs are closed.
    await self.skipWaiting();
  })());
});

self.addEventListener('activate', (event) => {
  event.waitUntil((async () => {
    // Includes "hermes-cache-v1" from the first version of this worker.
    const oldCaches = (await caches.keys()).filter((name) => name.startsWith(CACHE_PREFIX) && name !== CACHE_NAME);
    await Promise.all(oldCaches.map((name) => caches.delete(name)));
  })());
});

self.addEventListener('fetch', (event) => {
  if (event.request.mode !== 'navigate') {
    return;
  }

  event.respondWith(fetch(event.request).catch(async () => {
    const offlinePage = await caches.match(OFFLINE_PAGE, { cacheName: CACHE_NAME });
    return offlinePage ?? Response.error();
  }));
});
