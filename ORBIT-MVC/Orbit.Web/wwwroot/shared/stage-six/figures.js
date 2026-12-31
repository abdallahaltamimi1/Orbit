// Figures and charts that the page's own controller has already calculated, drawn like the ones of a report.
import { el, title, info, figures } from './report.js';
import { mounts, swap } from './host.js';

// School overview only. Put rates on the same 0–100 scale and keep their context visible.
// Missing rates stay with the standard renderer so it can explain unavailable data.
function rateCard(fact) {
  const track = el('div', 'monitor-track', el('span'));
  track.setAttribute('aria-hidden', 'true');
  track.firstChild.style.width = Math.min(100, Math.max(0, fact.value)) + '%';
  const value = el('strong', '', fact.value + '%');
  value.dir = 'ltr';
  return el('article', 'o-card monitor-rate', el('h3', '', fact.label), value, track,
    fact.note ? el('small', '', fact.note) : null);
}

for (const { content, t, data } of mounts('figures')) {
  const rates = data.groupRates ? data.facts.filter(f => f.kind === 'Percent' && f.value != null) : [];
  const remaining = data.facts.filter(f => !rates.includes(f));
  const notes = [...data.notes];
  if (data.groupRates) {
    for (const fact of remaining) {
      if (fact.value != null && fact.note) notes.push(fact.label + ' · ' + fact.note);
    }
  }
  // Reuse the compact plot on phones, preserving the summary and its open notes on resize.
  const phone = window.matchMedia('(max-width: 540px)');
  const monitoring = content.closest('.school-monitoring');
  const render = () => figures(remaining, data.charts, t, !!monitoring && phone.matches).filter(Boolean);
  if (monitoring && data.charts.length) {
    phone.addEventListener('change', () => {
      const charts = content.querySelector('.o6-charts');
      if (charts) charts.replaceWith(render().find(node => node.classList.contains('o6-charts')));
    });
  }
  swap(content, el('section', 'o6 o6-report',
    el('header', 'o6-title', title(t.Summary), notes.length ? info(t.AboutFigures, ...notes.map(n => el('p', '', n))) : null),
    rates.length ? el('div', 'monitor-rates', ...rates.map(rateCard)) : null,
    ...render()));
}
