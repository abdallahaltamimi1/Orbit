// Phase 5.2.9: first-pass screening of the evaluation answers and a review sheet for the human-style reading step.
//   node tests/real-ai/eval-score.cjs <label>            writes raw/review-<label>.md (what to read) and raw/screen-<label>.json
//   node tests/real-ai/eval-score.cjs <label> report     merges the reviewer labels (tests/real-ai/labels-<label>.json) into the final tables
// The automatic screen only SORTS the work: it checks the answer status, the expected numbers/terms, the language and whether a
// cited page overlaps the expected page range. The label of every answer (correct, partially correct, incorrect, unsupported,
// correctly refused, wrongly refused) is decided by reading the answer against the documented expected answer.
const { fs, path, evidence } = require('./common.cjs');

const normalise = (text) => (text ?? '').toLowerCase()
  .replace(/[ً-ٰٟـ]/g, '').replace(/[أإآ]/g, 'ا').replace(/ة/g, 'ه').replace(/ى/g, 'ي')
  .replace(/[٠-٩]/g, (d) => String('٠١٢٣٤٥٦٧٨٩'.indexOf(d))).replace(/‏|‎/g, '');
const arabicShare = (text) => { const letters = (text.match(/[A-Za-z؀-ۿ]/g) ?? []); return letters.length ? letters.filter((c) => /[؀-ۿ]/.test(c)).length / letters.length : 0; };
const refusalWords = ['لم اجد', 'لا توجد', 'لا تحتوي', 'لا يوجد', 'غير متوفر', 'لا استطيع', 'لا تتضمن', 'لا تتوفر', 'not contain', 'cannot find', 'could not find', 'not provide', 'no information', 'not available', 'do not have', "don't have", 'no_answer_in_sources', 'لم يرد', 'غير موجود', 'ليس في'];

const label = process.argv[2];
const items = JSON.parse(fs.readFileSync(path.join(__dirname, 'eval-dataset.json'), 'utf8')).items;
const rows = fs.readFileSync(path.join(evidence, 'raw', `eval-${label}.jsonl`), 'utf8').split('\n').filter(Boolean).map((l) => JSON.parse(l));
const byId = Object.fromEntries(rows.map((r) => [r.id, r]));

function pageRange(page) {
  const m = page?.match(/^(\d+)(?:-(\d+))?/);
  return m ? [Number(m[1]), Number(m[2] ?? m[1])] : null;
}

const screen = items.filter((i) => byId[i.id]).map((item) => {
  const r = byId[item.id];
  const text = normalise(r.text);
  const mustOk = item.must.length === 0 ? null : item.must.every((group) => group.some((alt) => new RegExp(normalise(alt), 'i').test(text)));
  const refused = r.status === 'NoSources' || refusalWords.some((w) => text.includes(normalise(w)));
  const range = item.page && !item.page.includes('computed') ? pageRange(item.page) : null;
  const cited = (r.citations ?? []).filter((c) => c.cited ?? c.Cited);
  const pageHit = range && cited.length ? cited.some((c) => (c.pageStart ?? c.PageStart) <= range[1] + 1 && (c.pageEnd ?? c.PageEnd) >= range[0] - 1) : null;
  const language = arabicShare(r.text ?? '') > 0.5 ? 'ar' : 'en';
  return { id: item.id, cat: item.cat, kind: item.kind, lang: item.lang, status: r.status, seconds: Math.round(r.ms / 100) / 10, mustOk, refused,
    citedCount: cited.length, pageHit, answerLanguage: language, languageOk: language === item.lang };
});
fs.writeFileSync(path.join(evidence, 'raw', `screen-${label}.json`), JSON.stringify(screen, null, 2));

if (process.argv[3] !== 'report') {
  let md = `# Review sheet: ${label}\n\nRead each answer against the expected answer, then record a label in tests/real-ai/labels-${label}.json.\n\n`;
  for (const item of items) {
    const r = byId[item.id]; const s = screen.find((x) => x.id === item.id);
    if (!r) continue;
    md += `## ${item.id} [${item.cat}/${item.kind}/${item.lang}] page ${item.page ?? '-'}\n**Q:** ${item.q}\n\n**Expected:** ${item.expected}\n\n**Answer (${r.status}, ${s.seconds}s, cited ${s.citedCount}, page hit ${s.pageHit}, must ${s.mustOk}, refused ${s.refused}):**\n\n${r.text}\n\n`;
    if (r.citations?.length) md += `Citations: ${r.citations.map((c) => `${c.marker}@p${c.pageStart}-${c.pageEnd}${c.cited ? '' : '(uncited)'}`).join(', ')}\n\n`;
  }
  fs.writeFileSync(path.join(evidence, 'raw', `review-${label}.md`), md);
  console.log(`review sheet written for ${screen.length} answers; screen: answered ${screen.filter((s) => s.status === 'Answered').length}, no-sources ${screen.filter((s) => s.status === 'NoSources').length}, other ${screen.filter((s) => !['Answered', 'NoSources'].includes(s.status)).length}`);
} else {
  const labels = JSON.parse(fs.readFileSync(path.join(__dirname, `labels-${label}.json`), 'utf8'));
  const names = ['correct', 'partial', 'incorrect', 'unsupported', 'refused-correctly', 'refused-wrongly'];
  const count = (filter) => Object.fromEntries(names.map((n) => [n, screen.filter((s) => filter(s) && labels[s.id]?.label === n).length]));
  const report = { label, total: screen.length, overall: count(() => true),
    byCategory: Object.fromEntries([...new Set(screen.map((s) => s.cat))].map((c) => [c, count((s) => s.cat === c)])),
    byLanguage: { ar: count((s) => s.lang === 'ar'), en: count((s) => s.lang === 'en') },
    unlabelled: screen.filter((s) => !labels[s.id]).map((s) => s.id),
    errors: Object.entries(labels).flatMap(([id, l]) => (l.errors ?? []).map((e) => ({ id, ...e }))),
    seconds: (() => { const v = screen.map((s) => s.seconds).sort((a, b) => a - b); return { median: v[Math.floor(v.length / 2)], min: v[0], max: v[v.length - 1], p90: v[Math.floor(v.length * 0.9)] }; })(),
    languageCompliance: `${screen.filter((s) => s.languageOk || s.status !== 'Answered').length}/${screen.length}`,
    withCitation: `${screen.filter((s) => s.status === 'Answered' && s.citedCount > 0).length}/${screen.filter((s) => s.status === 'Answered').length}`,
    pageHit: (() => { const c = screen.filter((s) => s.pageHit !== null); return `${c.filter((s) => s.pageHit).length}/${c.length}`; })() };
  fs.writeFileSync(path.join(evidence, 'raw', `report-${label}.json`), JSON.stringify(report, null, 2));
  console.log(JSON.stringify(report, null, 1));
}
