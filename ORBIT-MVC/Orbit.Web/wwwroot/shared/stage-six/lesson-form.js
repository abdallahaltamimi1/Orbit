// Adds to the lesson form what the server can tell before anything is generated: the phases of the chosen strategies, and a class that fits the lesson.
// The form, its checks and the job tracker stay as they are (teacher-lessons/lesson-forms.js, shared/ai-jobs.js).
import { phasePlan } from './learning.js';
import { mounts, send, problem, swap } from './host.js';

const form = document.getElementById('tl-form');
for (const { content, t, token } of mounts('lesson-form')) {
  const all = name => [...form.querySelectorAll('[name="' + name + '"]')], one = name => form.elements[name];
  const catalog = JSON.parse(document.getElementById('tl-catalog').textContent);
  const names = Object.fromEntries(all('Strategies').map(c => [c.value, c.parentElement.textContent.trim()]));
  const hint = () => { const p = document.createElement('p'); p.className = 'o-hint'; p.textContent = t.PreviewHint; return p; };
  const count = phases => form.dispatchEvent(new CustomEvent('orbit:phases', { detail: phases }));   // for the summary on the page
  let timer, latest = 0;

  async function preview() {
    const mine = ++latest, manual = form.querySelector('[name=StrategyMode]:checked')?.value === 'manual';
    const strategies = all('Strategies').filter(c => c.checked).map(c => c.value), customStrategy = one('CustomStrategy').value.trim();
    for (const c of all('Strategies')) c.disabled = !c.checked && strategies.length >= 6;   // the server's limit, which it checks again
    if (!manual || (!strategies.length && !customStrategy)) { count(0); return swap(content, hint()); }
    const r = await send('/teacher/lessons/strategies/preview', { token, body: { strategies, customStrategy, durationMinutes: +one('DurationMinutes').value || 0, language: one('Language').value } });
    if (mine !== latest) return;
    count(r.ok ? r.data.phases.length : 0);
    if (r.ok) return swap(content, phasePlan({ ...r.data, phases: r.data.phases.map(p => ({ ...p, strategyName: names[p.strategy] ?? customStrategy })) }, t));
    const p = hint(); p.textContent = r.data ? problem(r, t) : t.PreviewFailed; p.setAttribute('role', 'status'); swap(content, p);
  }
  const later = () => { clearTimeout(timer); timer = setTimeout(preview, 350); };
  form.addEventListener('input', later); form.addEventListener('change', later);
  form.addEventListener('click', event => { if (event.target.closest('[data-tl-chips]')) later(); });
  preview();

  const assignment = one('AssignmentId'), grade = one('GradeId');
  if (!assignment) continue;
  // A class of another grade cannot be used with this lesson.
  form.addEventListener('change', () => {
    const row = catalog.assignments.find(x => x.id === assignment.value);
    if (!row || !grade.value || row.gradeId === grade.value) return;
    assignment.value = ''; window.OrbitCombo?.refresh(assignment);
  });
}
