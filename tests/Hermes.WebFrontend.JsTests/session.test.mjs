// Tests for hermes-session.js (F4, F5). Needs Node.js 20 or newer, but no packages:
//   node --test tests/Hermes.WebFrontend.JsTests/session.test.mjs
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import vm from 'node:vm';

const readFile = (path) => readFileSync(new URL(`../../src/${path}`, import.meta.url), 'utf8');

/** Runs hermes-session.js with fake browser APIs. */
function runScript(getStorage = () => ({ removeItem: () => {} })) {
  const listeners = {};
  const navigations = [];
  const addEventListener = (type, listener) => { listeners[type] = listener; };
  const browser = {
    window: { addEventListener },
    document: { visibilityState: 'visible', addEventListener },
    location: { replace: (address) => navigations.push(address), reload: () => navigations.push('reload') },
    get localStorage() { return getStorage(); },
  };
  vm.runInNewContext(readFile('Hermes.WebFrontend.Client/wwwroot/hermes-session.js'), browser);
  return { ...browser.window, document: browser.document, listeners, navigations };
}

test('the app checks who is signed in when the user returns, but not when they leave', () => {
  const { hermesSession, document, listeners } = runScript();
  const calls = [];
  hermesSession.checkOnReturn({ invokeMethodAsync: (method) => calls.push(method) });

  document.visibilityState = 'hidden';
  listeners.visibilitychange();
  assert.deepEqual(calls, []);

  document.visibilityState = 'visible';
  listeners.visibilitychange();
  assert.deepEqual(calls, ['CheckAsync']);

  // Windows next to each other are always visible.
  listeners.focus();
  assert.deepEqual(calls, ['CheckAsync', 'CheckAsync']);
});

test('only a restart of the app ignores unsaved changes, with the given page or the current one', () => {
  for (const [address, expected] of [['/login', '/login'], [null, 'reload']]) {
    const { hermesSession, listeners, navigations } = runScript();
    let stopped = 0;
    const leave = () => listeners.beforeunload({ stopImmediatePropagation: () => { stopped++; } });

    leave();
    assert.equal(stopped, 0);

    hermesSession.restart(address);
    leave();
    assert.equal(stopped, 1);
    assert.deepEqual(navigations, [expected]);
  }
});

test('the method that the script calls exists', () => {
  assert.match(readFile('Hermes.WebFrontend.Client/Services/Auth/UserSession.cs'), /\[JSInvokable\]\s+public async Task CheckAsync\(\)/);
});

test('tokens that older versions stored are deleted, but nothing else', () => {
  const stored = new Set(['hermes.auth.accessToken', 'hermes.auth.refreshToken', 'hermes.auth.lastActivityUtc', 'hermes.theme']);

  runScript(() => ({ removeItem: (key) => stored.delete(key) }));

  assert.deepEqual([...stored], ['hermes.theme']);
});

test('the script also works if the browser blocks the storage', () => {
  const { hermesSession } = runScript(() => { throw new Error('Access is denied for this document.'); });

  assert.equal(typeof hermesSession.checkOnReturn, 'function');
});

test('App.razor loads the script before Blazor starts', () => {
  assert.match(readFile('Hermes.WebFrontend/Components/App.razor'), /@Assets\["hermes-session\.js"\][\s\S]*@Assets\["_framework\/blazor\.web\.js"\]/);
});
