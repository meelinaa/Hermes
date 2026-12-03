// Tests that the website only uses its own design tokens. Needs Node.js 20 or newer, but no packages:
//   node --test tests/Hermes.WebFrontend.JsTests/design-tokens.test.mjs
// Colors are only allowed in swiss-tokens.css, named by their role. The dark design only changes their values. So a page
// cannot have a color that the other design forgot, and nothing depends on Bootstrap any more.
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { test } from 'node:test';

const source = new URL('../../src/', import.meta.url);
const TOKENS = 'Hermes.WebFrontend/wwwroot/css/swiss-tokens.css';

/** All style sheets of the website and the app, without build output. */
const styleSheets = ['Hermes.WebFrontend/', 'Hermes.WebFrontend.Client/']
  .flatMap((folder) => readdirSync(new URL(folder, source), { recursive: true }).map((path) => folder + path.replaceAll('\\', '/')))
  .filter((path) => path.endsWith('.css') && !/\/(bin|obj)\//.test(path))
  .sort();

const read = (path) => readFileSync(new URL(path, source), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');

/** The tokens that a block defines, e.g. ":root { ... }". */
function definedIn(css, selector) {
  const start = css.indexOf(`${selector} {`);
  assert.notEqual(start, -1, `${selector} is missing in ${TOKENS}`);
  const block = css.slice(start, css.indexOf('\n}', start));
  return new Set([...block.matchAll(/(--[\w-]+)\s*:/g)].map((match) => match[1]));
}

const tokens = read(TOKENS);
const light = definedIn(tokens, ':root');
const dark = definedIn(tokens, '[data-theme="dark"]');

test('the website has style sheets to check', () => {
  assert.ok(styleSheets.includes(TOKENS));
  assert.ok(styleSheets.length > 20, styleSheets.join('\n'));
});

test('only swiss-tokens.css contains colors', () => {
  const color = /#[0-9a-f]{3,8}\b|\b(rgba?|hsla?|hwb|lab|lch|oklab|oklch|color-mix)\(|(?<![\w-])(white|black|red|green|blue|gray|grey|orange|yellow|purple|pink|silver)(?![\w-])/i;
  const problems = styleSheets
    .filter((path) => path !== TOKENS)
    .flatMap((path) => read(path).split('\n').map((line, index) => ({ path, line: index + 1, text: line.trim() })))
    .filter(({ text }) => color.test(text))
    .map(({ path, line, text }) => `${path}:${line} ${text}`);

  assert.deepEqual(problems, []);
});

test('every token that a style sheet uses exists, without a fallback that would hide a missing one', () => {
  const problems = [];
  for (const path of styleSheets) {
    const css = read(path);
    // Some components define their own values, e.g. the size of a poster.
    const local = new Set([...css.matchAll(/(--[\w-]+)\s*:/g)].map((match) => match[1]));
    for (const [, name, fallback] of css.matchAll(/var\(\s*(--[\w-]+)\s*(,[^)]*)?\)/g)) {
      if (fallback)
        problems.push(`${path}: fallback in var(${name}${fallback})`);
      else if (!light.has(name) && !local.has(name))
        problems.push(`${path}: ${name} is not defined`);
    }
  }

  assert.deepEqual(problems, []);
});

test('only swiss-tokens.css knows the dark design', () => {
  const problems = styleSheets.filter((path) => path !== TOKENS && read(path).includes('data-theme'));

  assert.deepEqual(problems, []);
});

test('the dark design only changes tokens that exist in the light one', () => {
  assert.deepEqual([...dark].filter((name) => !light.has(name)), []);
});

test('every token is used', () => {
  const css = styleSheets.map(read).join('\n');
  const unused = [...light].filter((name) => !new RegExp(`var\\(\\s*${name}\\s*\\)`).test(css));

  assert.deepEqual(unused, []);
});

test('the page loads its own base styles instead of Bootstrap', () => {
  const page = readFileSync(new URL('Hermes.WebFrontend/Components/App.razor', source), 'utf8');
  const links = [...page.matchAll(/<link rel="stylesheet" href="@Assets\["([^"]+)"\]/g)].map((match) => match[1]);

  assert.deepEqual(links.slice(0, 2), ['css/swiss-tokens.css', 'css/hermes-base.css']);
  assert.ok(!/bootstrap/i.test(page));
  assert.ok(!readdirSync(new URL('Hermes.WebFrontend/wwwroot/', source)).includes('lib'));
});
