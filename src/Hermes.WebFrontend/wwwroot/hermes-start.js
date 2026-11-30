// The start screen is visible until the app has started. If this takes too long or fails, users can reload the page.
// This must be a separate file, because the Content-Security-Policy blocks inline scripts.
document.querySelector('#hermes-start button').addEventListener('click', () => location.reload());
