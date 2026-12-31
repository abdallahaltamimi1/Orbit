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
  ['--ds-primary', '--ds-bg', 3, 'primary on bg'],
  ['--ds-primary', '--ds-surface', 3, 'primary on surface'],
  ['--ds-border-strong', '--ds-surface-2', 3, 'border-strong on surface-2'],
  ['--ds-focus', '--ds-sidebar-bg', 3, 'sidebar-focus on sidebar-bg'],
  ['--ds-focus', '--ds-sidebar-hover', 3, 'sidebar-focus on sidebar-hover'],
  ['--ds-ink', '--ds-topbar-bg', 4.5, 'ink on topbar-bg'],
  ['--ds-link', '--ds-surface-2', 4.5, 'link on surface-2'],
  ['--ds-primary-ink', '--ds-primary-soft', 4.5, 'primary-ink on primary-soft'],
  ['--ds-danger', '--ds-sidebar-bg', 4.5, 'sidebar-danger on sidebar-bg'],
  ['--ds-sidebar-indicator', '--ds-sidebar-active-bg', 3, 'selected navigation marker'],
  ['--ds-sidebar-muted', '--ds-sidebar-hover', 4.5, 'sidebar name and role card'],
  ['--ds-teaching-deep', '--ds-teaching-action', 4.5, 'teacher dashboard action'],
  ['--ds-navy', '--ds-teaching-action', 4.5, 'illustrated action'],
  ['--ds-orbit-light', '--ds-teaching-teal', 4.5, 'illustrated panel link'],
  ['--ds-orbit-light', '--ds-orbit-glow', 4.5, 'night panel link'],
  ['--ds-space-ink', '--ds-teaching-teal', 4.5, 'illustrated panel text'],
  ['--ds-on-primary', '--ds-ai', 4.5, 'AI action'],
  ['--ds-focus', '--ds-surface-2', 3, 'focus on secondary surface'],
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
    const value = ratio(toRgb(resolve(theme, fg)), toRgb(resolve(theme, bg)));
    const ok = value >= minimum;
    if (!ok) { failures++; console.error(`FAIL ${themeName}: ${what} (${fg} on ${bg}) ${value.toFixed(2)} < ${minimum}`); }
  }
}
// The approved palette values must stay as approved (Aqua Horizon and Midnight Orbit).
const approved = {
  light: { '--ds-petrol': '#062F3B', '--ds-ocean': '#006B73', '--ds-aqua': '#20D5CF', '--ds-soft-aqua': '#DDF5F4', '--ds-secondary': '#617D86', '--ds-brand-500': '#006B73', '--ds-sky': '#F3F9FA', '--ds-white': '#FFFFFF', '--ds-ink': '#102F3B', '--ds-navy': '#062F3B' },
  dark: { '--ds-bg': '#07141F', '--ds-surface': '#102630', '--ds-sidebar-bg': '#06212D', '--ds-primary': '#20D5CF', '--ds-ink': '#DDF5F4', '--ds-muted': '#9BB7C2' },
};
for (const [themeName, theme] of [['light', light], ['dark', dark]])
  for (const [name, value] of Object.entries(approved[themeName]))
    if (resolve(theme, name).toUpperCase() !== value) { failures++; console.error(`FAIL approved palette (${themeName}): ${name} must be ${value}`); }
// Text on the gradients is checked at every stop.
for (const [themeName, stops] of [['light', ['#006B73', '#00828A']], ['dark', ['#075761', '#006B73']]])
  for (const stop of stops) if (ratio(toRgb('#FFFFFF'), toRgb(stop)) < 4.5) { failures++; console.error(`FAIL ${themeName}: white on the active sidebar gradient stop ${stop}`); }
for (const stop of ['#062F3B', '#006B73', '#005961']) if (ratio(toRgb('#C4E2E6'), toRgb(stop)) < 4.5) { failures++; console.error('FAIL assistant header text on ' + stop); }
console.log(`${pairs.length * 2} contrast pairs checked (light and dark), ${failures} failure(s)`);
process.exit(failures === 0 ? 0 : 1);
