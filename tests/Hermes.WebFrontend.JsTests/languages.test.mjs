// Tests for the languages of the website. Needs Node.js 20 or newer, but no packages:
//   node --test tests/Hermes.WebFrontend.JsTests/languages.test.mjs
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { test } from 'node:test';
import vm from 'node:vm';

const source = new URL('../../src/', import.meta.url);
const CLIENT = 'Hermes.WebFrontend.Client/';
const RESOURCES = `${CLIENT}Resources/`;

const readFile = (path) => readFileSync(new URL(path, source), 'utf8');

/** The texts of a .resx file by their names. */
const readTexts = (name) => new Map([...readFile(`${RESOURCES}${name}.resx`)
  .matchAll(/<data name="(\w+)"[^>]*>\s*<value>([^<]*)<\/value>/g)].map(([, key, value]) => [key, value]));

const placeholders = (text) => [...text.matchAll(/\{\d\}/g)].map(([placeholder]) => placeholder).sort();

for (const [name, count] of [['Texts', 300], ['NewsLabels', 150]]) {
  test(`${name}: every text exists in both languages, with the same placeholders`, () => {
    const german = readTexts(name);
    const english = readTexts(`${name}.en`);

    assert.ok(german.size > count, `Only ${german.size} texts`);
    assert.deepEqual([...english.keys()], [...german.keys()]);
    for (const [key, text] of german) {
      assert.notEqual(text.trim(), '', key);
      assert.notEqual(english.get(key).trim(), '', key);
      assert.deepEqual(placeholders(english.get(key)), placeholders(text), key);
    }
  });
}

test('the English texts contain no German letters and quotation marks', () => {
  for (const name of ['Texts.en', 'NewsLabels.en'])
    assert.deepEqual([...readTexts(name)].filter(([, text]) => /[äöüßÄÖÜ„]/.test(text)), []);
});

test('every text is used, and the components contain no German ones', () => {
  const files = [CLIENT, 'Hermes.WebFrontend/Components/']
    .flatMap((folder) => readdirSync(new URL(folder, source), { recursive: true }).map((path) => folder + path.replaceAll('\\', '/')))
    .filter((path) => /\.(razor|cs)$/.test(path) && !/\/(bin|obj)\//.test(path));
  const code = new Map(files.map((path) => [path, readFile(path)]));
  const used = new Set([...code.values()].flatMap((text) => [...text.matchAll(/\bTexts\.(\w+)/g)].map(([, key]) => key)));

  assert.deepEqual([...readTexts('Texts').keys()].filter((key) => !used.has(key)), []);
  const german = [...code]
    .filter(([path, text]) => path.endsWith('.razor') && /[äöüßÄÖÜ„]/.test(text))
    .map(([path]) => path);
  assert.deepEqual(german, []);
});

test('changing the language saves it for a year and loads the page again', () => {
  for (const [protocol, secure] of [['https:', '; secure'], ['http:', '']]) {
    const document = {};
    let reloads = 0;
    const browser = { window: {}, document, location: { protocol, reload: () => { reloads++; } }, encodeURIComponent };
    vm.runInNewContext(readFile(`${CLIENT}wwwroot/hermes-language.js`), browser);

    browser.window.hermesLanguage.change('en');

    assert.equal(document.cookie, `.AspNetCore.Culture=c%3Den%7Cuic%3Den; path=/; max-age=31536000; samesite=lax${secure}`);
    assert.equal(reloads, 1);
  }
});

test('the app starts in the language of the page', () => {
  const listeners = {};
  const button = { addEventListener: (type, listener) => { listeners[type] = listener; } };
  const starts = [];
  let reloads = 0;
  vm.runInNewContext(readFile('Hermes.WebFrontend/wwwroot/hermes-start.js'), {
    document: {
      documentElement: { lang: 'en' },
      querySelector: () => button,
      addEventListener: (type, listener) => { listeners[type] = listener; },
    },
    location: { reload: () => { reloads++; } },
    Blazor: { start: (options) => starts.push(options) },
  });

  listeners.click();
  assert.equal(reloads, 1);
  assert.deepEqual(starts, []);

  listeners.DOMContentLoaded();
  assert.deepEqual(JSON.parse(JSON.stringify(starts)), [{ webAssembly: { applicationCulture: 'en' } }]);

  // Otherwise, Blazor would already have started in the language of the browser.
  assert.match(readFile('Hermes.WebFrontend/Components/App.razor'), /@Assets\["_framework\/blazor\.web\.js"\]" autostart="false"/);
});
