/** The graph of the readings: one series, measured points, and the fitted line that the server calculated. Drawn as SVG so that it prints sharply. */
const SVG = "http://www.w3.org/2000/svg";
function shape(tag, attributes, text) { const node = document.createElementNS(SVG, tag); for (const [k, v] of Object.entries(attributes)) node.setAttribute(k, v); if (text !== undefined) node.textContent = text; return node; }

/** Round steps (1, 2 or 5 times a power of ten) from zero to beyond the largest value. */
export function ticks(max, count = 4) {
  if (!(max > 0)) return [0, 1];
  const raw = max / count, power = 10 ** Math.floor(Math.log10(raw)), step = [1, 2, 5, 10].map((n) => n * power).find((s) => s >= raw - 1e-12);
  return Array.from({ length: Math.ceil(max / step - 1e-9) + 1 }, (_, i) => Number((i * step).toPrecision(12)));
}
const plain = (value, step) => value.toFixed(Math.max(0, -Math.floor(Math.log10(step) + 1e-9)));

/**
 * @param axes  { x: { name, unit }, y: { name, unit } }
 * @param points [{ x, y, title }] in the units of the axes
 * @param line  { slope, intercept } in the same units, or null
 */
export function graph({ axes, points, line = null, name, width = 340, height = 230 }) {
  const box = { left: 46, right: 12, top: 12, bottom: 40 }, inner = { w: width - box.left - box.right, h: height - box.top - box.bottom };
  const xs = ticks(Math.max(0, ...points.map((p) => p.x)) * 1.04), ys = ticks(Math.max(0, ...points.map((p) => p.y)) * 1.04);
  const x = (value) => box.left + value / xs.at(-1) * inner.w, y = (value) => box.top + inner.h - value / ys.at(-1) * inner.h;
  const root = shape("svg", { viewBox: `0 0 ${width} ${height}`, class: "pl-graph", role: "img", "aria-label": `${name}: ${points.map((p) => p.title).join("; ")}`, direction: "ltr" });
  for (const t of ys) root.append(shape("line", { x1: box.left, x2: width - box.right, y1: y(t), y2: y(t), class: t === 0 ? "axis" : "grid" }), shape("text", { x: box.left - 6, y: y(t) + 3.5, "text-anchor": "end" }, plain(t, ys[1])));
  for (const t of xs) root.append(shape("text", { x: x(t), y: height - box.bottom + 15, "text-anchor": "middle" }, plain(t, xs[1])));
  const label = ({ name, unit }) => name + (unit ? ` (${unit})` : "");
  root.append(shape("text", { x: box.left + inner.w / 2, y: height - 6, "text-anchor": "middle", class: "name" }, label(axes.x)), shape("text", { x: 11, y: box.top + inner.h / 2, "text-anchor": "middle", transform: `rotate(-90 11 ${box.top + inner.h / 2})`, class: "name" }, label(axes.y)));
  if (line) {
    // Only the part of the line that lies inside the frame.
    const at = (v) => line.slope * v + line.intercept, ends = [0, xs.at(-1)];
    if (line.slope !== 0) for (const edge of [0, ys.at(-1)]) ends.push((edge - line.intercept) / line.slope);
    const inside = ends.filter((v) => v >= -1e-9 && v <= xs.at(-1) + 1e-9 && at(v) >= -1e-9 * ys.at(-1) - 1e-12 && at(v) <= ys.at(-1) * (1 + 1e-9)).sort((a, b) => a - b);
    if (inside.length > 1) root.append(shape("line", { x1: x(inside[0]), y1: y(at(inside[0])), x2: x(inside.at(-1)), y2: y(at(inside.at(-1))), class: "fit" }));
  }
  points.forEach((p, i) => { const dot = shape("circle", { cx: x(p.x), cy: y(p.y), r: i === points.length - 1 ? 5.5 : 4.5, class: i === points.length - 1 ? "point last" : "point" }); dot.append(shape("title", {}, p.title)); root.append(dot); });
  return root;
}

/** The points and the line of one graph of an experiment, in the units that the page shows. Null while there is nothing to draw. */
export function graphOf(experiment, view, definition, size = {}) {
  const field = (key) => experiment.columns.find((c) => c.key === key) ?? experiment.variables.find((v) => v.key === key);
  const [fx, fy] = [field(definition.x), field(definition.y)];
  const value = (row, key) => key in row.values ? row.values[key] : row.settings[key];
  const last = view.rows.at(-1);
  // Readings with another ball or another resistor belong to another graph.
  const same = view.rows.filter((row) => experiment.choices.every((c) => row.settings[c.key] === last.settings[c.key]));
  const points = same.map((row) => ({ row, x: value(row, definition.x), y: value(row, definition.y) })).filter((p) => p.x !== null && p.x !== undefined && p.y !== null && p.y !== undefined)
    .map((p) => ({ x: p.x * fx.scale, y: p.y * fy.scale, title: `${(p.x * fx.scale).toFixed(fx.decimals)} ${fx.unit}, ${(p.y * fy.scale).toFixed(fy.decimals)} ${fy.unit}` }));
  if (points.length === 0) return null;
  const fit = view.fits.find((f) => f.graph === definition.key);
  const line = fit ? { slope: fit.slope * fy.scale / fx.scale, intercept: fit.intercept * fy.scale } : null;
  return { svg: graph({ axes: { x: fx, y: fy }, points, line, name: definition.name, ...size }), fit };
}

/** The value during one run, drawn while it happens. */
export class Trace {
  constructor(canvas) { this.canvas = canvas; this.points = []; }
  clear() { this.points = []; this.draw(); }
  add(x, y) { if (this.points.length && x < this.points.at(-1)[0]) this.points = []; this.points.push([x, y]); this.draw(); }
  draw() {
    const { canvas, points } = this, ratio = Math.min(devicePixelRatio, 2), { clientWidth: w, clientHeight: h } = canvas;
    if (!w) return;
    if (canvas.width !== Math.round(w * ratio)) { canvas.width = Math.round(w * ratio); canvas.height = Math.round(h * ratio); }
    const ctx = canvas.getContext("2d"), style = getComputedStyle(canvas); ctx.setTransform(ratio, 0, 0, ratio, 0, 0); ctx.clearRect(0, 0, w, h);
    if (points.length < 2) return;
    const right = Math.max(points.at(-1)[0], 0.2), values = points.map((p) => p[1]), top = Math.max(...values, 1e-6), low = Math.min(0, ...values), y = (v) => h - 4 - (v - low) / (top - low) * (h - 8);
    ctx.strokeStyle = style.getPropertyValue("--ds-border-strong"); ctx.lineWidth = 1; ctx.beginPath(); ctx.moveTo(0, y(0)); ctx.lineTo(w, y(0)); ctx.stroke();
    ctx.strokeStyle = style.getPropertyValue("--ds-primary"); ctx.lineWidth = 2; ctx.lineJoin = "round"; ctx.beginPath();
    points.forEach(([px, py], i) => ctx[i ? "lineTo" : "moveTo"](px / right * (w - 4), y(py))); ctx.stroke();
  }
}
