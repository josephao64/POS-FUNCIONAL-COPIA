// SISTEMI POS Restaurante — Minimal installability Service Worker (pass-through).
// Never intercepts or caches HTML, redirects, or API traffic so authentication and live POS data stay intact.

self.addEventListener('install', () => {
  self.skipWaiting();
});

self.addEventListener('activate', event => {
  event.waitUntil(self.clients.claim());
});
