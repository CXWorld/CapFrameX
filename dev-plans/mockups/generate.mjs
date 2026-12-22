/**
 * Builds `capframex_2.0_ui_mockups.html` from `src/`.
 *
 * The result is one self-contained page: style sheet, script, every view, the icons it uses (Tabler
 * outline) and the UI fonts (Inter, and Noto Sans for the KDE Plasma look; latin subsets) are inlined, so it opens from disk, in a preview
 * pane or as an attachment without anything beside it. Icons and font come from the packages of
 * `CapFrameX.UI`, the same sources the application bundles:
 *
 *   cd CapFrameX.UI && npm ci
 *   node dev-plans/mockups/generate.mjs
 *
 * An icon is used by naming it: `<i data-i="camera"></i>` in a view, `ic('camera')` or
 * `ic: 'camera'` in the script. A name Tabler does not have fails the build.
 *
 * The CapFrameX icon is the application's own, `CapFrameX.UI/public/icon.svg`: `#cx-icon` is all of
 * it (256 x 256), `#cx-mark` the letters without the blue square (998 x 602).
 */
import { existsSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const src = join(here, 'src');
const modules = join(here, '..', '..', 'CapFrameX.UI', 'node_modules');
const target = join(here, 'capframex_2.0_ui_mockups.html');

/** The order of the view switcher; a file missing from this list is appended. */
const order = ['analysis', 'capture', 'overlay', 'comparison', 'sensor', 'settings', 'capture-compact'];

const read = (...parts) => readFileSync(join(...parts), 'utf8');

const files = readdirSync(join(src, 'views')).filter((name) => name.endsWith('.html')).map((name) => name.slice(0, -5));
const names = [...order.filter((name) => files.includes(name)), ...files.filter((name) => !order.includes(name))];
const views = names.map((name) => read(src, 'views', `${name}.html`).trim()).join('\n\n');
const css = read(src, 'mockup.css');
const js = read(src, 'mockup.js');

// Icons: every name the sources refer to.
const used = new Set();
for (const pattern of [/data-i="([a-z0-9-]+)"/g, /\bic\('([a-z0-9-]+)'/g, /\bic:\s*'([a-z0-9-]+)'/g]) {
  for (const match of (views + js).matchAll(pattern)) used.add(match[1]);
}

const outline = join(modules, '@tabler', 'icons', 'icons', 'outline');
const missing = [...used].filter((name) => !existsSync(join(outline, `${name}.svg`)));
if (missing.length > 0) {
  console.error(`Tabler has no outline icon named: ${missing.join(', ')}`);
  process.exit(1);
}

const symbols = [...used].sort().map((name) => {
  const body = read(outline, `${name}.svg`).replace(/^[\s\S]*?<svg[^>]*>/, '').replace(/<\/svg>\s*$/, '').trim().replace(/\s*\n\s*/g, '');
  return `<symbol id="i-${name}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round">${body}</symbol>`;
});

const icon = read(here, '..', '..', 'CapFrameX.UI', 'public', 'icon.svg').replace(/^[\s\S]*?<svg[^>]*>/, '').replace(/<\/svg>\s*$/, '');
const mark = icon.match(/<g[^>]*>([\s\S]*)<\/g>/)[1];
symbols.push(`<symbol id="cx-icon" viewBox="0 0 256 256">${icon}</symbol>`, `<symbol id="cx-mark" viewBox="0 0 998 602">${mark}</symbol>`);
const sprite = `<svg xmlns="http://www.w3.org/2000/svg" style="display:none">${symbols.join('')}</svg>`;

// Font: Inter variable, latin subset (covers Latin-1, so German and Spanish texts too).
const font = readFileSync(join(modules, '@fontsource-variable', 'inter', 'files', 'inter-latin-wght-normal.woff2'));
const fontUrl = `data:font/woff2;base64,${font.toString('base64')}`;

// Noto Sans is the default font of KDE Plasma; the adapted look of that platform is drawn in it.
const noto = readFileSync(join(modules, '@fontsource-variable', 'noto-sans', 'files', 'noto-sans-latin-wght-normal.woff2'));
const notoUrl = `data:font/woff2;base64,${noto.toString('base64')}`;

// Function replacements, so a `$` in the sources is never read as a replacement pattern.
const page = read(src, 'page.html')
  .replace('/*__CSS__*/', () => css.replace('__INTER__', () => fontUrl).replace('__NOTO__', () => notoUrl))
  .replace('<!--__SPRITE__-->', () => sprite)
  .replace('<!--__VIEWS__-->', () => views)
  .replace('/*__JS__*/', () => js);

writeFileSync(target, page, 'utf8');
console.log(`wrote ${target}: ${names.length} views, ${used.size} icons, ${(page.length / 1024).toFixed(0)} kB`);
