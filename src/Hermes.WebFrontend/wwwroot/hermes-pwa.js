// Registers the service worker. This must be a separate file, because the Content-Security-Policy blocks inline scripts.
(function () {
  if (!('serviceWorker' in navigator)) {
    return;
  }

  // Set in App.razor; changes whenever the offline page changes (see service-worker.js).
  var version = document.currentScript.dataset.version;

  window.addEventListener('load', function () {
    navigator.serviceWorker.register('/service-worker.js?v=' + encodeURIComponent(version)).catch(function (err) {
      console.warn('Service worker registration failed:', err);
    });
  });
})();
