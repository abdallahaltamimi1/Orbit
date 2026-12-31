// "AI Reports" of the school manager, the teacher and the platform admin: they write what a report should show, and ORBIT answers with a finished report. This file only draws: understanding the
// request, access, figures and checks are the server's. The answer comes as one JSON object per line: each step when it really begins, then one ending.
// How things move is in smart-motion.js.
import { el, box, title, button, field, details, keep, link, filters, table, kpi, figures, fileButton, worthDrawing, chartOrTable } from './report.js';
import { mounts, send, problem, choose } from './host.js';
import { notice } from './learning.js';
import { blend, icon, moves, numbers, pipeline, present, rearrange } from './smart-motion.js';

// What each role is offered. The empty role is the school manager.
const suggestions = {
  '': ['Engaged', 'FollowUp', 'Submissions', 'Teachers', 'Compare', 'Monthly', 'Assessments', 'Summary'],
  Teacher: ['Engaged', 'FollowUp', 'Submissions', 'Missing', 'Compare', 'Monthly', 'Assessments', 'Summary'],
  Admin: ['Schools', 'Users', 'Subscriptions', 'Revenue', 'Activity', 'AiUsage', 'Growth', 'Summary']
};
const changes = {
  '': ['Previous', 'Missing', 'ByTeacher', 'TopLow', 'Grades'],
  Teacher: ['Previous', 'Missing', 'BySubject', 'TopLow', 'Grades'],
  Admin: ['Previous', 'Days', 'Activity', 'Subscriptions', 'AiUsage']
};
// Suggestions without a drawing of their own use one that fits.
const drawing = { Missing: 'Understanding', Schools: 'Compare', Users: 'Engaged', Subscriptions: 'Submissions', Revenue: 'Calculating', Activity: 'Teachers', AiUsage: 'Assessments', Growth: 'Monthly' };
const firstRows = 10, firstReports = 8;
// What a report shows before anything is opened. Everything else is in its details.
const mostFigures = 4, mostFindings = 3, mostAdvice = 2;

// Reads an answer of one JSON object per line and hands over each line as soon as it is complete. The network may cut a line, or a letter, in two.
async function lines(response, each) {
  const reader = response.body.getReader(), decoder = new TextDecoder();
  let rest = '';
  for (;;) {
    const { done, value } = await reader.read();
    rest += decoder.decode(value, { stream: !done });
    const parts = rest.split('\n');
    rest = done ? '' : parts.pop();
    for (const part of parts) if (part.trim()) each(JSON.parse(part));
    if (done) return;
  }
}

for (const mount of mounts('smart-reports')) start(mount);

async function start({ content, t, token, data }) {
  const root = data.root + '/ai', role = data.role, admin = role === 'Admin';
  if (admin && document.querySelector('.ar-hub')) t.analytics = await import('../../admin/analytics.js');
  // Words of a role stand in for the common ones: SmartTeacherHeading for SmartHeading.
  if (role) t = { ...t, ...Object.fromEntries(Object.keys(t).filter(k => k.startsWith('Smart' + role)).map(k => ['Smart' + k.slice(5 + role.length), t[k]])) };
  const moment = at => new Intl.DateTimeFormat(document.documentElement.lang + '-u-ca-gregory-nu-latn', { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(at));
  let chosen = new URLSearchParams(data.school ? { school: data.school } : {}), semester = '', working = null, open = null, everything = false;

  // ---- The parts of the page. They stay in place, so typing is never interrupted.
  const text = el('textarea'); text.rows = 3; text.maxLength = 600; text.placeholder = t.SmartPlaceholder; text.dir = 'auto';
  const wrong = el('p', 'o6-over'); wrong.hidden = true; wrong.id = 'smart-wrong'; wrong.setAttribute('role', 'alert');
  const go = button(t.SmartGenerate, () => ask(), true), lists = el('div'), choices = keep(details(t.SmartFilters, el('small', '', t.SmartFiltersHint), lists), 'filters');
  choices.className = 'o6-optional';
  const progress = el('div', 'o6-slot'), result = el('div', 'o6-slot'), recent = el('div', 'o6-slot'), said = el('p', 'o-sr-only');
  said.setAttribute('role', 'status'); progress.className += ' o6-progress'; result.className += ' o6-result';
  progress.setAttribute('aria-live', 'polite');
  const request = field(t.SmartRequest, text);
  text.setAttribute('aria-describedby', wrong.id);
  text.oninput = () => { invalid(''); };
  text.onkeydown = e => { if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) { e.preventDefault(); ask(); } };
  if (t.analytics) go.prepend(icon('Analyzing'));
  content.replaceChildren(el('section', 'o6 o6-report o6-smart',
    ...composer(),
    progress, result, recent, said));

  function composer() {
    const header = el('header', 'o6-head', el('div', '', el(t.analytics ? 'h2' : 'h1', '', t.SmartHeading), el('p', '', t.SmartDescription)));
    const hint = el('small', '', t.SmartSuggestions), ideas = el('div', 'o6-ideas', ...suggestions[role].map(idea));
    const actions = el('div', 'o6-actions', go, el('small', '', data.mayWrite ? t.SmartBased : t.SmartBased + ' ' + t.SmartTextOff));
    if (!t.analytics) return [header, box(request, wrong, hint, ideas, choices, actions)];
    return [el('div', 'ar-compose', box(header, request, wrong, choices, actions), box(hint, ideas))];
  }

  function chip(label, click) { const b = button(label, click); b.className = 'o-chip'; return b; }
  // A suggestion fills the request, which can still be changed. The light on the text shows where it went.
  function idea(name, i) {
    const b = button('', () => {
      text.value = t['SmartSuggest' + name + 'Text']; invalid(''); text.focus();
      text.classList.remove('o6-filled'); void text.offsetWidth; text.classList.add('o6-filled');
    });
    b.className = 'o6-idea'; b.style.setProperty('--n', i); b.append(icon(drawing[name] ?? name), el('span', '', t['SmartSuggest' + name]));
    return b;
  }
  function invalid(message) { wrong.textContent = message; wrong.hidden = !message; text.setAttribute('aria-invalid', String(!!message)); }

  // ---- Optional filters. The server sends the lists, and each list offers only what fits the choices above it.
  async function drawFilters() {
    const r = await send(root + '/filters?' + chosen);
    if (!r.ok) return lists.replaceChildren(notice(problem(r, t), r.status === 403 ? null : t.Retry, drawFilters));
    // A choice that no longer exists below a new one is dropped here, as in the lists.
    for (const f of r.data) if (f.value && f.options?.length && !f.options.some(o => o.value === f.value)) chosen.delete(f.name);
    const change = (name, value) => { choose(chosen, name, value); drawFilters(); };
    const row = filters(r.data, t, change), term = el('select');
    term.add(new Option(t.All, '')); term.add(new Option(t.SmartFirst, '1')); term.add(new Option(t.SmartSecond, '2'));
    term.value = semester; term.onchange = () => { semester = term.value; count(); };
    if (!admin) row.append(field(t.SmartSemester, term));   // the platform has no semesters
    const focus = t.analytics && lists.contains(document.activeElement) && document.activeElement.dataset.focus;
    lists.replaceChildren(row, button(t.Clear, () => { chosen = new URLSearchParams(data.school ? { school: data.school } : {}); semester = ''; drawFilters(); }));
    if (focus) row.querySelectorAll('[data-focus]').forEach(control => {
      if (!control.hidden && control.dataset.focus === focus) control.focus({ preventScroll: true });
    });
    count();
  }
  function count() {
    const used = [...chosen.keys()].filter(name => admin || name !== 'school').length + (semester ? 1 : 0);
    choices.querySelector('summary').textContent = t.SmartFilters + (used ? ' · ' + used : '');
  }

  // ---- A request, from the form or as a change of the open report
  function ask() {
    const words = text.value.trim();
    if (words.length < 3) { invalid(t.SmartTooShort); return text.focus(); }
    const body = { text: words };
    for (const [name, value] of chosen) if (value) body[name] = value;
    if (semester) body.semester = Number(semester);
    run(root + '/create', body);
  }

  async function run(url, body) {
    if (working) return;
    const mine = working = new AbortController();
    busy(true);
    const work = pipeline(t, () => mine.abort());
    progress.replaceChildren(work.box);
    work.stop.focus({ preventScroll: true });
    progress.scrollIntoView({ block: 'nearest', behavior: moves() ? 'smooth' : 'auto' });
    let ending = null, status = 0, error = null;
    try {
      const r = await fetch(url, { method: 'POST', cache: 'no-store', signal: mine.signal, headers: { 'Content-Type': 'application/json', Accept: 'application/x-ndjson, application/json', RequestVerificationToken: token }, body: JSON.stringify(body ?? {}) });
      status = r.status;
      if (r.ok && r.headers.get('content-type')?.includes('ndjson')) await lines(r, line => line.kind === 'Stage' ? work.reach(line) : ending = line);
      else { if (r.ok) status = 403; error = r.headers.get('content-type')?.includes('json') ? await r.json() : null; }
    } catch (failure) {
      if (failure.name === 'AbortError') { work.end(); finish(mine); blend(() => progress.replaceChildren(notice(t.SmartCancelled))); return go.focus(); }
    }
    work.end();
    finish(mine);
    if (!ending) return progress.replaceChildren(notice(status === 200 ? t.Failed : problem({ status, data: error }, t), t.Retry, () => run(url, body)));
    if (ending.kind === 'Report') {
      // A change of the open report starts from its numbers, so the reader sees what became different.
      const before = open && (body?.refines === open || url.includes(open)) ? numbers(result) : null;
      const drawn = blend(() => {
        progress.replaceChildren(...(ending.report.reused ? [] : [work.trail()]));
        show(ending.report, ending.report.reused ? t.SmartReused : '', before);
      });
      await drawn;
      return history();
    }
    if (ending.kind === 'Clarify') return question(ending.clarification, url, body);
    const card = notice(ending.message, ending.kind === 'Failed' ? t.Retry : null, () => run(url, body));
    if (ending.url) card.append(link(t.Open, ending.url));
    progress.replaceChildren(card);
  }
  function finish(mine) { if (working === mine) { working = null; busy(false); } }
  function busy(on) { content.firstElementChild.setAttribute('aria-busy', String(on)); for (const b of content.querySelectorAll('button')) if (!progress.contains(b)) b.disabled = on; }

  // One question at a time. The answer goes back with the same request, so nothing is written twice.
  function question(q, url, body) {
    const card = box(title(q.question), el('div', 'o6-actions', ...q.options.map(o => button(o.label, () => run(url, { ...body, answers: { ...body.answers, [q.key]: o.value } })))));
    progress.replaceChildren(card);
    card.querySelector('button')?.focus();
  }

  // ---- The finished report
  function show(r, message, before) {
    if (t.analytics) t.reportLanguage = r.arabic ? 'ar' : 'en';
    open = r.id;
    const url = new URL(location.href); url.searchParams.set('report', r.id); window.history.replaceState(null, '', url);
    const name = title(r.title); name.tabIndex = -1;
    const line = (label, value) => el('span', '', el('b', '', label), ' ', value);
    const n = r.narrative, files = el('div', 'o6-actions', ...both(r), button(t.SmartUpdate, () => run(root + '/' + r.id + '/again')));
    const change = el('input'); change.type = 'text'; change.maxLength = 600; change.placeholder = t.SmartChangePlaceholder; change.dir = 'auto';
    const apply = words => { if (words.trim().length >= 3) run(root + '/create', { text: words.trim(), refines: r.id }); else change.focus(); };
    change.onkeydown = e => { if (e.key === 'Enter') { e.preventDefault(); apply(change.value); } };
    // A name in the other language is kept apart, so that a number beside it is not turned around: "أ (87.5%)" and not "أ (%87.5)".
    const names = [...new Set(r.tables.flatMap(v => v.rows.map(row => row.values[v.columns[0]?.key])).filter(n => typeof n === 'string' && n.length > 1))].sort((a, b) => b.length - a.length);
    const words = s => { const n = names.find(x => s.includes(x)); if (!n) return [s]; const at = s.indexOf(n); return [...words(s.slice(0, at)), el('bdi', '', n), ...words(s.slice(at + n.length))]; };
    const points = (heading, items, sources = false) => items.length ? el('div', '', title(heading), el('ul', 'o6-points', ...items.map(s => el('li', '', ...words(s.text), sources && s.evidence.length ? el('small', '', t.SmartEvidence + ' ' + s.evidence.join(' · ')) : null)))) : null;
    // What needs a look has a place among the first findings.
    const first = [...n.findings.slice(0, mostFindings - (n.attention.length ? 1 : 0)), ...n.attention.slice(0, 1)], advice = n.recommendations.slice(0, mostAdvice);
    const essential = essentials(r), views = leading(r), later = r.tables.filter(v => !views.includes(v));
    const others = r.tables.flatMap(v => v.charts.filter(c => c !== drawable(v) && c.id !== v.id + '-chart'));   // a chart of the same numbers adds nothing to its table
    // The reader is told when a written text was expected and did not come.
    const note = n.message && !['Written', 'Off', 'NoData'].includes(n.writing) ? el('small', '', n.message) : null;
    const view = el('article', 'o6-slot',
      message ? notice(message) : null,
      // What was asked and is not in the report comes before the report. Older saved reports do not have the list.
      ...(r.missing ?? []).map(text => notice(text)),
      box(el('div', 'o6-head', el('div', '', name, el('small', '', r.school + ' · ' + moment(r.generatedAt))), files),
        el('p', 'o6-prose', ...words(n.summary)), el('div', 'o6-actions', el('span', 'o-badge ' + (n.writing === 'Written' ? 'ai' : 'info'), n.writing === 'Written' ? t.SmartWritten : t.SmartAutomatic), note)),
      essential.length ? el('div', 'o6-metrics', ...essential.map(f => kpi(f, t))) : null,
      ...views.map(rows),
      first.length || advice.length ? el('section', 'o-card o6-card o6-insight', points(t.SmartFindings, first), points(t.SmartRecommendations, advice)) : null,
      box(el('div', 'o6-refine', field(t.SmartChange, change), button(t.SmartApply, () => apply(change.value))), el('div', 'o6-suggest', ...changes[role].map(c => chip(t['SmartChange' + c], () => apply(t['SmartChange' + c]))))),
      // Nothing is lost: the other figures and tables, the whole text with what it rests on, and how it was calculated.
      details(t.Details, el('div', 'o6-slot',
        r.facts.length > essential.length ? details(t.AllFigures, ...figures(r.facts, [], t)) : null,
        ...later.map(v => details(v.title + ' · ' + v.total, rows(v))),
        others.length ? details(others.map(c => c.title).join(' · '), ...figures([], others, t)) : null,
        details(t.SmartFindings + ' · ' + t.SmartRecommendations, points(t.SmartFindings, n.findings, true), points(t.SmartPatterns, n.patterns, true), points(t.SmartAttention, n.attention, true), points(t.SmartRecommendations, n.recommendations, true)),
        details(t.SmartDefinitions, el('div', 'o6-facts', line(t.SmartRequest, r.request), line(t.SmartPeriod, r.period), ...r.filters.map(f => line(f.label, f.value)), line(t.SmartCoverage, r.coverage)),
          ...r.definitions.map(d => el('p', '', el('b', '', d.label + ': '), d.value)), el('p', '', el('b', '', t.Sources + ': '), r.sources.join(' · '))),
        details(t.SmartLimits, el('ul', 'o6-points', ...r.limitations.map(s => el('li', '', s)), n.message && !note ? el('li', '', n.message) : null)))));
    // A report can be in the other language than the page.
    view.lang = r.arabic ? 'ar' : 'en'; view.dir = r.arabic ? 'rtl' : 'ltr';
    result.replaceChildren(view);
    if (t.analytics) t.analytics.reveal(view, before);
    else present(view, before);
    name.focus();
  }

  // The few figures that answer the request: what the tables measure first. A report of several parts gives the first figure of each part.
  function essentials(r) {
    const part = f => f.key.includes(':') ? f.key.split(':')[0] : '', any = r.facts.some(f => f.value);
    // Zero can be the answer to a request. Among the many counts of the platform it only takes the place of another figure.
    const known = r.facts.filter(f => f.value != null && (f.value !== 0 || !any || !part(f))), parts = [...new Set(known.map(part))];
    const context = f => ['students', 'submissions', 'comments'].includes(f.key), order = r.tables.map(v => v.measure);
    const rank = f => context(f) ? 99 : order.includes(f.key) ? order.indexOf(f.key) : 50;
    const queues = parts.map(p => known.filter(f => part(f) === p).sort((a, b) => rank(a) - rank(b))), chosen = [];
    while (chosen.length < mostFigures && queues.some(q => q.length)) for (const q of queues) if (q.length && chosen.length < mostFigures) chosen.push(q.shift());
    // "Users and accounts: Students" is "Students", unless two parts have a figure of that name.
    const short = f => part(f) ? f.label.slice(f.label.indexOf(': ') + 2) : f.label, once = f => chosen.filter(x => short(x) === short(f)).length === 1;
    return chosen.map(f => once(f) ? { ...f, label: short(f) } : f);
  }
  const drawable = v => v.charts.find(worthDrawing);
  // One view answers the request. A second one is shown only in a report of two parts, when it measures something else or the request names it, such as "by subject".
  function leading(r) {
    const filled = v => v.measure ? v.rows.filter(row => row.values[v.measure] != null).length : v.rows.length;
    // One value alone is already a figure above, except in a list of people.
    const fit = r.tables.filter(v => drawable(v) || filled(v) > 1 || v.rows.length && v.columns[0].kind === 'Person');
    const named = v => r.request.toLowerCase().includes(v.columns[0].label.toLowerCase());
    // A report that AI planned has its main answer in the first table.
    const main = (r.planned ? fit[0] : fit.find(named)) ?? fit.find(drawable) ?? fit[0], second = r.tables.length === 2 && fit.find(v => v !== main && (v.measure !== main.measure || named(v)));
    return [main, second].filter(Boolean);
  }

  const number = (v, kind) => v == null ? '—' : kind === 'Percent' ? v + '%' : String(v);
  function rows(v) {
    const name = v.title + (v.total > v.rows.length ? ' · ' + v.rows.length + ' / ' + v.total : ''), content = el('div', 'o6-slot'), drawn = drawable(v);
    const line = row => v.columns.map((c, i) => {
      const a = row.values, count = a[c.key] != null && c.countColumn && c.totalColumn ? ' (' + number(a[c.countColumn]) + ' / ' + number(a[c.totalColumn]) + ')' : '';
      return i === 0 && row.url ? link(number(a[c.key], c.kind), row.url) : number(a[c.key], c.kind) + count;
    });
    const draw = all => {
      const shown = all ? v.rows : v.rows.slice(0, firstRows);
      content.replaceChildren(v.rows.length ? table(v.columns.map(c => c.label), shown.map(line)) : el('p', '', t.Empty),
        ...(shown.length < v.rows.length ? [button(t.SmartAllRows + ' · ' + v.rows.length, () => draw(true))] : []), ...v.notes.map(s => el('small', '', s)));
    };
    draw(false);
    return drawn ? chartOrTable(drawn, content, name, t, drawn.id === v.id + '-chart') : box(title(name), content);
  }

  const both = r => [['PDF', 'pdf'], ['Excel', 'xlsx']].map(([name, kind]) => { const b = fileButton(name, () => download(r, kind, b)); return b; });
  // The button itself shows the work: a turning ring until the file has really arrived, then a tick.
  async function download(r, kind, b) {
    if (b?.getAttribute('aria-busy') === 'true') return;
    b?.setAttribute('aria-busy', 'true'); b?.classList.remove('ready'); said.textContent = t.Exporting;
    let failure = { status: 0 };
    try {
      const file = await fetch(root + '/' + r.id + '/export.' + kind, { cache: 'no-store' });
      const type = file.headers.get('content-type') ?? '';
      if (file.ok && !type.includes('html')) {
        const a = el('a'); a.href = URL.createObjectURL(await file.blob());
        a.download = /filename="?([^";]+)/.exec(file.headers.get('content-disposition') ?? '')?.[1] ?? 'orbit-ai-report.' + kind;
        a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 60000);
        said.textContent = t.SmartDownloaded;
        if (b) { b.classList.add('ready'); setTimeout(() => b.classList.remove('ready'), 2600); }
        return b?.removeAttribute('aria-busy');
      }
      failure = { status: file.ok ? 403 : file.status, data: type.includes('json') ? await file.json() : null };
    } catch { /* no connection: status 0 */ }
    b?.removeAttribute('aria-busy'); said.textContent = '';
    // A PDF that could not be made still leaves the Excel file.
    progress.replaceChildren(failure.status === 404 ? notice(t.SmartGone) : notice(problem(failure, t), kind === 'pdf' ? 'Excel' : t.Retry, () => download(r, 'xlsx')));
    progress.scrollIntoView({ block: 'nearest' });
  }

  // ---- Recent reports: copies as they were made, kept for the time that the server says
  async function history() {
    const r = await send(root + '/history');
    recent.querySelector('.o6-missed')?.remove();
    if (!r.ok) {
      // The reports are still kept. A list that could not be refreshed stays on the page, with a way to try again.
      const missed = notice(problem(r, t), t.Retry, history);
      missed.classList.add('o6-missed');
      return recent.append(missed);
    }
    if (!r.data.items.length) return recent.replaceChildren();
    const { items, permanent, retentionDays } = r.data, shown = everything ? items : items.slice(0, firstReports);
    const note = permanent ? t.SmartRecentNote.replace('{0}', retentionDays) : t.SmartRecentTemporary;
    // The first time it is open when there is no report on the page. After that it stays as the reader left it.
    const old = recent.querySelector('details'), list = () => recent.querySelectorAll('.o6-recent > li');
    rearrange(list, () => {
      const card = keep(details(t.SmartRecent + ' · ' + items.length, el('small', '', note), el('ul', 'o6-recent', ...shown.map(item => entry(item, permanent))),
        ...(shown.length < items.length ? [button(t.SmartRecentAll + ' · ' + items.length, () => { everything = true; history(); })] : [])), 'recent');
      card.open = old ? old.open : !open && !new URLSearchParams(location.search).get('report');
      recent.replaceChildren(card);
    });
  }
  function entry(item, permanent) {
    const remove = button(t.SmartDelete, async () => {
      // The second press deletes, so one slip does not.
      if (!remove.dataset.sure) { remove.dataset.sure = '1'; remove.textContent = t.SmartDeleteSure; return; }
      const done = await send(root + '/' + item.id + '/delete', { token, body: {} });
      if (!done.ok && done.status !== 404) return progress.replaceChildren(notice(problem(done, t)));
      if (open === item.id) blend(() => { open = null; result.replaceChildren(); progress.replaceChildren(); forget(); });
      said.textContent = t.SmartDeleted;
      const next = li.nextElementSibling ?? li.previousElementSibling, id = next?.dataset.id;
      // The row closes after the server has deleted it, never before.
      if (moves()) await li.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: 'translateX(' + (document.documentElement.dir === 'rtl' ? '' : '-') + '1.5rem)' }], { duration: 180, easing: 'ease-in', fill: 'forwards' }).finished;
      await history();
      (id ? recent.querySelector('[data-id="' + id + '"] button') : text)?.focus({ preventScroll: true });
    });
    remove.onblur = () => { delete remove.dataset.sure; remove.textContent = t.SmartDelete; };
    const name = el('div', '', el('b', '', item.title), el('small', '', moment(item.generatedAt) + ' · ', el('bdi', '', item.request)));
    const tags = el('div', 'o6-tags');
    if (item.id === open) tags.append(el('span', 'o-badge info', t.SmartOpened));
    if (item.temporary && permanent) tags.append(el('span', 'o-badge warning', t.SmartTemporary));
    if (tags.children.length) name.append(tags);
    const li = el('li', '', name, el('div', 'o6-actions', button(t.Open, () => reopen(item.id)), ...both(item), button(t.SmartUpdate, () => run(root + '/' + item.id + '/again')), remove));
    li.dataset.id = item.id;
    if (item.id === open) li.setAttribute('aria-current', 'true');
    return li;
  }
  function forget() { const url = new URL(location.href); url.searchParams.delete('report'); window.history.replaceState(null, '', url); }
  async function reopen(id) {
    const r = await send(root + '/' + id);
    if (r.ok) {
      await blend(() => { progress.replaceChildren(); show(r.data, t.SmartSaved.replace('{0}', () => moment(r.data.generatedAt))); });
      result.scrollIntoView({ block: 'start', behavior: moves() ? 'smooth' : 'auto' });
      return history();
    }
    forget();
    progress.replaceChildren(notice(r.status === 404 ? t.SmartGone : problem(r, t)));
  }

  drawFilters(); history();
  const wanted = new URLSearchParams(location.search).get('report');
  if (wanted) reopen(wanted);
}
