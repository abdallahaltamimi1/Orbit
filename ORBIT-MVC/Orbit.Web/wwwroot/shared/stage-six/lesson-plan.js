// Connects the plan and the documents of one saved lesson. No call here uses a model or credits.
import { el } from './report.js';
import { planEditor, lessonDocuments, notice } from './learning.js';
import { mounts, send, problem, swap } from './host.js';

for (const mount of mounts('lesson-plan')) start(mount);

async function start({ content, t, token, data }) {
  const base = '/teacher/ai-studio/' + data.id, arabic = document.documentElement.lang.startsWith('ar');
  const [plan, files, known] = await Promise.all([send(base + '/plan'), send(base + '/outputs'), send('/teacher/lessons/strategies')]);
  if (!plan.ok || !files.ok || !known.ok) return;   // the rest of the lesson page works without this part
  const strategies = { max: known.data.maxStrategies, items: known.data.strategies.map(s => ({ code: s.code, name: arabic ? s.ar : s.en })) };
  const page = el('section', 'o6', lessonDocuments(files.data, t, act), planEditor(plan.data, strategies, t, act));
  swap(content, page);

  const sure = message => window.OrbitUI.confirm({ message });   // ORBIT's own dialog
  async function act(action, value) {
    // Every call makes a new version of the lesson. Text that is not saved yet would then be refused, so it is saved first.
    const unsaved = document.querySelector('[data-tl-unsaved]');
    if (unsaved && !unsaved.hidden) return say(t.SaveFirst);
    if (action === 'strategy' && plan.data.hasPlan && !await sure(t.ReplaceAsk)) return;
    if (action === 'build' && value.edited && !await sure(t.OverwriteAsk)) return;
    const buttons = [...page.querySelectorAll('button')];
    for (const b of buttons) b.disabled = true;
    const r = action === 'build' ? await send(base + '/outputs/' + value.kind + '?replace=' + !!value.edited, { token, body: {} })
      : await send(base + (action === 'save' ? '/plan' : '/plan/strategy'), { token, body: value });
    if (r.ok) return location.reload();   // the editor below holds the old version, so the whole page is read again
    for (const b of buttons) b.disabled = false;
    say(problem(r, t));
  }
  function say(message) {
    page.querySelector(':scope > .o6-notice')?.remove();
    const text = notice(message); page.prepend(text); text.scrollIntoView({ block: 'nearest' });
  }
}
