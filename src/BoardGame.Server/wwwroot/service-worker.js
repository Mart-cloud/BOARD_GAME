const CACHE = 'board-game-shell-v42';
const SHELL = ['/', '/uno', '/who-is-bull-king', '/jiji-kill', '/platform/lobby.css?v=20260808.1', '/platform/lobby.js?v=20260808.1', '/platform/realtime.js?v=20260808.1', '/games/uno/styles.css?v=20260808.1', '/games/uno/app.js?v=20260808.1', '/games/who-is-bull-king/index.html', '/games/jiji-kill/styles.css?v=20260822.1', '/games/jiji-kill/app.js?v=20260822.2', '/manifest.webmanifest', '/assets/app-icon.svg', '/games/uno/assets/audio/uno.wav'];

self.addEventListener('install', event => {
  event.waitUntil(caches.open(CACHE).then(cache => cache.addAll(SHELL)));
  self.skipWaiting();
});

self.addEventListener('activate', event => {
  event.waitUntil(
    caches.keys().then(keys => Promise.all(keys.filter(key => key !== CACHE).map(key => caches.delete(key))))
  );
  self.clients.claim();
});

self.addEventListener('fetch', event => {
  if (event.request.method !== 'GET' || event.request.url.includes('/api/') || event.request.url.includes('/ws') || event.request.url.includes('/who-is-bull-king?join=') || event.request.url.includes('/jiji-kill?join=')) return;
  event.respondWith(
    fetch(event.request)
      .then(response => {
        const copy = response.clone();
        caches.open(CACHE).then(cache => cache.put(event.request, copy));
        return response;
      })
      .catch(() => caches.match(event.request).then(response => response || caches.match('/')))
  );
});
