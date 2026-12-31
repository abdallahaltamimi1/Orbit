// The movement of "AI Reports". It only shows what has already happened: a step moves when the server says that it began, a number counts to the value the server
// sent, and nothing waits for an animation. With "reduce motion" everything appears at once.
import { el, button, title, keep, details } from './report.js';

export const stages = ['Understanding', 'Retrieving', 'Calculating', 'Analyzing', 'Verifying', 'Preparing'];
const still = matchMedia('(prefers-reduced-motion: reduce)');
export const moves = () => !still.matches && !document.hidden;

const node = (name, attrs, ...children) => { const e = document.createElementNS('http://www.w3.org/2000/svg', name); for (const [k, v] of Object.entries(attrs)) e.setAttribute(k, v); e.append(...children); return e; };
// pathLength 1: the same "draw the line" animation fits every drawing.
const draw = (path, cls = '') => node('path', { d: path, pathLength: 1, class: cls });
const drawings = {
  Engaged: 'M5 20v-6M12 20V5M19 20v-9', FollowUp: 'M6 21V4h11l-2.5 4L17 12H6', Submissions: 'M7 3.5h10v17H7ZM9.8 12l1.8 1.8 3-3.4', Teachers: 'M4 5.5c3-1 5.5-.6 8 1 2.5-1.6 5-2 8-1v13c-3-1-5.5-.6-8 1-2.5-1.6-5-2-8-1ZM12 6.5v13',
  Compare: 'M4 20V9h5v11M15 20V4h5v16', Monthly: 'M3.5 17l5-6 4.5 3.5 7.5-9', Assessments: 'M12 4a8 8 0 1 1-8 8M12 4v8h-8', Summary: 'M4 4h7v7H4ZM14 4h6v4h-6ZM14 12h6v8h-6ZM4 15h7v5H4Z',
  Understanding: 'M5 6h14M5 11h10M5 16h6M16.5 15.5a2.5 2.5 0 1 0 .1 0M18.5 19.5l1.5 1.5', Retrieving: 'M5 6c0-3 14-3 14 0s-14 3-14 0v12c0 3 14 3 14 0V6M5 12c0 3 14 3 14 0', Calculating: 'M5 20V13M10 20V8M15 20v-9M20 20V4',
  Analyzing: 'M3.5 17l5-6 4.5 3.5 7.5-9M20.5 9.5v-4h-4', Verifying: 'M12 3l7.5 3v5.5c0 4.5-3 7.5-7.5 9.5-4.5-2-7.5-5-7.5-9.5V6ZM8.5 12l2.5 2.5 4.5-5', Preparing: 'M6 3h8l4 4v14H6ZM14 3v4h4M9 12h6M9 16h6', Done: 'M6.5 12.5l3.7 3.7 7.3-8'
};
export function icon(name) { const art = node('svg', { viewBox: '0 0 24 24', 'aria-hidden': 'true', class: 'o6-drawing' }, draw(drawings[name])); return art; }

// ---- Changing a part of the page. The old and the new state blend; the change itself happens at once, also in a browser that cannot blend.
export function blend(update) {
  if (!moves() || !document.startViewTransition) return update();
  document.documentElement.classList.add('o6-flow');
  const change = document.startViewTransition(update);
  change.ready.catch(() => {});   // a newer change replaced this one
  change.finished.catch(() => {}).finally(() => { if (current === change) document.documentElement.classList.remove('o6-flow'); });
  current = change;
  return change.updateCallbackDone;
}
let current = null;

// ---- The work, as an orbit with one station for each step. The satellite stands at the step that the server is working on.
export function pipeline(t, cancel) {
  const began = performance.now(), reached = [];   // { stage, at, found }
  const arc = node('circle', { cx: 100, cy: 100, r: 82, pathLength: 6, class: 'arc' }), satellite = node('g', { class: 'satellite' }, node('circle', { cx: 100, cy: 18, r: 13, class: 'halo' }), node('circle', { cx: 100, cy: 18, r: 6.5 }));
  const stations = stages.map((_, i) => { const a = (i * 60 - 90) * Math.PI / 180; return node('circle', { cx: 100 + 82 * Math.cos(a), cy: 100 + 82 * Math.sin(a), r: 5, class: 'station' }); });
  const middle = el('span', 'o6-core');
  const ring = el('div', 'o6-orbit', node('svg', { viewBox: '0 0 200 200', 'aria-hidden': 'true' }, node('circle', { cx: 100, cy: 100, r: 82, class: 'track' }), arc, ...stations, satellite), middle);
  const now = el('p', 'o6-now'), clock = el('small', 'o6-clock');
  now.setAttribute('role', 'status'); clock.setAttribute('aria-hidden', 'true');
  const steps = el('ol', 'o6-steps', ...stages.map(s => el('li', '', el('span', '', t['SmartStage' + s]), el('small', ''))));
  const stop = button(t.Cancel, cancel);
  const box = el('section', 'o-card o6-card o6-work', ring, el('div', '', el('div', 'o6-head', title(t.SmartWorking), stop), now, clock, steps));
  const tick = setInterval(() => { clock.textContent = t.SmartSeconds.replace('{0}', Math.floor((performance.now() - began) / 1000)); }, 1000);

  function reach({ stage, found }) {
    const i = stages.indexOf(stage), before = reached.at(-1);
    if (i < 0 || before?.stage === stage) return;
    if (before) { before.found = found ?? ''; const li = steps.children[stages.indexOf(before.stage)]; li.className = 'done'; li.removeAttribute('aria-current'); const words = li.querySelector('small'); words.dir = 'auto'; words.textContent = before.found; stations[stages.indexOf(before.stage)].classList.add('done'); }
    // A step that was passed over did not happen, and is never drawn as finished.
    stages.forEach((s, k) => { if (k < i && !reached.some(r => r.stage === s)) { steps.children[k].className = 'skipped'; steps.children[k].querySelector('small').textContent = t.SmartNotNeeded; stations[k].classList.add('skipped'); } });
    reached.push({ stage, at: performance.now() });
    steps.children[i].className = 'now'; steps.children[i].setAttribute('aria-current', 'step');
    ring.style.setProperty('--at', i);
    now.textContent = t['SmartStage' + stage];
    middle.replaceChildren(icon(stage));
  }
  // The finished work in one line, with the time each step really took.
  function trail() {
    const end = performance.now(), seconds = ms => ms < 100 ? '< 0.1' : (ms / 1000).toFixed(1);
    const small = el('span', 'o6-orbit small', node('svg', { viewBox: '0 0 200 200', 'aria-hidden': 'true' }, node('circle', { cx: 100, cy: 100, r: 82, class: 'arc whole' })), icon('Done'));
    const list = el('ol', 'o6-steps', ...reached.map((r, i) => el('li', 'done', el('span', '', t['SmartStage' + r.stage]), el('small', '', t.SmartSeconds.replace('{0}', () => seconds((reached[i + 1]?.at ?? end) - r.at)), r.found ? ' · ' : '', r.found ? el('bdi', '', r.found) : null))));
    const about = keep(details(t.SmartSteps, list), 'steps');
    about.className = '';
    return el('div', 'o6-strip o6-trail', small, el('b', '', t.SmartReady.replace('{0}', () => seconds(end - began))), about);
  }
  return { box, stop, reach, trail, end: () => clearInterval(tick), steps: () => reached.length };
}

// ---- The finished report: each part appears when it comes into view, numbers count and charts grow. A part is never hidden from print or from a screen reader.
const waiting = 'o6-wait', here = 'o6-in';
let watcher = null;
// before: the numbers of the report that was changed, by their label. A number then moves from its old value, so a change can be seen.
export function present(view, before = null) {
  watcher?.disconnect();
  if (!moves() || !('IntersectionObserver' in window)) return;
  const parts = [...view.querySelectorAll('.o6-card, .o6-kpi, .o6-strip')].filter(part => !part.parentElement.closest('.o6-card'));
  watcher = new IntersectionObserver(entries => {
    entries.filter(e => e.isIntersecting).forEach(({ target }, i) => {
      watcher.unobserve(target);
      target.style.setProperty('--i', Math.min(i, 8));
      target.classList.replace(waiting, here);
      const number = target.matches('.o6-kpi') && target.querySelector('strong');
      if (number) count(number, before?.get(target.querySelector('h3').textContent));
    });
  });
  for (const part of parts) {
    order(part.querySelectorAll('.o6-points > li')); order(part.querySelectorAll('tbody tr'), 12);
    order(part.querySelectorAll('svg rect[data-tip]')); order(part.querySelectorAll('svg line[stroke-width]')); order(part.querySelectorAll('svg circle[cx][r="4.5"]')); order(part.querySelectorAll('svg .value'));
    for (const line of part.querySelectorAll('svg line[stroke-width]')) line.setAttribute('pathLength', 1);
    part.classList.add(waiting);
    watcher.observe(part);
  }
}
function order(nodes, most = 14) { nodes.forEach((n, i) => n.style.setProperty('--n', Math.min(i, most))); }

export const numbers = view => new Map([...view.querySelectorAll('.o6-kpi')].map(k => [k.querySelector('h3').textContent, k.querySelector('strong').dataset.exact ?? k.querySelector('strong').textContent]));
const plain = /^(-?\d+)(?:\.(\d+))?(%?)$/;
// The exact text of the server is there from the first moment for a screen reader, and at the end for everybody.
export function count(strong, from, length = 700) {
  const exact = strong.textContent, parts = plain.exec(exact), start = from && plain.test(from) ? parseFloat(from) : 0, goal = parseFloat(exact);
  if (!parts || start === goal) return;
  const seen = el('span'), began = performance.now();
  strong.dataset.exact = exact; seen.setAttribute('aria-hidden', 'true');
  strong.replaceChildren(seen, el('span', 'o-sr-only', exact));
  const finish = () => { document.removeEventListener('visibilitychange', finish); strong.textContent = exact; delete strong.dataset.exact; if (from) strong.classList.add('o6-changed'); };
  const step = at => {
    const p = Math.min(1, Math.max(0, (at - began) / length));
    if (p === 1 || !strong.isConnected) return finish();
    seen.textContent = (start + (goal - start) * (1 - (1 - p) ** 3)).toFixed(parts[2]?.length ?? 0) + parts[3];
    requestAnimationFrame(step);
  };
  step(began);
  document.addEventListener('visibilitychange', finish);
}

// ---- Lists: what stays moves to its new place, what is new comes in, what was removed closes.
export function rearrange(list, update) {
  const places = new Map([...list()].map(li => [li.dataset.id, li.getBoundingClientRect().top]));
  update();
  if (!moves() || !places.size) return;
  for (const li of list()) {
    const old = places.get(li.dataset.id), top = li.getBoundingClientRect().top, ease = { duration: 260, easing: 'cubic-bezier(.2,.7,.2,1)' };
    if (old === undefined) li.animate([{ opacity: 0, transform: 'translateY(-10px)' }, { opacity: 1, transform: 'none' }], ease);
    else if (old !== top) li.animate([{ transform: `translateY(${old - top}px)` }, { transform: 'none' }], ease);
  }
}
