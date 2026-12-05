// Phase 5.2.9: drives the real Teacher AI Studio with the REAL model: generates lessons / lesson preparations, edits a section by
// hand, regenerates one section, reloads the draft in a fresh sign-in (persistence), downloads the Word, PowerPoint and print
// (PDF) outputs and checks that they contain the teacher's edit, and hands a preparation over to the Lesson Planner.
//   node tests/real-ai/teacher-studio.cjs <label> [scenarioIdRegex]
const { assert, fs, path, evidence, fixture, sql, login, tokenFrom, tokenOf, save } = require('./common.cjs');
const { execFileSync } = require('node:child_process');

const scenarios = [
  { id: 'T01', who: 'teacherA', lang: 'ar', workflow: 'Create', node: 'newton', topic: 'القانون الثاني لنيوتن', minutes: 45, strategy: 'direct' },
  { id: 'T02', who: 'teacherA', lang: 'ar', workflow: 'Create', node: 'work', topic: 'الشغل والقدرة', minutes: 90, strategy: 'cooperative' },
  { id: 'T03', who: 'teacherA', lang: 'en', workflow: 'Create', node: 'forces', topic: 'Air resistance and falling objects', minutes: 45, strategy: 'inquiry' },
  { id: 'T04', who: 'teacherIndependent', lang: 'ar', workflow: 'Create', node: 'sigFigs', topic: 'الأرقام المعنوية', minutes: 30, strategy: 'problems' },
  { id: 'T05', who: 'teacherA', lang: 'ar', workflow: 'Prepare', node: 'machines', topic: 'الرافعة والفائدة الآلية', minutes: 45, strategy: 'recommend' },
  { id: 'T06', who: 'teacherIndependent', lang: 'en', workflow: 'Prepare', node: 'si', topic: 'SI units and prefixes', minutes: 60, strategy: 'flipped' }
];

const decode = (text) => text.replace(/&#x([0-9a-f]+);/gi, (_, h) => String.fromCodePoint(parseInt(h, 16))).replace(/&#(\d+);/g, (_, d) => String.fromCodePoint(+d))
  .replace(/&quot;/g, '"').replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&amp;/g, '&');

/** Reads the editable sections and the version token out of a draft page. */
function readDraftPage(html) {
  const version = html.match(/name="version" value="([^"]+)"/)?.[1];
  const sections = [];
  for (let i = 0; i < 20; i++) {
    const key = html.match(new RegExp(`name="sections\\[${i}\\]\\.Key" value="([^"]*)"`))?.[1];
    if (key === undefined) break;
    const heading = decode(html.match(new RegExp(`name="sections\\[${i}\\]\\.Heading" value="([^"]*)"`))?.[1] ?? '');
    const body = decode(html.match(new RegExp(`name="sections\\[${i}\\]\\.Body"[^>]*>([\\s\\S]*?)</textarea>`))?.[1] ?? '').replace(/^\r?\n/, '');
    sections.push({ key, heading, body });
  }
  return { version, sections, token: tokenOf(html) };
}

/** Unzips an Office file with the Windows tar tool and returns all of its XML text joined together. */
function officeText(file) {
  const folder = file + '.unzipped';
  fs.rmSync(folder, { recursive: true, force: true });
  fs.mkdirSync(folder, { recursive: true });
  execFileSync('tar', ['-xf', file, '-C', folder]);
  let all = '';
  const walk = (dir) => { for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) walk(full); else if (/\.xml$/.test(entry.name)) all += fs.readFileSync(full, 'utf8') + '\n'; } };
  walk(folder);
  return all;
}

(async () => {
  const label = process.argv[2];
  assert.ok(label, 'pass a label for the run');
  const filter = new RegExp(process.argv[3] || '.');
  const summary = [];
  for (const s of scenarios.filter((x) => filter.test(x.id))) {
    const ctx = await login(fixture[s.who], s.lang);
    const log = { scenario: s, steps: [], failures: [] };
    const timed = async (name, action) => {
      const started = Date.now();
      const response = await action();
      const step = { name, http: response.status(), ms: Date.now() - started, location: response.headers().location };
      log.steps.push(step);
      console.log(`  ${s.id} ${name} ${step.http} ${(step.ms / 1000).toFixed(1)}s ${step.location ?? ''}`);
      return response;
    };
    const { token } = await tokenFrom(ctx, '/teacher/ai-studio');
    const generate = await timed('generate', () => ctx.post('/teacher/ai-studio/generate', { maxRedirects: 0,
      form: { NodeId: fixture.lessons[s.node], Topic: s.topic, DurationMinutes: s.minutes, Language: s.lang, Workflow: s.workflow, Strategy: s.strategy, Format: 'docx', __RequestVerificationToken: token } }));
    const location = generate.headers().location ?? '';
    const draftPath = /\/teacher\/ai-studio\/[0-9a-f-]{36}$/.test(location) ? new URL(location, 'https://localhost').pathname : null;
    if (!draftPath) {
      const html = await (await ctx.get('/teacher/ai-studio')).text();
      log.failures.push('generation did not create a draft (location: ' + location + ')');
      log.indexText = decode(html.replace(/<[^>]+>/g, ' ')).replace(/\s+/g, ' ').slice(0, 600);
      summary.push({ id: s.id, failures: log.failures });
      save(`teacher-${label}-${s.id}.json`, log); await ctx.dispose(); continue;
    }
    const draftId = draftPath.split('/').pop();
    let page = readDraftPage(await (await ctx.get(draftPath)).text());
    log.generated = page.sections;
    log.sources = sql(`SELECT SourcesJson FROM ai.TeacherStudioDrafts WHERE Id='${draftId}'`).slice(0, 2000);

    // 1) Manual edit of one section, saved with the version token.
    const marker = `EDITED-BY-TEACHER-${s.id}`;
    const edited = page.sections.map((x, i) => i === 1 ? { ...x, body: x.body + '\n' + marker } : x);
    const form = { version: page.version, __RequestVerificationToken: page.token };
    edited.forEach((x, i) => { form[`sections[${i}].Key`] = x.key; form[`sections[${i}].Heading`] = x.heading; form[`sections[${i}].Body`] = x.body; });
    await timed('save-edit', () => ctx.post(`${draftPath}/save`, { maxRedirects: 0, form }));

    // 2) Persistence: a brand new sign-in still shows the edit.
    const again = await login(fixture[s.who], s.lang);
    const reloaded = readDraftPage(await (await again.get(draftPath)).text());
    log.editPersisted = reloaded.sections[1]?.body.includes(marker) === true;
    if (!log.editPersisted) log.failures.push('edit did not persist in a fresh session');
    log.listedOnIndex = (await (await again.get('/teacher/ai-studio')).text()).includes(draftId);
    await again.dispose();

    // 3) Regenerate ONE section (a different one than the edited section), keeping the edited one intact.
    const regenKey = reloaded.sections[reloaded.sections.length - 2].key;
    await timed('regenerate-section', () => ctx.post(`${draftPath}/regenerate`, { maxRedirects: 0, form: { key: regenKey, version: reloaded.version, __RequestVerificationToken: reloaded.token } }));
    const afterRegen = readDraftPage(await (await ctx.get(draftPath)).text());
    log.regenerated = { key: regenKey, before: reloaded.sections.find((x) => x.key === regenKey)?.body, after: afterRegen.sections.find((x) => x.key === regenKey)?.body };
    log.editSurvivedRegeneration = afterRegen.sections[1]?.body.includes(marker) === true;
    if (!log.editSurvivedRegeneration) log.failures.push('regenerating another section lost the manual edit');

    // 4) Exports reflect the final (edited) content.
    for (const format of ['docx', 'pptx']) {
      const started = Date.now();
      const response = await ctx.get(`${draftPath}/export/${format}`);
      const file = path.join(evidence, 'exports', `${label}-${s.id}.${format}`);
      fs.writeFileSync(file, await response.body());
      const text = response.status() === 200 ? officeText(file) : '';
      log[format] = { http: response.status(), bytes: fs.statSync(file).size, ms: Date.now() - started, containsEdit: text.includes(marker),
        containsRegenerated: !!afterRegen.sections.find((x) => x.key === regenKey)?.body.slice(0, 30) && text.includes(decode(afterRegen.sections.find((x) => x.key === regenKey).body.slice(0, 30))
          .replace(/&/g, '&amp;').replace(/</g, '&lt;')) };
      if (!log[format].containsEdit) log.failures.push(`${format} export does not contain the teacher's edit`);
    }
    const print = await ctx.get(`${draftPath}/export/pdf`);
    const printHtml = await print.text();
    log.print = { http: print.status(), containsEdit: printHtml.includes(marker), hasScriptTag: /<script/i.test(printHtml.replace(/<script[^>]*src=[^>]*><\/script>/g, '')) };
    fs.writeFileSync(path.join(evidence, 'exports', `${label}-${s.id}-print.html`), printHtml);
    if (!log.print.containsEdit) log.failures.push('print view does not contain the edit');

    // 5) Handoff: a preparation goes to the Lesson Planner; a lesson can first be continued as a preparation.
    if (s.workflow === 'Prepare') {
      const handoff = await timed('planner-handoff', () => ctx.post(`${draftPath}/planner`, { maxRedirects: 0, form: { __RequestVerificationToken: afterRegen.token } }));
      log.planner = { http: handoff.status(), location: handoff.headers().location };
      if (handoff.headers().location?.startsWith('/lesson-planner/')) log.planner.opens = (await ctx.get(handoff.headers().location)).status();
    } else if (s.id === 'T01') {
      const prepare = await timed('continue-as-preparation', () => ctx.post(`${draftPath}/prepare`, { maxRedirects: 0, form: { __RequestVerificationToken: afterRegen.token } }));
      log.continuedAs = { http: prepare.status(), location: prepare.headers().location };
    }
    log.totalSeconds = Math.round(log.steps.reduce((sum, st) => sum + st.ms, 0) / 1000);
    summary.push({ id: s.id, workflow: s.workflow, lang: s.lang, minutes: s.minutes, strategy: s.strategy, failures: log.failures, totalSeconds: log.totalSeconds,
      generateSeconds: Math.round(log.steps[0].ms / 1000), sections: log.generated.length });
    save(`teacher-${label}-${s.id}.json`, log);
    await ctx.dispose();
  }
  save(`teacher-${label}-summary.json`, summary);
  console.log(JSON.stringify(summary, null, 1));
})().catch((error) => { console.error(error.message || error); process.exit(1); });
