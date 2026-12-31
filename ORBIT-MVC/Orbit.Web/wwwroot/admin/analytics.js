// Admin presentation only. Report data, filters and downloads still belong to the page adapters.
import { el, donut } from '../shared/stage-six/report.js';
import { count, moves } from '../shared/stage-six/smart-motion.js';
export { numbers } from '../shared/stage-six/smart-motion.js';

// The links stay native. On arrival, slide the active fill from the previous report tab.
function indicateTab() {
  if (!moves() || !document.referrer) return;
  const previous = new URL(document.referrer);
  if (previous.origin !== location.origin || !previous.pathname.startsWith('/admin/reports')) return;
  const tabs = [...document.querySelectorAll('.ar-tab')];
  const from = tabs.find(tab => tab.pathname === previous.pathname) ?? tabs[0];
  const active = tabs.find(tab => tab.hasAttribute('aria-current'));
  if (!active || active === from) return;
  const a = from.getBoundingClientRect(), b = active.getBoundingClientRect();
  const offset = a.left + a.width / 2 - b.left - b.width / 2;
  const initial = 'translateX(' + offset + 'px) scaleX(' + a.width / b.width + ')';
  if (!window.KeyframeEffect || !('pseudoElement' in KeyframeEffect.prototype)) return;
  active.animate([{ color: 'var(--ds-muted)' }, { color: 'var(--ds-on-primary)' }], 250);
  active.animate([{ transform: initial }, { transform: 'none' }], {
    pseudoElement: '::before', duration: 250, easing: 'cubic-bezier(.77,0,.175,1)'
  });
}
indicateTab();

const icons = document.querySelector('#ar-icons')?.content;
export function mark(fact) {
  const key = fact.key.split(':').pop().toLowerCase();
  if (fact.kind === 'Percent') return null;
  const names = {
    users: /accounts|users|people/, grad: /student/, book: /teacher|lesson/, school: /school|manager/,
    clock: /pending|waiting|expir/, shield: /admin|suspended|audit|moderation/, check: /approved|accepted|success|completed|submission|submitted/,
    card: /payment|revenue|net|refund|collect|paid/, layers: /subscription|plan/, clipboard: /assign/,
    presentation: /presentation/, comment: /post|comment/, sparkles: /aiusage|tokens|prompt/, user: /active|user/,
    flag: /reject|failed|cancel/, calendar: /created|registered/, file: /request|application/
  };
  const name = Object.keys(names).find(icon => names[icon].test(key)) ?? 'chart';
  return icons?.querySelector('[data-icon="' + name + '"]')?.cloneNode(true);
}

export function reveal(root, before) {
  if (!moves()) return;
  const style = getComputedStyle(root);
  const easing = style.getPropertyValue('--ds-ease').trim() || 'ease-out';
  root.querySelectorAll('.o6-kpi, .ar-stat, .o6-chart').forEach((card, i) => {
    const number = card.querySelector('strong, .o-kpi-v');
    const previous = before?.get(card.querySelector('h3')?.textContent);
    if (number && previous === number.textContent) return;
    if (number) count(number, previous, 290);
    card.animate([{ opacity: 0, transform: 'translateY(6px)' }, { opacity: 1, transform: 'none' }],
      { duration: 240, delay: Math.min(i, 5) * 35, easing, fill: 'backwards' });
  });
}

// Standard uses yyyy-MM, planned reports use MM/yyyy, and weeks use ISO dates.
// Sort a copy of the complete columns so the values, tooltips and accessible table stay together.
function dateKey(label) {
  if (/^\d{4}-\d\d(-\d\d)?$/.test(label)) return label;
  const month = /^(\d\d)\/(\d{4})$/.exec(label);
  return month ? month[2] + '-' + month[1] : null;
}
export function chronological(chart) {
  if (chart.type === 'donut') return chart;
  const dates = chart.categories.map(dateKey);
  if (!dates.length || !dates.every(Boolean)) return chart;
  const order = dates.map((_, i) => i).sort((a, b) => dates[a].localeCompare(dates[b]));
  const sorted = list => order.map(i => list[i]);
  return { ...chart, dates: sorted(dates), categories: sorted(chart.categories),
    series: chart.series.map(s => ({ ...s, values: sorted(s.values) })) };
}

const colours = ['--ds-primary', '--ds-file-word', '--ds-ink', '--ds-brand-400', '--ds-border-strong', '--ds-muted'];
const paint = i => 'var(' + colours[i % colours.length] + ')';
const value = (v, unit) => v == null ? '—' : String(v) + (unit === '%' ? '%' : '');
function legend(chart) {
  const list = el('div', 'o6-legend ar-key');
  chart.series.forEach((s, j) => {
    const dot = el('i');
    dot.style.background = paint(j);
    list.append(el('span', '', dot, el('bdi', '', s.name)));
  });
  if (chart.unit && chart.unit !== '%') list.append(el('small', '', chart.unit));
  return list;
}

// Keep long school names readable. A single period needs only a comparison, not a time axis.
function bars(chart) {
  const single = chart.categories.length === 1;
  const list = el('div', 'ar-bars');
  const max = chart.unit === '%' ? 100 : Math.max(1, ...chart.series.flatMap(s => s.values));
  chart.categories.forEach((name, i) => {
    const group = el('div', 'ar-group', el('bdi', '', name));
    chart.series.forEach((s, j) => {
      const v = s.values[i], bar = el('i'), exact = value(v, chart.unit);
      bar.style.width = (v ?? 0) / max * 100 + '%';
      bar.style.background = paint(j);
      const row = el('div', 'ar-bar', el('div', '', bar), el('bdi', '', exact));
      row.title = name + ' · ' + s.name + ' · ' + exact;
      row.setAttribute('aria-label', row.title);
      row.setAttribute('role', 'img');
      if (single) group.append(el('small', '', s.name));
      group.append(row);
    });
    list.append(group);
  });
  if (list.children.length > 4) list.tabIndex = 0;
  return el('div', 'ar-figure', single ? null : legend(chart), list);
}

function svg(tag, attributes, text) {
  const node = document.createElementNS('http://www.w3.org/2000/svg', tag);
  for (const [key, val] of Object.entries(attributes)) node.setAttribute(key, val);
  if (text != null) node.textContent = text;
  return node;
}

// Resize the drawing, never the type. A chart can also be detached by the Smart chart/table switch.
class ReportTrend extends HTMLElement {
  connectedCallback() {
    this.observer = new ResizeObserver(([entry]) => {
      const width = Math.floor(entry.contentRect.width);
      if (width > 0 && width !== this.width) {
        this.width = width;
        this.render(width);
      }
    });
    this.observer.observe(this);
  }
  disconnectedCallback() { this.observer.disconnect(); }

  render(width) {
    const { dates, series, unit, type, title } = this.chart;
    const n = dates.length, percent = unit === '%';
    const populated = dates.filter((_, i) => series.some(s => s.values[i] != null)).length;
    const line = type === 'line' && populated >= 5;
    const peak = Math.max(1, ...series.flatMap(s => s.values));
    const base = 10 ** Math.floor(Math.log10(peak / 4));
    const step = percent && peak <= 100 ? 25 : Math.max(1, [1, 2, 3, 5, 10].find(x => x * base >= peak / 4) * base);
    const max = percent && peak <= 100 ? 100 : Math.ceil(peak / step) * step;
    const left = Math.max(32, value(max, unit).length * 8 + 10);
    const height = n < 5 && !this.closest('.o6-charts') ? 164 : 206, floor = height - 34;
    const w = Math.max(width, left + n * (line ? 12 : Math.max(6, series.length * 9)) + 12);
    const col = (w - left - 12) / n;
    const x = i => left + col * (i + .5), y = v => floor - (floor - 20) * v / max;
    const art = svg('svg', { viewBox: '0 0 ' + w + ' ' + height, 'aria-hidden': 'true', direction: 'ltr' });
    art.style.width = w + 'px';
    for (let tick = 0; tick <= max; tick += step) {
      art.append(svg('line', { x1: left, x2: w - 12, y1: y(tick), y2: y(tick), stroke: 'var(--ds-border)', 'stroke-dasharray': tick ? '3 4' : 'none' }),
        svg('text', { x: left - 8, y: y(tick) + 4, 'text-anchor': 'end' }, value(tick, unit)));
    }
    const lang = this.language || document.documentElement.lang;
    const daily = dates[0].length === 10;
    const format = new Intl.DateTimeFormat(lang, { timeZone: 'UTC', calendar: 'gregory', numberingSystem: 'latn',
      month: 'short', year: daily && dates[0].slice(0,4) === dates[n - 1].slice(0,4) ? undefined : 'numeric', day: daily ? 'numeric' : undefined });
    const labels = dates.map(d => format.format(new Date(d + (daily ? '' : '-01') + 'T00:00:00Z')));
    // Distribute date labels evenly. Always include both ends of the selected period.
    const ticks = Math.min(n, Math.max(2, Math.floor((w - left) / (daily ? 102 : 80))));
    for (let k = 0; k < ticks; k++) {
      const i = Math.round(k * (n - 1) / (ticks - 1));
      const margin = daily && labels[i].length > 9 ? 50 : 36;
      const at = Math.max(left + margin - 8, Math.min(w - margin, x(i)));
      art.append(svg('text', { x: at, y: floor + 23, 'text-anchor': 'middle' }, labels[i]));
    }
    const slot = Math.min(col * .72 / series.length, 48);
    series.forEach((s, j) => {
      let last = null;
      const colour = paint(j);
      s.values.forEach((v, i) => {
        const center = x(i) + (j - (series.length - 1) / 2) * slot;
        if (v == null) {
          last = null;
          if (!line && slot > 13) art.append(svg('text', { x: center, y: floor - 6, 'text-anchor': 'middle' }, '—'));
          return;
        }
        if (line) {
          if (last) art.append(svg('line', { x1: last.x, y1: last.y, x2: x(i), y2: y(v), stroke: colour, 'stroke-width': 2.6, 'stroke-linecap': 'round' }));
          art.append(svg('circle', { cx: x(i), cy: y(v), r: 3.6, fill: colour, stroke: 'var(--ds-surface)', 'stroke-width': 1.4 }));
          last = { x: x(i), y: y(v) };
        } else {
          const size = Math.max(1, slot - 3);
          art.append(svg('rect', { x: center - size / 2, y: y(v), width: size, height: floor - y(v), rx: Math.min(4, size / 4), fill: colour }));
          const exact = value(v, unit);
          if (n <= 12 && slot >= exact.length * 8 + 7) art.append(svg('text', { x: center, y: y(v) - 6, 'text-anchor': 'middle', class: 'value' }, exact));
        }
      });
    });
    const cursor = svg('line', { y1: 12, y2: floor, stroke: 'var(--ds-muted)', 'stroke-dasharray': '3 3', visibility: 'hidden' });
    art.append(cursor);
    const plot = el('div', 'ar-plot', art), tip = el('div', 'o6-tip ar-tip');
    plot.dir = 'ltr';
    plot.tabIndex = 0;
    plot.setAttribute('role', 'group');
    plot.setAttribute('aria-label', title);
    tip.setAttribute('role', 'status');
    tip.hidden = true;
    let active = -1;
    function inspect(index, keyboard = false) {
      const i = Math.min(n - 1, Math.max(0, index));
      if (i === active) return;
      active = i;
      cursor.setAttribute('visibility', 'visible');
      cursor.setAttribute('x1', x(i));
      cursor.setAttribute('x2', x(i));
      if (keyboard) plot.scrollLeft = x(i) - width / 2;
      tip.replaceChildren(el('bdi', '', dates[i]), ...series.map(s => el('div', '', el('bdi', '', s.name), el('bdi', '', value(s.values[i], unit)))));
      tip.hidden = false;
      const at = x(i) - plot.scrollLeft;
      tip.style.left = Math.max(0, Math.min(width - tip.offsetWidth, at > width / 2 ? at - tip.offsetWidth - 12 : at + 12)) + 'px';
    }
    function hide() { active = -1; tip.hidden = true; cursor.setAttribute('visibility', 'hidden'); }
    plot.onpointermove = plot.onpointerdown = e => inspect(Math.floor((e.clientX - art.getBoundingClientRect().left - left) / col));
    plot.onpointerleave = e => { if (e.pointerType !== 'touch') hide(); };
    plot.onblur = hide;
    plot.onfocus = () => { if (active < 0) inspect(Math.floor(plot.scrollLeft / col)); };
    plot.onkeydown = e => {
      if (e.key === 'Escape') return hide();
      const target = { ArrowLeft: active - 1, ArrowRight: active + 1, Home: 0, End: n - 1 }[e.key];
      if (target != null) { e.preventDefault(); inspect(target, true); }
    };
    this.replaceChildren(plot, tip);
  }
}
customElements.define('orbit-report-trend', ReportTrend);

export function draw(chart, t) {
  if (chart.type === 'donut' && chart.categories.length <= 6) return donut(chart, t);
  if (!chart.dates || chart.dates.length === 1) return bars(chart);
  const trend = el('orbit-report-trend', 'ar-trend');
  trend.chart = chart;
  trend.language = t.reportLanguage;
  return el('div', 'ar-figure', legend(chart), trend);
}

const overview = document.querySelector('.ar-overview');
if (overview) {
  reveal(overview);
  const daily = overview.querySelector('.ar-daily');
  if (daily) {
    const values = JSON.parse(daily.dataset.values), start = Date.parse(daily.dataset.start);
    const dates = values.map((_, i) => new Date(start + i * 86400000).toISOString().slice(0, 10));
    daily.append(draw({ type: 'bar', dates, categories: dates, title: daily.getAttribute('aria-label'),
      series: [{ name: daily.dataset.series, values }] }, {}));
  }
}
