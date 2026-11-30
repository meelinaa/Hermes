// Older versions stored the tokens here, where every script could read them.
try {
  for (const key of ['accessToken', 'refreshToken', 'lastActivityUtc']) {
    localStorage.removeItem(`hermes.auth.${key}`);
  }
} catch {
  // The browser blocks the storage, so there is nothing to delete.
}

// Blazor asks before unsaved changes are lost, but this must not stop a restart of the app. Browsers call the listeners of
// this event in the order in which they were added, so this one must be added before Blazor starts.
let isRestarting = false;
window.addEventListener('beforeunload', (event) => {
  if (isRestarting) {
    event.stopImmediatePropagation();
  }
});

window.hermesSession = {
  // Checks who is signed in when the user returns to this tab. All tabs share the session, so somebody may have signed in
  // or out in another one. "focus" is needed for windows next to each other, because both are always visible.
  checkOnReturn(session) {
    const check = () => {
      if (document.visibilityState === 'visible') {
        session.invokeMethodAsync('CheckAsync');
      }
    };
    document.addEventListener('visibilitychange', check);
    window.addEventListener('focus', check);
  },

  // Restarts the app with the given page, or with the current one. This also discards unsaved changes. Otherwise, the data
  // of the previous user could stay visible.
  restart(address) {
    isRestarting = true;
    if (address) {
      location.replace(address);
    } else {
      location.reload();
    }
  },
};
