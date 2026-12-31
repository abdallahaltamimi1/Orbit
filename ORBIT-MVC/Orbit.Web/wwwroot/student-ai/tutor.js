// Interactive learning. The server leads the lesson (explain, example, question, feedback, next idea) and keeps it; this page shows the session and
// sends one action at a time. Nothing about a correct answer is known here before the server has marked the answer.
import { send, problem } from '../shared/stage-six/host.js';

const root = document.getElementById('sl-tutor');
const content = root.querySelector('[data-sl-content]');
const { session, token } = root.dataset;
const base = '/student/ai-learning/' + session;
const calm = matchMedia('(prefers-reduced-motion: reduce)');
let labels = JSON.parse(root.querySelector('[data-sl-labels]').textContent);
let view = null, busy = false, failed = null;

// ---- Small helpers ----
function el(tag, className, ...children) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  node.append(...children.filter(child => child != null));
  return node;
}
const icon = name => root.querySelector('template[data-icon="' + name + '"]').content.cloneNode(true);
const words = (key, ...values) => values.reduce((text, value, i) => text.replace('{' + i + '}', value), labels[key]);
function button(label, className, click, name) {
  const node = el('button', 'o-btn ' + className, name ? icon(name) : null, label);
  node.type = 'button';
  node.onclick = click;
  return node;
}
// A text with formulas or units comes with its encoded HTML from the server (LessonText); every other text is shown as it is.
function rich(text) {
  const html = view.html?.[text];
  if (!html) return document.createTextNode(text);
  const template = document.createElement('template');
  template.innerHTML = html;
  return template.content;
}
const paragraphs = text => view.html?.[text] ? [el('p', '', rich(text))] : text.split(/\n+/).filter(Boolean).map(line => el('p', '', line));

// ---- The parts of one idea ----
function sources(step) {
  if (!step.citations?.length) return null;
  return el('details', 'sa-citations', el('summary', '', labels.Sources + ' (' + step.citations.length + ')'),
    el('ul', '', ...step.citations.map(c => el('li', '', '[' + c.marker + '] ', el('bdi', '', c.sourceTitle), ' · ' + (c.pageStart === c.pageEnd ? c.pageStart : c.pageStart + '–' + c.pageEnd)))));
}
function feedback(step) {
  const f = step.feedback, right = f.result === 'Correct', wrong = f.result === 'Incorrect';
  const box = el('div', 'sl-feedback ' + (right ? 'is-right' : wrong ? 'is-wrong' : 'is-partly'), el('strong', '', labels['Result' + f.result]), ...paragraphs(f.explanation));
  if (f.gap && f.gap !== f.given) box.append(el('p', '', el('b', '', labels.Gap + ': '), rich(f.gap)));
  if (f.correctAnswer) box.append(el('p', '', el('b', '', labels.CorrectAnswer + ': '), el('bdi', '', rich(f.correctAnswer))));
  return box;
}
// A question with the choices or the typed answers, marked after each answer. The form is there only while the question is open.
function question(step, answers) {
  const q = step.question, last = answers.at(-1)?.feedback;
  const prompt = q.prompt.replace(/\? Why\?$/, ', and why?').replace(/؟ ولماذا؟$/, '، ولماذا؟');
  const box = el('section', 'sl-question', el('p', 'sl-question-number', labels.YourTurn), el('h3', '', rich(prompt)));
  box.dataset.state = q.open ? 'open' : last?.result === 'Correct' ? 'correct' : 'wrong';
  const form = el('form', '');
  if (q.options) {
    form.append(el('fieldset', 'sl-options', ...q.options.map(option => {
      const right = last && (last.result === 'Correct' ? option === last.given : option === last.correctAnswer), wrong = last?.result === 'Incorrect' && option === last.given;
      const input = el('input');
      Object.assign(input, { type: 'radio', name: 'answer', value: option, required: true, disabled: !q.open, checked: !!last && option === last.given });
      return el('label', 'sl-option' + (right ? ' is-right' : wrong ? ' is-wrong' : ''), input, el('span', '', rich(option)),
        right || wrong ? el('span', 'sl-mark', icon(right ? 'check' : 'x'), el('span', 'o-sr-only', labels[right ? 'CorrectAnswer' : 'GivenAnswer'])) : null);
    })));
  } else {
    for (const answer of answers) form.append(el('p', 'sl-given', labels.GivenAnswer + ': ', el('bdi', '', rich(answer.feedback.given ?? ''))));
    if (q.open) {
      const number = q.kind === 'num', input = el(number ? 'input' : 'textarea', number ? 'o-input' : 'o-textarea');
      Object.assign(input, { name: 'answer', required: true, maxLength: 500, dir: 'auto', autocomplete: 'off', placeholder: labels[number ? 'TypeNumber' : 'TypeAnswer'] });
      input.setAttribute('aria-label', labels[number ? 'TypeNumber' : 'TypeAnswer']);
      if (!number) input.rows = 2;
      form.append(input);
    }
  }
  for (const answer of answers) form.append(feedback(answer));
  if (q.open) {
    if (q.hint) form.append(el('p', 'sl-hint', icon('info'), el('span', '', el('b', '', labels.Hint + ': '), rich(q.hint))));
    const check = el('button', 'o-btn', labels.Check);
    check.type = 'submit';
    const row = el('div', 'sl-actions', check);
    if (view.allowedActions.includes('Hint')) row.append(button(labels.Hint, 'ghost sm', () => act('Hint', {}, labels.Writing), 'info'));
    form.append(row);
    form.onsubmit = event => {
      event.preventDefault();
      const text = String(new FormData(form).get('answer') ?? '').trim();
      if (text) act('Answer', { text, questionId: q.id }, labels.Checking);
    };
  }
  box.append(form);
  return box;
}
function part(step) {
  switch (step.kind) {
    case 'Explain': return el('div', 'sl-explain', ...paragraphs(step.text), sources(step));
    case 'Reteach': return el('div', 'sl-explain sl-again-text', el('h3', '', labels.ExplainDifferently), ...paragraphs(step.text), sources(step));
    case 'Example': return el('div', 'sl-example', el('h3', '', labels.Example), ...paragraphs(step.text), sources(step));
    case 'StudentQuestion': return el('p', 'sl-turn sa-question', icon('comment'), el('span', '', step.text));
    case 'TutorAnswer': case 'NotCovered': return el('div', 'sl-note', ...paragraphs(step.text), sources(step));
    default: return null;
  }
}
// The steps of one idea in order. The open question comes last, so it stays beside the answer field whatever was asked in between.
function idea(concept) {
  const steps = view.steps.filter(step => step.concept === concept.key && step.kind !== 'Summary'), parts = [], waiting = [];
  steps.forEach((step, i) => {
    if (step.kind === 'Feedback') return;
    if (step.kind === 'Question') {
      const until = steps.findIndex((other, j) => j > i && other.kind === 'Question');
      const answers = steps.slice(i + 1, until < 0 ? undefined : until).filter(other => other.kind === 'Feedback');
      const node = question(step, answers);
      node.dataset.step = answers.at(-1)?.number ?? step.number;
      (step.question.open ? waiting : parts).push(node);
      return;
    }
    const node = part(step);
    if (!node) return;
    node.dataset.step = step.number;
    parts.push(node);
    if (step.kind === 'Explain' && concept.relations?.length)
      parts.push(el('p', 'sl-relation', el('span', '', labels.Relation), ...concept.relations.map(relation => { const f = el('bdi', 'sa-formula', relation); f.dir = 'ltr'; return f; })));
  });
  return [...parts, ...waiting];
}

// ---- The page ----
function progress() {
  const done = view.concepts.filter(c => c.status === 'Done').length, total = view.concepts.length + (view.upcoming?.length ?? 0);
  const at = view.concepts.findIndex(c => c.key === view.currentConcept) + 1;
  const track = el('div', 'sl-track');
  track.setAttribute('role', 'progressbar');
  track.setAttribute('aria-label', labels.Progress);
  Object.entries({ min: 0, max: total, now: view.state === 'Completed' ? total : done }).forEach(([key, value]) => track.setAttribute('aria-value' + key, value));
  for (let i = 0; i < total; i++) track.append(el('span', view.concepts[i]?.status === 'Done' || view.state === 'Completed' ? 'is-done' : i === at - 1 ? 'is-now' : ''));
  const status = el('p', '', view.state === 'Completed' ? labels.Completed : words('IdeaOf', at, total));
  return el('div', 'sl-bar', icon('sparkles'), status, track);
}
function summary() {
  const step = view.steps.findLast(s => s.kind === 'Summary');
  const marked = view.steps.filter(s => s.kind === 'Feedback' && s.feedback.result !== 'NotAssessed'), right = marked.filter(s => s.feedback.result === 'Correct').length;
  const box = el('section', 'sl-end', el('h2', '', labels.SummaryTitle),
    el('ul', '', ...step.text.split('\n').filter(Boolean).map(line => el('li', '', rich(line)))),
    marked.length ? el('p', 'sa-muted', words('AnsweredWell', right, marked.length)) : null);
  // The final practice is made by the same address as for a written lesson, then its page opens.
  const form = el('form', 'sl-practise'), hidden = el('input'), start = el('button', 'o-btn', labels.Practise);
  Object.assign(form, { method: 'post', action: base + '/practice' });
  Object.assign(hidden, { type: 'hidden', name: '__RequestVerificationToken', value: token });
  start.type = 'submit';
  form.append(hidden, el('p', '', labels.PractiseNote), start);
  // The page is locked only after the browser has read the form: a disabled field would not be sent.
  form.onsubmit = () => { if (busy) return false; busy = true; wait(labels.PractisePreparing); setTimeout(lock); };
  const fresh = el('a', 'o-btn ghost', labels.NewLesson);
  fresh.href = '/student/ai-learning';
  box.append(form, el('div', 'sl-actions', view.allowedActions.includes('Continue') ? button(labels.KeepLearning, 'secondary', () => act('Continue', {}, labels.Writing)) : null, fresh));
  box.dataset.step = step.number;
  return box;
}
let recommendationsRequested = false;
function draw() {
  labels = view.labels ?? labels;
  document.querySelector('[data-sl-topic]').replaceChildren(el('bdi', '', view.topic));
  const concept = view.concepts.find(c => c.key === view.currentConcept), completed = view.state === 'Completed';
  const page = el('section', 'o-card sl-lesson sl-tutor');
  page.lang = view.language;
  page.dir = view.language === 'ar' ? 'rtl' : 'ltr';
  const outline = el('aside', 'sl-outline', el('h2', '', icon('book'), labels.Progress));
  // Show the actual sequence supplied by the tutor. Future prompts stay private until the server reveals them.
  const list = el('ol', 'sl-map');
  for (const [index, item] of view.concepts.entries()) {
    const active = item === concept && !completed;
    const marker = el('span', 'sl-node', item.status === 'Done' || completed ? icon('check') : String(index + 1));
    const link = el('a', '', marker, el('bdi', '', item.name));
    link.href = '#study-idea-' + index;
    if (active) link.setAttribute('aria-current', 'step');
    list.append(el('li', '', link));
  }
  outline.append(list);
  page.append(progress());
  const earlier = completed ? view.concepts : view.concepts.filter(c => c !== concept);
  const ideas = !earlier.length ? null : el('div', 'sl-earlier', ...earlier.map(c => {
    const node = el('details', '', el('summary', '', c.status === 'Done' ? icon('check') : null, c.name));
    // Drawn when it is opened: an earlier idea is read again only now and then.
    node.addEventListener('toggle', () => { if (node.open && node.children.length === 1) node.append(...idea(c)); });
    return node;
  }));
  // While learning, the ideas that are done stand above the present one. At the end the summary comes first.
  if (ideas && !completed) page.append(ideas);
  if (completed) page.append(summary(), ideas);
  else if (concept) {
    page.append(el('div', 'sl-idea', el('h2', '', concept.name), ...idea(concept)));
    const actions = el('div', 'sl-actions sl-next');
    if (view.next) actions.append(button(labels['To' + view.next], '', () => act('Continue', {}, view.next === 'Reteach' ? labels.Simplifying : labels.Writing)));
    if (view.allowedActions.includes('Practice')) actions.append(button(labels.KeepLearning, 'secondary', () => act('Practice', {}, labels.Writing)));
    if (view.allowedActions.includes('ExplainDifferently')) actions.append(button(labels.ExplainDifferently, 'ghost sm', () => act('ExplainDifferently', {}, labels.Simplifying), 'refresh'));
    if (view.allowedActions.includes('AnotherExample')) actions.append(button(labels.AnotherExample, 'ghost sm', () => act('AnotherExample', {}, labels.Writing), 'plus'));
    const answered = view.steps.findLast(s => s.concept === concept.key && s.kind === 'Feedback')?.feedback.result === 'Correct';
    if (answered && view.next && view.next !== 'Summary' && view.allowedActions.includes('Finish'))
      actions.append(button(labels.FinishNow, 'secondary', () => act('Finish', {}, labels.Writing)));
    else if (view.allowedActions.includes('Finish') && view.next !== 'Summary') actions.append(el('details', 'sl-more', el('summary', '', labels.More), button(labels.FinishNow, 'ghost sm', () => act('Finish', {}, labels.Writing))));
    page.append(actions);
    if (view.suggestion === 'BreakOrSimplerConcept') page.append(el('p', 'sa-muted', labels[view.suggestion]));
  }
  if (view.general) page.append(el('p', 'sl-sources', labels.GeneralSource));
  if (view.allowedActions.includes('Ask')) page.append(askBar());
  const sections = [...page.querySelectorAll('.sl-earlier > details')];
  for (const [index, item] of view.concepts.entries()) {
    const section = item === concept && !completed ? page.querySelector('.sl-idea') : sections.shift();
    if (!section) continue;
    section.id = 'study-idea-' + index;
    const link = list.children[index].firstChild;
    link.addEventListener('click', event => {
      event.preventDefault();
      if (section.tagName === 'DETAILS') section.open = true;
      const heading = section.querySelector('summary, h2');
      heading.tabIndex = heading.matches('summary') ? 0 : -1;
      heading.focus({ preventScroll: true });
      section.scrollIntoView({ block: 'start', behavior: calm.matches ? 'auto' : 'smooth' });
    });
  }
  if (!recommendationsRequested && view.state !== 'SourcesChanged' && view.steps.some(s => s.kind === 'Explain')) {
    recommendationsRequested = true;
    const more = document.querySelector('[data-sl-more]');
    fetch(more.dataset.slMore, { headers: { Accept: 'text/html' } })
      .then(response => response.status === 200 && !response.redirected ? response.text() : '')
      .then(html => { more.innerHTML = html; more.hidden = !html; })
      .catch(() => { /* optional resources must never block a lesson */ });
  }
  content.replaceChildren(view.concepts.length > 1 ? el('div', 'sl-reader', outline, page) : page);
}
function askBar() {
  const input = el('input', 'o-input'), go = el('button', 'o-btn icon', icon('send'));
  Object.assign(input, { name: 'question', required: true, minLength: 2, maxLength: 500, dir: 'auto', autocomplete: 'off', placeholder: labels.AskHere });
  input.setAttribute('aria-label', labels.AskHere);
  go.type = 'submit';
  go.setAttribute('aria-label', labels.Send);
  const form = el('form', 'sl-askbar', input, go);
  form.onsubmit = event => { event.preventDefault(); if (input.value.trim().length > 1) act('Ask', { text: input.value.trim() }, labels.Answering); };
  return form;
}

// ---- Sending ----
function lock() { for (const node of content.querySelectorAll('button, input, textarea')) node.disabled = true; }
function wait(text) {
  const spinner = el('span', 'sa-spinner');
  spinner.setAttribute('aria-hidden', 'true');
  const box = el('div', 'sa-loading', spinner, el('span', '', text + '. ' + labels.Wait));
  box.setAttribute('role', 'status');
  const asked = content.querySelector('.sl-end, .sl-idea');
  asked ? asked.append(box) : content.replaceChildren(el('section', 'o-card sl-lesson', box));
  box.scrollIntoView({ block: 'nearest' });
  return box;
}
// The first step that is new, or the message. The student reads on from there.
function reveal(after) {
  const fresh = [...content.querySelectorAll('[data-step]')].find(node => Number(node.dataset.step) > after);
  const target = fresh?.querySelector('.sl-feedback:last-of-type') ?? fresh;
  if (!target) return;
  target.tabIndex = -1;
  target.focus({ preventScroll: true });
  target.classList.add('is-new');
  target.scrollIntoView({ block: fresh === target && target.offsetHeight > innerHeight / 2 ? 'start' : 'center', behavior: calm.matches ? 'auto' : 'smooth' });
}
function message(text, again, label = labels.Retry) {
  const box = el('div', 'o-alert warning', el('span', '', text), again ? button(label, 'secondary sm', again) : null);
  box.setAttribute('role', 'alert');
  const place = content.querySelector('.sl-idea, .sl-end') ?? content;
  if (place === content) content.replaceChildren(el('section', 'o-card sl-lesson', box)); else place.append(box);
  box.scrollIntoView({ block: 'nearest' });
}
const reason = r => r.data?.message ?? problem(r, { Renew: root.dataset.failed, Denied: root.dataset.failed, Unknown: root.dataset.missing, Limit: labels.Wait, Failed: root.dataset.failed });

async function act(action, turn, waiting) {
  if (busy) return;
  busy = true;
  const after = view.steps.at(-1)?.number ?? 0;
  const typed = action === 'Answer' || action === 'Ask' ? turn.text : null;
  // The same action sent again keeps its id, so a lost answer is never done or charged twice.
  const same = JSON.stringify([action, turn]), turnId = failed?.same === same ? failed.turnId : crypto.randomUUID();
  const box = wait(waiting);
  lock();
  const r = await send(base + '/tutor/turn', { token, body: { turnId, action, version: view.version, ...turn } });
  busy = false;
  if (r.ok) {
    failed = null;
    view = r.data;
    draw();
    reveal(after);
    // After a wrong answer the new explanation follows by itself. The feedback stays on the page above it.
    if (action === 'Answer' && view.next === 'Reteach') act('Continue', {}, labels.Simplifying);
    return;
  }
  failed = { same, turnId };
  box.remove();
  if (r.data?.view) view = r.data.view;
  else if (r.data?.status === 'Busy') { const now = await send(base + '/tutor'); if (now.ok) view = now.data; }
  draw();
  // What the student wrote is never lost.
  if (typed) {
    const field = content.querySelector(action === 'Ask' ? '[name=question]' : '[name=answer]:not([type=radio])');
    if (field) field.value = typed;
    else for (const choice of content.querySelectorAll('[name=answer][type=radio]')) if (choice.value === typed && !choice.disabled) choice.checked = true;
  }
  if (r.data?.status === 'ConsentNeeded') message(reason(r) + ' ' + labels.Privacy, () => open(true).then(() => view && act(action, turn, waiting)), labels.Agree);
  else message(reason(r), r.data?.status !== 'Busy' && (r.data?.retry || r.status === 0) ? () => act(action, turn, waiting) : null);
}

// The first step of a new session, or the agreement for a session that has none yet.
async function open(agreed) {
  if (busy) return;
  busy = true;
  if (!view) wait(labels.Opening);
  const r = await send(base + '/tutor/open', { token, body: { experimental: agreed } });
  busy = false;
  if (r.ok) { view = r.data; draw(); reveal(0); return; }
  if (r.data?.status === 'ConsentNeeded') return message(reason(r) + ' ' + labels.Privacy, () => open(true), labels.Agree);
  message(reason(r), r.data?.retry || r.status === 0 ? () => open(agreed) : null);
}
async function start() {
  const r = await send(base + '/tutor');
  if (r.status === 404) return open(false);
  if (!r.ok) return message(reason(r), start);
  view = r.data;
  draw();
  if (view.state === 'SourcesChanged') return message(labels.SourcesChanged);
  // A session that is continued opens at what the student has to do next.
  const next = content.querySelector('.sl-question[data-state=open], .sl-next');
  if (view.steps.length > 3) next?.scrollIntoView({ block: 'center' });
  if (view.next === 'Reteach') act('Continue', {}, labels.Simplifying);
}
start();
