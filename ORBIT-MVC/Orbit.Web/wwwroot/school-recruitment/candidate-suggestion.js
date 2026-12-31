// Comparison is a read-only stream. Switching views and opening a profile reuse the same response.
import { lines } from './analysis-stream.js';

const dialog = document.getElementById('candidate-suggestion');
const view = dialog.querySelector('[data-cs-view]'), status = dialog.querySelector('[data-cs-say]'), texts = dialog.dataset;
const copy = name => dialog.querySelector(`[data-cs-${name}]`).content.cloneNode(true);
const historyPanel = dialog.querySelector('#cs-history');
const toggle = dialog.querySelector('[data-cs-toggle]');
const count = dialog.querySelector('[data-cs-count]');
const total = dialog.querySelector('[data-cs-total]');
const duration = dialog.querySelector('[data-cs-duration]');
class Refusal extends Error {}
let work = null;

dialog.addEventListener('orbit:open', event => { if (event.target === dialog) start(); });
dialog.addEventListener('close', () => {
  work?.abort();
  view.replaceChildren();
  resetHeader();
  status.textContent = '';
});
// Escape dismisses a visible status tooltip before closing the dialog.
dialog.addEventListener('keydown', event => {
  if (event.key !== 'Escape') return;
  const tip = view.querySelector('.cs-finding:not([open]) > summary:is(:focus-visible, :hover):not(.cs-dismiss)');
  if (!tip) return;
  event.preventDefault();
  tip.classList.add('cs-dismiss');
});
for (const type of ['focusin', 'pointerover']) {
  dialog.addEventListener(type, event => event.target.closest('.cs-dismiss')?.classList.remove('cs-dismiss'));
}
dialog.addEventListener('click', event => {
  const target = event.target;
  if (target.closest('[data-cs-again]')) start();
  if (target.closest('[data-cs-stop]')) { work?.abort(); end('stopped', texts.stopped); }
  if (target.closest('[data-cs-toggle]')) {
    historyPanel.hidden = !historyPanel.hidden;
    toggle.setAttribute('aria-expanded', String(!historyPanel.hidden));
    if (!historyPanel.hidden) dialog.querySelector('.o-modal-b').scrollTop = 0;
  }
  const mode = target.closest('[data-cs-mode]');
  if (mode && mode.getAttribute('aria-pressed') !== 'true') {
    switchTo(mode.getAttribute('aria-controls'));
    mode.closest('.cs-toolbar').scrollIntoView({ block: 'nearest' });
  }
  const inspect = target.closest('[data-cs-profile]');
  if (inspect) {
    switchTo('cs-profiles');
    const profile = document.getElementById(inspect.dataset.csProfile);
    profile.open = true;
    profile.querySelector('summary').focus({ preventScroll: true });
    profile.scrollIntoView({ block: 'start' });
  }
});

function switchTo(id) {
  for (const button of view.querySelectorAll('[data-cs-mode]')) {
    const panel = document.getElementById(button.getAttribute('aria-controls'));
    panel.hidden = panel.id !== id;
    button.setAttribute('aria-pressed', String(!panel.hidden));
  }
  view.querySelector('[data-cs-hint]').hidden = id !== 'cs-matrix';
}

function resetHeader() {
  count.textContent = total.textContent = '—';
  duration.querySelector('bdi').textContent = '';
  duration.hidden = historyPanel.hidden = true;
  historyPanel.replaceChildren();
  toggle.setAttribute('aria-expanded', 'false');
}

async function start() {
  work?.abort();
  const mine = work = new AbortController();
  const gone = () => mine.signal.aborted;
  resetHeader();
  view.replaceChildren(copy('work'));
  dialog.querySelector('.o-modal-b').scrollTop = 0;
  state('working', texts.working);
  if (!dialog.contains(document.activeElement)) dialog.querySelector('[data-cs-stop]').focus();
  const began = performance.now();
  try {
    const response = await fetch(texts.url, {
      method: 'POST', signal: AbortSignal.any([mine.signal, AbortSignal.timeout(texts.seconds * 1000)]),
      headers: { RequestVerificationToken: dialog.querySelector('[name="__RequestVerificationToken"]').value }
    });
    if (!response.headers.get('content-type')?.includes('ndjson')) throw new Refusal(await reason(response));
    let last = null;
    await lines(response, line => {
      if (gone()) return;
      if (line.step) stage(line);
      else if (line.person) person(line);
      else last = line;
    });
    if (gone()) return;
    if (!last?.html) throw new Refusal(last?.message ?? texts.failed);
    show(last.html, performance.now() - began);
  } catch (error) {
    if (gone()) return;
    const late = error.name === 'TimeoutError' || error.message === texts.timedout;
    end(late ? 'timedout' : 'failed', late ? texts.timedout : error instanceof Refusal ? error.message : texts.offline);
  }
}

async function reason(response) {
  if (response.status === 429) return texts.busy;
  if (response.status === 409) return (await response.json()).message;
  return response.redirected || response.status === 404 ? texts.gone : texts.failed;
}

function state(name, message) {
  dialog.dataset.state = name;
  view.setAttribute('aria-busy', String(name === 'working'));
  status.textContent = message;
}

// Advance only when a stage is resolved. A skipped stage keeps its server note and dashed marker.
function stage({ step, state: now, note, needs }) {
  const item = view.querySelector(`[data-step="${step}"]`);
  item.dataset.now = now;
  if (now === 'now') {
    item.setAttribute('aria-current', 'step');
    status.textContent = item.children[1].textContent;
    view.querySelector('[data-cs-current]').textContent = status.textContent;
  } else item.removeAttribute('aria-current');
  if (note != null) item.querySelector('small').textContent = note;
  if (needs) total.textContent = needs.length;
  const resolved = view.querySelectorAll('[data-step]:is([data-now="done"], [data-now="skipped"])').length;
  const bar = view.querySelector('[data-cs-bar]');
  bar.parentElement.setAttribute('aria-valuenow', resolved);
  bar.style.transform = `scaleX(${resolved / bar.parentElement.getAttribute('aria-valuemax')})`;
}

function person({ person: id, name, state: now, note, records, cells }) {
  const list = view.querySelector('[data-cs-people]');
  let row = list.querySelector(`[data-person="${id}"]`);
  if (!row) {
    list.append(copy('person'));
    row = list.lastElementChild;
    row.dataset.person = id;
    count.textContent = list.childElementCount;
    row.querySelector('bdi').textContent = name;
    row.querySelector('.o-avatar').textContent = [...name.trim()][0]?.toUpperCase() ?? '?';
  }
  row.dataset.now = now;
  row.querySelector('small').textContent = note ?? (now === 'reading' || now === 'ai' ? texts[now] : '');
  if (records != null) row.querySelector('.cs-records').textContent = texts.records.replace('{0}', records);
  if (!cells) return;
  const badges = row.querySelector('.cs-cells');
  cells.forEach((value, at) => {
    if (!badges.children[at]) badges.append(copy('cell'));
    const badge = badges.children[at];
    if (badge.dataset.cell !== value) badge.dataset.cell = value;
  });
}

function show(html, took) {
  const stages = view.querySelector('.cs-stages');
  const stopFocused = document.activeElement?.matches('[data-cs-stop]');
  historyPanel.append(stages);
  view.innerHTML = html; // Only the encoded Razor partial from the authenticated endpoint.
  const result = view.querySelector('.cs-result');
  // Stable column widths keep the other applicants in place while evidence opens.
  result.style.setProperty('--applicants', result.dataset.count);
  count.textContent = result.dataset.count;
  total.textContent = result.dataset.total;
  duration.querySelector('bdi').textContent = texts.time.replace('{0}', (took / 1000).toFixed(2));
  duration.hidden = false;
  state('ready', texts.ready + ' ' + view.querySelector('#cs-chosen, #cs-none').textContent);
  dialog.querySelector('.o-modal-b').scrollTop = 0;
  if (stopFocused) toggle.focus({ preventScroll: true });
}

function end(kind, message) {
  const restoreFocus = kind === 'stopped' || document.activeElement?.matches('[data-cs-stop]');
  resetHeader();
  view.replaceChildren(copy('end'));
  view.firstElementChild.dataset.end = kind;
  view.querySelector('[data-cs-end-title]').textContent = texts[kind + 'Title'];
  view.querySelector('[data-cs-end-text]').textContent = message;
  state(kind, `${texts[kind + 'Title']}. ${message}`);
  if (restoreFocus) view.querySelector('[data-cs-again]').focus();
}
