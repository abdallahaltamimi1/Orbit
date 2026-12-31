// What the page adapters share: finding their place on the page, calling the server and swapping content without losing the reader's place.
export function mounts(app) {
  return [...document.querySelectorAll('[data-orbit-stage-six="' + app + '"]')].map(root => ({
    root, token: root.dataset.token, content: root.querySelector('[data-stage-six-content]'),
    t: JSON.parse(root.querySelector('[data-stage-six-labels]').textContent),
    data: JSON.parse(root.querySelector('[data-stage-six-data]').textContent)
  }));
}
// The report that is open on this page and its filters. The ORBIT assistant (/shared/ai-chatbot.js) reads it, so both mean the same selection.
export function opened(report, filters) { window.orbitPage = { report, filters }; }
// Never throws, except when the caller cancels. An answer that is not JSON is a sign-in or "no access" page, so it counts as 403.
export async function send(url, { token, body, signal } = {}) {
  const post = body !== undefined;
  try {
    const r = await fetch(url, {
      method: post ? 'POST' : 'GET', cache: 'no-store', signal,
      headers: { Accept: 'application/json', ...(post ? { 'Content-Type': 'application/json', RequestVerificationToken: token } : {}) },
      body: post ? JSON.stringify(body) : undefined
    });
    const json = r.headers.get('content-type')?.includes('json') ? await r.json() : null;
    return json || !r.ok ? { ok: r.ok, status: r.status, data: json } : { ok: false, status: 403, data: null };
  } catch (error) {
    if (error.name === 'AbortError') throw error;
    return { ok: false, status: 0, data: null };
  }
}
// The server's own words when it sent some, otherwise the text for this kind of failure.
export function problem(r, t) {
  const errors = Object.values(r.data?.errors ?? {}).flat().filter(x => typeof x === 'string');
  if (errors.length) return errors.join(' ');
  if (r.data?.message || r.data?.detail) return r.data.message ?? r.data.detail;
  return { 400: t.Renew, 403: t.Denied, 404: t.Unknown, 429: t.Limit }[r.status] ?? t.Failed;
}
// Replaces the content. Open details stay open, and the control that had the focus gets it back.
export function swap(content, ...nodes) {
  const open = [...content.querySelectorAll('details[data-keep][open]')].map(d => d.dataset.keep);
  const focus = content.contains(document.activeElement) ? document.activeElement.dataset.focus : null;
  content.replaceChildren(...nodes.filter(Boolean));
  for (const d of content.querySelectorAll('details[data-keep]')) if (open.includes(d.dataset.keep)) d.open = true;
  if (focus) [...content.querySelectorAll('[data-focus]')].find(n => n.dataset.focus === focus && !n.disabled)?.focus({ preventScroll: true });
}
// A choice makes the ones below it invalid. The server sends the options that fit the new choice.
const below = {
  school: ['year', 'grade', 'section', 'subject', 'teacher', 'student'], year: ['grade', 'section', 'subject', 'teacher', 'student'],
  grade: ['section', 'subject', 'teacher', 'student'], section: ['subject', 'teacher', 'student'], subject: ['student']
};
export function choose(params, key, value) {
  for (const name of [key, ...(below[key] ?? [])]) params.delete(name);
  if (value) params.set(key, value);
}
