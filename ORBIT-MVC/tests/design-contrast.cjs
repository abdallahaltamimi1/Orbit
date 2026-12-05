// Design-token contrast check:  node tests/design-contrast.cjs
// Reads Orbit.Web/wwwroot/shared/orbit-tokens.css, resolves var(...) references for the light and the dark theme and checks the
// WCAG contrast of the pairs that matter: text >= 4.5:1, control borders and focus rings >= 3:1. It fails (exit code 1) when a
// token change breaks accessibility, so a palette edit is safe to try.
const fs = require('node:fs');
const path = require('node:path');

const css = fs.readFileSync(path.join(__dirname, '..', 'Orbit.Web', 'wwwroot', 'shared', 'orbit-tokens.css'), 'utf8');
const blockOf = (selector) => {
  const start = css.indexOf(selector);
  if (start < 0) throw new Error('missing ' + selector);
  const open = css.indexOf('{', start), close = css.indexOf('\n}', open);
  return css.slice(open + 1, close);
};
const parse = (block) => Object.fromEntries([...block.matchAll(/(--[a-z0-9-]+):\s*([^;]+);/g)].map((m) => [m[1], m[2].trim()]));
const light = parse(blockOf(':root {'));
const dark = { ...light, ...parse(blockOf(':root[data-theme="dark"]')) };

function resolve(theme, name, depth = 0) {
  let value = theme[name];
  if (value === undefined) throw new Error('unknown token ' + name);
  const ref = value.match(/^var\((--[a-z0-9-]+)\)$/);
  return ref && depth < 10 ? resolve(theme, ref[1], depth + 1) : value;
}
const toRgb = (value) => {
  const hex = value.match(/^#([0-9a-f]{6})$/i);
  if (hex) return [0, 2, 4].map((i) => parseInt(hex[1].slice(i, i + 2), 16));
  throw new Error('not a plain hex colour: ' + value);
};
const luminance = ([r, g, b]) => [r, g, b].map((v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; }).reduce((s, v, i) => s + v * [0.2126, 0.7152, 0.0722][i], 0);
const ratio = (a, b) => { const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x); return (hi + 0.05) / (lo + 0.05); };

// [foreground token, background token, minimum ratio, what it is]
const pairs = [
  ['--ds-ink', '--ds-bg', 4.5, 'body text on the page'], ['--ds-ink', '--ds-surface', 4.5, 'body text on a card'], ['--ds-ink', '--ds-surface-2', 4.5, 'text on a quiet surface'],
  ['--ds-muted', '--ds-bg', 4.5, 'secondary text on the page'], ['--ds-muted', '--ds-surface', 4.5, 'secondary text on a card'], ['--ds-muted', '--ds-surface-2', 4.5, 'secondary text on a quiet surface'],
  ['--ds-faint', '--ds-surface', 4.5, 'hint text on a card'], ['--ds-faint', '--ds-bg', 4.5, 'hint text on the page'],
  ['--ds-link', '--ds-bg', 4.5, 'link on the page'], ['--ds-link', '--ds-surface', 4.5, 'link on a card'],
  ['--ds-primary-ink', '--ds-bg', 4.5, 'teal text on the page'], ['--ds-primary-ink', '--ds-surface', 4.5, 'teal text on a card'],
  ['--ds-on-primary', '--ds-primary', 4.5, 'button text'], ['--ds-on-primary', '--ds-primary-hover', 4.5, 'button text (hover)'], ['--ds-on-primary', '--ds-primary-active', 4.5, 'button text (pressed)'],
  ['--ds-primary-soft-ink', '--ds-primary-soft', 4.5, 'text on a soft teal chip'], ['--ds-sidebar-active-ink', '--ds-sidebar-active-bg', 4.5, 'active sidebar item'],
  ['--ds-sidebar-ink', '--ds-sidebar-bg', 4.5, 'sidebar text'], ['--ds-sidebar-muted', '--ds-sidebar-bg', 4.5, 'sidebar secondary text'], ['--ds-sidebar-ink', '--ds-sidebar-hover', 4.5, 'sidebar hover'],
  ['--ds-ai-ink', '--ds-ai-soft', 4.5, 'AI chip'], ['--ds-ai', '--ds-surface', 4.5, 'AI text on a card'],
  ['--ds-success', '--ds-success-soft', 4.5, 'success message'], ['--ds-warning', '--ds-warning-soft', 4.5, 'warning message'], ['--ds-danger', '--ds-danger-soft', 4.5, 'error message'],
  ['--ds-info', '--ds-info-soft', 4.5, 'info message'], ['--ds-success', '--ds-surface', 4.5, 'success text on a card'], ['--ds-danger', '--ds-surface', 4.5, 'error text on a card'], ['--ds-warning', '--ds-surface', 4.5, 'warning text on a card'],
  ['--ds-disabled-ink', '--ds-disabled-bg', 3, 'disabled control (not required to be 4.5)'],
  ['--ds-space-ink', '--ds-space', 4.5, 'text on a deep hero panel'], ['--ds-space-muted', '--ds-space', 4.5, 'secondary text on a deep hero panel'],
  ['--ds-border-strong', '--ds-surface', 3, 'input border on a card'], ['--ds-border-strong', '--ds-bg', 3, 'input border on the page'],
  ['--ds-focus', '--ds-surface', 3, 'focus ring on a card'], ['--ds-focus', '--ds-bg', 3, 'focus ring on the page']
];

let failures = 0;
for (const [themeName, theme] of [['light', light], ['dark', dark]]) {
  for (const [fg, bg, minimum, what] of pairs) {
    // --ds-brand (#4FA3A5) is deliberately not checked: it is 2.95:1 on white, so it is only used for decoration that is always
    // accompanied by text or a darker border (sidebar indicator, chart fills), never as the only carrier of meaning.
    const value = ratio(toRgb(resolve(theme, fg)), toRgb(resolve(theme, bg)));
    const ok = value >= minimum;
    if (!ok) { failures++; console.error(`FAIL ${themeName}: ${what} (${fg} on ${bg}) ${value.toFixed(2)} < ${minimum}`); }
  }
}
// The approved palette values must stay as approved.
const approved = { '--ds-brand-500': '#4FA3A5', '--ds-brand-300': '#85CED1', '--ds-sky': '#DCE8EB', '--ds-navy': '#121A24', '--ds-white': '#FFFFFF' };
for (const [name, value] of Object.entries(approved)) if (resolve(light, name).toUpperCase() !== value) { failures++; console.error(`FAIL approved palette: ${name} must be ${value}`); }
console.log(`${pairs.length * 2} contrast pairs checked (light and dark), ${failures} failure(s)`);
process.exit(failures === 0 ? 0 : 1);
