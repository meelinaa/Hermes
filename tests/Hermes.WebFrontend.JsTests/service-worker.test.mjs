// Tests for the service worker, its registration, and the offline page (F1). The error page must also work on its own.
// Needs Node.js 20 or newer, but no packages:
//   node --test tests/Hermes.WebFrontend.JsTests/service-worker.test.mjs
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import vm from 'node:vm';

const webProject = new URL('../../src/Hermes.WebFrontend/', import.meta.url);
const readFile = (path) => readFileSync(new URL(path, webProject), 'utf8');

const OFFLINE_PAGE = '/offline.html';
const isOffline = async () => { throw new TypeError('Failed to fetch'); };

/** Runs service-worker.js with fake browser APIs. `caches` maps cache names to the URLs they already contain. */
function startWorker({ version = 'v2', caches = {}, network = async () => new Response('from network') } = {}) {
  const listeners = {};
  const fetched = [];
  const stores = new Map(Object.entries(caches).map(([name, urls]) => [name, new Map(urls.map((url) => [url, `cached ${url}`]))]));

  const worker = vm.createContext({
    URL,
    Response,
    Request: class {
      constructor(url, options) { Object.assign(this, options, { url }); }
    },
    fetch: (request) => {
      fetched.push(request);
      return network(request);
    },
    caches: {
      open: async (name) => {
        if (!stores.has(name)) stores.set(name, new Map());
        return {
          add: async (request) => {
            fetched.push(request);
            stores.get(name).set(request.url, `offline page of ${version}`);
          },
        };
      },
      keys: async () => [...stores.keys()],
      delete: async (name) => stores.delete(name),
      match: async (url, { cacheName }) => stores.get(cacheName)?.get(url),
    },
    self: {
      location: { href: `https://hermes.test/service-worker.js?v=${version}` },
      addEventListener: (type, listener) => { listeners[type] = listener; },
      skipWaiting: async () => {},
    },
  });
  vm.runInContext(readFile('wwwroot/service-worker.js'), worker);

  return {
    fetched,
    cachedUrls: () => Object.fromEntries([...stores].map(([name, entries]) => [name, [...entries.keys()]])),
    /** Triggers an event. Returns the response, or undefined if the worker leaves the request to the browser. */
    async dispatch(type, request) {
      const pending = [];
      let response;
      listeners[type]({ request, waitUntil: (promise) => pending.push(promise), respondWith: (promise) => { response = promise; } });
      await Promise.all(pending);
      return response;
    },
  };
}

test('API calls and static files bypass the worker', async () => {
  const worker = startWorker();
  await worker.dispatch('install');
  worker.fetched.length = 0;
  const cachedBefore = worker.cachedUrls();

  const requests = [
    { url: 'https://api.hermes.test/api/v1/users/1', method: 'GET', mode: 'cors', destination: '' },
    { url: 'https://hermes.test/api/v1/users/1', method: 'GET', mode: 'same-origin', destination: '' },
    { url: 'https://hermes.test/api/v1/auth/login', method: 'POST', mode: 'cors', destination: '' },
    { url: 'https://hermes.test/_framework/dotnet.native.abc.wasm', method: 'GET', mode: 'cors', destination: '' },
    { url: 'https://hermes.test/app.abc.css', method: 'GET', mode: 'no-cors', destination: 'style' },
    { url: 'https://news.test/picture.jpg', method: 'GET', mode: 'no-cors', destination: 'image' },
  ];
  for (const request of requests) {
    assert.equal(await worker.dispatch('fetch', request), undefined, request.url);
  }

  assert.deepEqual(worker.fetched, []);
  assert.deepEqual(worker.cachedUrls(), cachedBefore);
});

test('pages always come from the network and are never stored', async () => {
  const worker = startWorker();
  await worker.dispatch('install');

  for (const url of ['https://hermes.test/', 'https://hermes.test/user-settings']) {
    const response = await worker.dispatch('fetch', { url, method: 'GET', mode: 'navigate' });
    assert.equal(await response.text(), 'from network');
  }

  assert.deepEqual(worker.cachedUrls(), { 'hermes-offline-v2': [OFFLINE_PAGE] });
});

test('the offline page is only shown if the network fails', async () => {
  const page = { url: 'https://hermes.test/home', method: 'GET', mode: 'navigate' };

  const offline = startWorker({ network: isOffline });
  await offline.dispatch('install');
  assert.equal(await offline.dispatch('fetch', page), 'offline page of v2');

  const serverError = startWorker({ network: async () => new Response('server error', { status: 500 }) });
  await serverError.dispatch('install');
  assert.equal((await serverError.dispatch('fetch', page)).status, 500);
});

test('without a stored offline page, the browser shows its own error', async () => {
  const worker = startWorker({ network: isOffline });

  const response = await worker.dispatch('fetch', { url: 'https://hermes.test/', method: 'GET', mode: 'navigate' });

  assert.equal(response.type, 'error');
});

test('a new version loads the offline page again and deletes old Hermes caches', async () => {
  const worker = startWorker({
    version: 'v3',
    caches: {
      'hermes-cache-v1': ['/', '/app.css'],
      'hermes-offline-v2': [OFFLINE_PAGE],
      'other-app': ['/data'],
    },
  });

  await worker.dispatch('install');
  assert.deepEqual(worker.fetched.map(({ url, cache }) => ({ url, cache })), [{ url: OFFLINE_PAGE, cache: 'reload' }]);

  await worker.dispatch('activate');
  assert.deepEqual(worker.cachedUrls(), { 'other-app': ['/data'], 'hermes-offline-v3': [OFFLINE_PAGE] });
});

test('hermes-pwa.js registers the worker with the version once the page has loaded', () => {
  const registered = [];
  let onLoad;
  vm.runInNewContext(readFile('wwwroot/hermes-pwa.js'), {
    navigator: { serviceWorker: { register: async (url) => { registered.push(url); } } },
    document: { currentScript: { dataset: { version: 'offline.abc123.html' } } },
    window: { addEventListener: (type, listener) => { if (type === 'load') onLoad = listener; } },
    encodeURIComponent,
    console,
  });

  assert.deepEqual(registered, []);
  onLoad();
  assert.deepEqual(registered, ['/service-worker.js?v=offline.abc123.html']);
});

test('App.razor loads the registration and has no inline scripts, because the CSP blocks them', () => {
  const app = readFile('Components/App.razor');

  assert.match(app, /<script src="@Assets\["hermes-pwa\.js"\]" data-version="@Assets\["offline\.html"\]"><\/script>/);
  assert.doesNotMatch(app, /<script(?![^>]*\ssrc=)/);
});

test('the offline page and the error page (F19) need no other files', () => {
  for (const path of [OFFLINE_PAGE, '/error.html']) {
    const page = readFile(`wwwroot${path}`);

    assert.doesNotMatch(page, /<script|<link|<img|\ssrc=|@import|url\(/);
    assert.match(page, /<a href="">/);
  }
});
