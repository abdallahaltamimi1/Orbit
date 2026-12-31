// "Analyse" on the job page (Views/Recruitment/_ApplicantAnalysisDialog.cshtml). The server compares one applicant with the job by fixed rules and reports every
// step when it really begins and ends. This script only shows that, and then the finished part that the server wrote. Closing the dialog stops the work.
import { appear, lines, still } from './analysis-stream.js';

const dialog = document.getElementById('applicant-analysis');
const view = dialog.querySelector('[data-aa-view]'), status = dialog.querySelector('[data-aa-say]'), texts = dialog.dataset;
// The server often needs only a few milliseconds for a step. Each reported step stays visible for this long, so that a person can follow it.
// Only the display waits: the steps, their order and the time that is shown at the end are the real ones.
const readable = 240;
const leaving = 260;   // a little longer than the closing movement in applicant-analysis.css

class Refusal extends Error {}
let button = null, work = null;

// The shared dialog script opens the dialog; the button that was pressed says for whom.
document.addEventListener('click', event => { button = event.target.closest('[data-analyse]') ?? button; }, true);
dialog.addEventListener('orbit:open', () => start());
dialog.addEventListener('close', () => {
  work?.abort();
  setTimeout(() => { if (!dialog.open) view.replaceChildren(); }, leaving);   // nothing about the applicant stays on the page
});
dialog.addEventListener('click', event => {
  if (event.target.closest('[data-aa-again]')) start();
  const go = event.target.closest('[data-aa-go]'), all = event.target.closest('[data-aa-all]');
  if (go) visit(document.getElementById(go.dataset.aaGo));
  if (all) openAll(all);
});

async function start() {
  work?.abort();
  const mine = work = new AbortController();
  const stopped = () => mine.signal.aborted;
  dialog.querySelector('[data-aa-open]').href = `/applications/${button.dataset.analyse}`;
  view.replaceChildren(dialog.querySelector('[data-aa-work]').content.cloneNode(true));
  state('working', texts.working);
  const began = performance.now();
  try {
    const response = await fetch(`/applications/${button.dataset.analyse}/analysis`, {
      method: 'POST', signal: AbortSignal.any([mine.signal, AbortSignal.timeout(texts.seconds * 1000)]), headers: { RequestVerificationToken: dialog.querySelector('[name="__RequestVerificationToken"]').value }
    });
    if (!response.headers.get('content-type')?.includes('ndjson')) throw new Refusal(await reason(response));
    let last = null, shown = Promise.resolve();
    await lines(response, line => {
      if (line.step) shown = shown.then(() => stopped() || play(line));
      else last = line;
    });
    const took = performance.now() - began;
    await shown;
    if (!last?.html) throw new Refusal(last?.message ?? texts.failed);
    if (!stopped()) show(last.html, took);
  } catch (error) {
    if (!stopped()) fail(error instanceof Refusal ? error.message : error.name === 'TimeoutError' ? texts.timedout : texts.offline);
  }
}

async function reason(response) {
  if (response.status === 429) return texts.busy;
  if (response.status === 409) return (await response.json()).message;
  // A redirect is the sign-in page: the session ended, or the access was taken away.
  return response.redirected || response.status === 404 ? texts.gone : texts.failed;
}

function state(name, message) {
  dialog.dataset.state = name;
  dialog.setAttribute('aria-busy', String(name === 'working'));
  status.textContent = message;
}

async function play(line) {
  mark(line);
  if (line.state === 'now' && !still.matches) await new Promise(done => setTimeout(done, readable));
}

// The drawing and the list carry the same step names, so both follow one line of the server.
function mark({ step, state: now, note }) {
  for (const part of view.querySelectorAll(`[data-step="${step}"]`)) {
    part.dataset.now = now;
    if (part.matches('li')) {
      if (now === 'now') part.setAttribute('aria-current', 'step'); else part.removeAttribute('aria-current');
      if (note) part.querySelector('small').textContent = note;
      if (now === 'now') status.textContent = part.children[1].textContent;
    }
  }
}

function show(html, took) {
  const steps = view.querySelector('.aa-steps');
  view.innerHTML = html;   // written and encoded by the server
  view.querySelector('[data-aa-trail]').textContent = texts.trail.replace('{0}', (took / 1000).toFixed(1));
  view.querySelector('[data-aa-steps]').append(steps);
  state('ready', texts.ready);
  dialog.querySelector('.o-modal-b').scrollTop = 0;
  appear(view, dialog);
}

function fail(message) {
  view.replaceChildren(dialog.querySelector('[data-aa-error]').content.cloneNode(true));
  view.querySelector('[data-aa-message]').textContent = message;
  state('failed', message);
}

function visit(row) {
  row.scrollIntoView({ behavior: still.matches ? 'auto' : 'smooth', block: 'center' });
  row.focus({ preventScroll: true });
  row.classList.remove('aa-here');
  void row.offsetWidth;   // starts the highlight again when the same requirement is chosen twice
  row.classList.add('aa-here');
}

function openAll(toggle) {
  const open = toggle.getAttribute('aria-pressed') !== 'true';
  for (const proof of view.querySelectorAll('.aa-proof')) proof.open = open;
  toggle.setAttribute('aria-pressed', String(open));
  toggle.textContent = open ? toggle.dataset.hide : toggle.dataset.show;
}
