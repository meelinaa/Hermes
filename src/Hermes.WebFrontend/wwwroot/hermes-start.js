// This must be a separate file, because the Content-Security-Policy blocks inline scripts.

// The start screen is visible until the app has started. If this takes too long or fails, users can reload the page.
document.querySelector('#hermes-start button').addEventListener('click', () => location.reload());

// Starts the app in the language of the page. Otherwise, it would use the one of the browser. This runs after blazor.web.js.
document.addEventListener('DOMContentLoaded', () => {
  Blazor.start({ webAssembly: { applicationCulture: document.documentElement.lang } });
});
