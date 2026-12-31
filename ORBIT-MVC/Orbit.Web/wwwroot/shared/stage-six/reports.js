// Connects the report pages of the school, the teacher and the platform admin. The address holds every choice, so refresh, back and sharing work.
import { el, report } from './report.js';
import { notice } from './learning.js';
import { mounts, send, problem, swap, choose, opened } from './host.js';

for (const { content, t, data } of mounts('reports')) data.embedded ? open(content, t, data) : library(content, t, data);

// The reports page. The list gives the choices of the type, and the report of this role is open from the start.
async function library(content, t, data) {
  if (data.root === '/admin/reports' && document.querySelector('.ar-hub')) t.analytics = await import('../../admin/analytics.js');
  swap(content, el('section', 'o6', notice(t.Loading)));
  const school = new URLSearchParams(location.search).get('school');
  const r = await send(data.root + '/list' + (school ? '?school=' + encodeURIComponent(school) : ''));
  if (!r.ok) return swap(content, el('section', 'o6', notice(problem(r, t), r.status === 0 ? t.Retry : null, () => library(content, t, data))));
  open(content, t, { ...data, list: r.data });
}

// embedded: the report is a part of another page (Academic Monitoring). names: what that page calls the filters in its address. fixed: the page's own values there.
// list: the reports of this role. start: the one to open when the address names none.
function open(content, t, { root, key, school, embedded = false, names = {}, fixed = {}, list = [], start }) {
  // The address names the report. /reports itself opens the first one.
  const named = () => embedded ? key : list.find(r => location.pathname.toLowerCase().endsWith('/reports/' + r.key))?.key ?? (location.pathname.toLowerCase().replace(/\/$/, '') === root ? list.find(r => r.key === start)?.key ?? list[0]?.key : key);
  const inner = name => Object.keys(names).find(n => names[n].toLowerCase() === name.toLowerCase()) ?? name;
  function read() {
    const found = new URLSearchParams();
    for (const [name, value] of new URLSearchParams(location.search)) if (value && !(name in fixed)) found.set(inner(name), value);
    if (school) found.set('school', school);
    return found;
  }
  const address = () => new URLSearchParams([...Object.entries(fixed), ...[...params].filter(([name]) => !(school && name === 'school')).map(([name, value]) => [names[name] ?? name, value])]);
  let params = read(), view = null, latest = 0;
  key = named();
  const url = kind => root + '/' + encodeURIComponent(key) + '/' + kind + '?' + params;

  function draw(...messages) {
    const page = report(view, t, act, embedded ? { full: root + '/' + key + '?' + params } : { list, current: key });
    // Messages belong under the choices and above the figures.
    const at = page.querySelector('.o6-choose') ?? page.querySelector('.o6-filters');
    at ? at.after(...messages) : page.append(...messages);
    const before = t.analytics?.numbers(content);
    swap(content, page);
    if (view && !messages.length) t.analytics?.reveal(page, before);
    opened(key, Object.fromEntries(params));
  }
  async function load() {
    const mine = ++latest;
    view ? content.firstElementChild.setAttribute('aria-busy', 'true') : draw(notice(t.Loading));
    const r = await send(url('data'));
    if (mine !== latest) return;   // a newer choice is already on its way
    if (r.ok) { view = r.data; if (!embedded) document.title = view.title + ' · ORBIT'; return draw(); }
    // Another report can offer other choices than the one before. What does not fit it is dropped once, and the year stays.
    if (r.status === 400 && moved) { moved = false; params = new URLSearchParams([...params].filter(([name]) => ['school', 'year'].includes(name))); write(true); return load(); }
    const again = r.status === 400 ? [t.Clear, () => act('clear')] : r.status === 404 || r.status === 403 ? [] : [t.Retry, load];
    // The figures of the report before must not stay under the name of the new one.
    if (r.status === 403 || r.status === 404 || view?.key !== key) view = null;
    draw(notice(problem(r, t), ...again));
  }
  async function download(kind) {
    draw(notice(t.Exporting));
    for (const b of content.querySelectorAll('.o6-file')) b.disabled = true;
    let r = { status: 0 };
    try {
      const file = await fetch(url('export.' + kind), { cache: 'no-store' });
      const type = file.headers.get('content-type') ?? '';
      if (file.ok && !type.includes('html')) {
        const a = el('a'); a.href = URL.createObjectURL(await file.blob());
        a.download = /filename="?([^";]+)/.exec(file.headers.get('content-disposition') ?? '')?.[1] ?? key + '.' + kind;
        a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 60000);
        return draw();
      }
      r = { status: file.ok ? 403 : file.status, data: type.includes('json') ? await file.json() : null };
    } catch { /* no connection: status 0 */ }
    // 503: the PDF could not be made, and the Excel file still can.
    draw(r.status === 503 ? notice(problem(r, t), 'Excel', () => act('export', 'xlsx')) : notice(problem(r, t)));
  }
  let moved = false;
  function write(replace = false) {
    const next = address(), path = embedded ? location.pathname : root + '/' + key;
    history[replace ? 'replaceState' : 'pushState'](null, '', path + (next.size ? '?' + next : ''));
    follow();
  }
  // Every choice shows its figures at once. "Show report" reads them again and brings the reader to them.
  async function act(action, value) {
    if (action === 'export') return download(value);
    if (action === 'show') { await load(); return content.querySelector('[data-title]')?.focus(); }
    if (action === 'report') {
      key = value; moved = true;
      // The place and the period stay. A status, a plan or a student belongs to the report before.
      params = new URLSearchParams([...params].filter(([name]) => ['school', 'year', 'from', 'to', 'grade', 'section', 'subject'].includes(name)));
    }
    if (action === 'clear') { const school = params.get('school'); params = new URLSearchParams(school ? { school } : {}); }
    if (action === 'filter') choose(params, value.key, value.value);
    if (action === 'sort') { params.set('direction', view.sort === value && view.direction !== 'desc' ? 'desc' : 'asc'); params.set('sort', value); }
    if (action !== 'report') moved = false;
    action === 'page' ? params.set('page', value) : params.delete('page');
    write();
    load();
  }
  // The other tabs of the page open with the filters chosen here.
  function follow() {
    for (const a of embedded ? document.querySelectorAll('a[data-keep-filters]') : []) {
      const url = new URL(a.href);
      for (const [name, outer] of Object.entries(names)) params.has(name) ? url.searchParams.set(outer, params.get(name)) : url.searchParams.delete(outer);
      a.href = url.href;
    }
  }
  addEventListener('popstate', () => { params = read(); key = named(); follow(); load(); });
  load();
}
