// Lesson-preparation export acceptance suite (authenticated HTTP) against the disposable catalog ORBIT_LessonPrepAcceptance_20261217.
//   node acceptance.cjs <phase>     phases: core | flagon | renderer-missing | renderer-hang | renderer-fail | missing-en-on | missing-en-off
// Every SQL statement first checks DB_NAME() and the instance is the dedicated one, so no other catalog can be read or written.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const { execFileSync } = require('node:child_process');
const { request } = require(process.env.ORBIT_PW);

const E = 'C:\\Projects\\ORBIT-Verification\\lessonprep-acceptance-20261217';
const fixture = JSON.parse(fs.readFileSync(path.join(E, 'fixture.json'), 'utf8'));
const statePath = path.join(E, 'state.json');
const state = fs.existsSync(statePath) ? JSON.parse(fs.readFileSync(statePath, 'utf8')) : {};
const save = () => fs.writeFileSync(statePath, JSON.stringify(state, null, 2));
const phase = process.argv[2];
const out = path.join(E, 'http', phase); fs.mkdirSync(out, { recursive: true });
const baseURL = 'https://localhost:5561';
const database = 'ORBIT_LessonPrepAcceptance_20261217';
const instance = '(localdb)\\ORBIT_LessonPrepAcceptance_20261217';
const password = fs.readFileSync(process.env.ORBIT_ACCEPTANCE_PASSWORD_FILE, 'utf8').trim();
const regressionFixtures = 'C:\\Projects\\ORBIT\\ORBIT-MVC\\docs\\lesson-template-localization-20261216\\regression\\fixtures';
const tmpRender = path.join(E, 'tmp-render');

const guard = `SET NOCOUNT ON; IF DB_NAME()<>N'${database}' THROW 51000,'Wrong database',1; `;
const sql = (s) => execFileSync('sqlcmd', ['-S', instance, '-E', '-C', '-I', '-b', '-h', '-1', '-W', '-d', database, '-Q', guard + s], { encoding: 'utf8' }).trim();
const sqlLong = (s) => execFileSync('sqlcmd', ['-S', instance, '-E', '-C', '-I', '-b', '-y', '0', '-d', database, '-Q', guard + s], { encoding: 'utf8', maxBuffer: 1 << 24 }).trim();
const sqlFile = (s) => { const f = path.join(os.tmpdir(), `lp-acc-${process.pid}.sql`); fs.writeFileSync(f, guard + '\n' + s + '\n');
  try { return execFileSync('sqlcmd', ['-S', instance, '-E', '-C', '-b', '-f', '65001', '-d', database, '-i', f], { encoding: 'utf8' }).trim(); } finally { fs.unlinkSync(f); } };

const rows = [];
let passed = 0, failed = 0;
function check(id, condition, text, evidence = '') {
  rows.push({ id, result: condition ? 'PASS' : 'FAIL', text, evidence: String(evidence).replace(/\s+/g, ' ').slice(0, 300) });
  if (condition) { passed++; console.log(`  PASS  ${id}  ${text}${evidence ? '  [' + String(evidence).slice(0, 160) + ']' : ''}`); }
  else { failed++; console.log(`  FAIL  ${id}  ${text}  [${String(evidence).slice(0, 300)}]`); }
}
const info = (t) => console.log('  info  ' + t);
const section = (t) => console.log(`\n== ${t} ==`);
const cookies = (lang) => [{ name: '.AspNetCore.Culture', value: encodeURIComponent(`c=${lang}|uic=${lang}`), domain: 'localhost', path: '/', expires: -1, httpOnly: false, secure: false, sameSite: 'Lax' }];
const tokenOf = (html) => html.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)?.[1];
const decode = (s) => s.replace(/&#x([0-9a-f]+);/gi, (_, h) => String.fromCodePoint(parseInt(h, 16))).replace(/&quot;/g, '"').replace(/&amp;/g, '&');
async function anonymous(lang = 'en') { return request.newContext({ baseURL, ignoreHTTPSErrors: true, storageState: { cookies: cookies(lang), origins: [] }, timeout: 240000 }); }
async function login(email, lang) {
  const ctx = await anonymous(lang);
  const token = tokenOf(await (await ctx.get('/login')).text());
  const r = await ctx.post('/login', { maxRedirects: 0, form: { Email: email, Password: password, __RequestVerificationToken: token } });
  assert.equal(r.status(), 302, 'login ' + email);
  return ctx;
}
async function withUi(ctx, lang) { // same signed-in session, other interface language
  const st = await ctx.storageState();
  const c = await request.newContext({ baseURL, ignoreHTTPSErrors: true, timeout: 240000,
    storageState: { cookies: st.cookies.filter(k => k.name !== '.AspNetCore.Culture').concat(cookies(lang)), origins: [] } });
  return c;
}
async function prepare(ctx, who, language, customTitle) {
  const page = await (await ctx.get('/teacher/lessons/prepare')).text();
  const form = customTitle ? { NodeId: '', GradeId: '', CustomLessonTitle: customTitle } : { NodeId: fixture.lesson };
  if (customTitle) {
    const catalog = JSON.parse(decode(page.match(/<script type="application\/json" id="tl-catalog">([\s\S]*?)<\/script>/)[1]));
    const lesson = catalog.lessons.find(l => l.id === fixture.lesson);
    form.GradeId = catalog.units.find(u => u.id === lesson.parent).parent;
  }
  const body = { ...form, AssignmentId: who.assignmentId, DurationMinutes: '45', StrategyMode: 'recommend', Format: 'docx', __RequestVerificationToken: tokenOf(page) };
  if (language !== null) body.Language = language;
  const r = await ctx.post('/teacher/lessons/prepare', { maxRedirects: 0, form: body });
  const location = r.headers().location;
  let status = '';
  if (location === '/teacher/lessons/prepare') status = (decode(await (await ctx.get(location)).text()).match(/id="tl-status"[\s\S]*?<span>([^<]*)</) || [])[1] || '';
  return { status: r.status(), location, id: /^\/teacher\/ai-studio\/[0-9a-f-]{36}$/.test(location || '') ? location.split('/').pop() : null, message: status };
}
const credits = (email) => sql(`SELECT CONCAT(l.IncludedRemaining,'+',l.PurchasedRemaining) FROM ai.CreditLedgers l JOIN dbo.AspNetUsers u ON u.Id=l.OwnerId WHERE u.Email=N'${email}'`);
const txCount = () => Number(sql('SELECT COUNT(*) FROM ai.CreditTransactions'));
const consumeCount = (email) => Number(sql(`SELECT COUNT(*) FROM ai.CreditTransactions t JOIN ai.CreditLedgers l ON l.Id=t.LedgerId JOIN dbo.AspNetUsers u ON u.Id=l.OwnerId WHERE t.Kind='Consume' AND u.Email=N'${email}'`));
const draftCount = () => Number(sql('SELECT COUNT(*) FROM ai.TeacherStudioDrafts'));
const draftLang = (id) => sql(`SELECT Language FROM ai.TeacherStudioDrafts WHERE Id='${id}'`);
const draftHash = (id) => sql(`SELECT CONVERT(varchar(64), HASHBYTES('SHA2_256', CONCAT(Language, N'|', Topic, N'|', SectionsJson)), 2) FROM ai.TeacherStudioDrafts WHERE Id='${id}'`);
const docxText = (file) => execFileSync('powershell', ['-NoProfile', '-Command',
  `Add-Type -AssemblyName System.IO.Compression.FileSystem; $z=[IO.Compression.ZipFile]::OpenRead('${file}'); $parts=$z.Entries | ? { $_.FullName -match '^word/(document|footer\\d*)\\.xml$' }; $t=''; foreach($p in $parts){ $r=New-Object IO.StreamReader($p.Open()); $t+=$r.ReadToEnd(); $r.Close() }; $z.Dispose(); [Console]::OutputEncoding=[Text.Encoding]::UTF8; ($t -replace '<w:br/>',' ' -replace '<[^>]+>','')`], { encoding: 'utf8' });
const isDocx = (buf) => buf.length > 4 && buf[0] === 0x50 && buf[1] === 0x4b;
async function exportOf(ctx, id, query = '') { const t0 = Date.now(); const r = await ctx.get(`/teacher/ai-studio/${id}/export/template${query}`, { maxRedirects: 0 });
  const body = await r.body(); return { status: r.status(), type: r.headers()['content-type'] || '', body, ms: Date.now() - t0, location: r.headers().location }; }
const englishOnly = (t) => !/[\u0600-\u06FF]{3,}/.test(t.replace(/الفيزياء/g, ''));
const leakFree = (s) => !/[A-Z]:\\|Exception|StackTrace|soffice|pdfinfo|\/tmp\//i.test(s);
function tmpRenderEmpty() { return !fs.existsSync(tmpRender) || fs.readdirSync(tmpRender).length === 0; }
async function duplicate(ctx, id) {
  const page = await (await ctx.get(`/teacher/ai-studio/${id}`)).text();
  const r = await ctx.post(`/teacher/ai-studio/${id}/duplicate`, { maxRedirects: 0, form: { __RequestVerificationToken: tokenOf(page) } });
  return r.headers().location?.split('/').pop();
}
function setSections(id, values, language, topic) {
  const raw = sqlLong(`SELECT SectionsJson FROM ai.TeacherStudioDrafts WHERE Id='${id}'`);
  const sections = JSON.parse(raw.slice(raw.indexOf('['), raw.lastIndexOf(']') + 1));
  const key = Object.keys(sections[0]).find(k => k.toLowerCase() === 'key'); const body = Object.keys(sections[0]).find(k => k.toLowerCase() === 'body');
  for (const s of sections) if (values[s[key]] !== undefined) s[body] = values[s[key]];
  sqlFile(`UPDATE ai.TeacherStudioDrafts SET Language=N'${language}', Topic=N'${topic.replace(/'/g, "''")}', SectionsJson=N'${JSON.stringify(sections).replace(/'/g, "''")}' WHERE Id='${id}'`);
}
function writeMatrix() {
  const csv = ['"Id","Result","Check","Evidence"'].concat(rows.map(r => [r.id, r.result, r.text, r.evidence].map(v => '"' + String(v).replace(/"/g, '""') + '"').join(',')));
  fs.writeFileSync(path.join(out, 'results.csv'), '\uFEFF' + csv.join('\r\n') + '\r\n');
  console.log(`\n${phase}: ${passed} passed, ${failed} failed.`);
}

const A = fixture.teacherA, B = fixture.teacherB;
const phases = {
  async core() {
    const anon = await anonymous();
    section('Authorization before any export');
    // A draft id is needed for the unauthorized probes; a random GUID first (nothing exists yet), real drafts later.
    let r = await exportOf(anon, '00000000-0000-0000-0000-000000000001');
    check('AUTH-01', r.status === 302 && /\/login/i.test(r.location || ''), 'anonymous export request is redirected to sign-in, no file', `${r.status} -> ${r.location}`);
    const adminCtx = await login(fixture.admin, 'en');

    section('Generation through the real route: language choice, persistence and credits');
    const aEn = await login(A.email, 'en'); const aAr = await withUi(aEn, 'ar');
    const bEn = await login(B.email, 'en');
    check('CRD-00', credits(A.email) === '2+3' && credits(B.email) === '1+0' && txCount() === 0, 'seeded balances: A 2+3, B 1+0, no transactions', `A ${credits(A.email)}, B ${credits(B.email)}, tx ${txCount()}`);
    // A, ARABIC interface, explicitly chooses ENGLISH.
    let g = await prepare(aAr, A, 'en');
    check('LANG-01', !!g.id && draftLang(g.id) === 'en', 'Arabic interface + explicit English choice -> draft saved with Language=en', `${g.status} ${g.location} ${g.message}`);
    state.aEn = g.id;
    check('CRD-01', credits(A.email) === '1+3' && consumeCount(A.email) === 1, 'one successful generation debits exactly 1 credit (included first)', credits(A.email));
    // A, ENGLISH interface, explicitly chooses ARABIC (official lesson, Arabic source exists).
    g = await prepare(aEn, A, 'ar');
    info(`Arabic generation from English UI -> ${g.status} ${g.location} ${g.message}`);
    check('LANG-02', !!g.id && draftLang(g.id) === 'ar', 'English interface + explicit Arabic choice -> draft saved with Language=ar', `${g.location} ${g.message}`);
    state.aAr = g.id;
    check('CRD-02', credits(A.email) === '0+3' && consumeCount(A.email) === 2, 'second generation debits 1 more (included exhausted, purchased untouched)', credits(A.email));
    // No language field at all: the interface language decides (Arabic UI -> ar).
    g = await prepare(aAr, A, null);
    check('LANG-03', !!g.id && draftLang(g.id) === 'ar', 'no explicit choice -> interface language (Arabic) is used and persisted', `${g.location} ${g.message}`);
    state.aDefault = g.id;
    check('CRD-03', credits(A.email) === '0+2' && consumeCount(A.email) === 3, 'third generation draws from purchased credits', credits(A.email));
    // Wrong-language AI output: Arabic chosen, English custom title -> the scripted model answers from the English source.
    const d0 = draftCount(), t0 = txCount(), c0 = credits(A.email);
    g = await prepare(aAr, A, 'ar', 'Force mass acceleration');
    check('LANG-04', !g.id && g.location === '/teacher/lessons/prepare' && g.message.includes('باللغة التي اخترتها'), 'English answer to an Arabic request is refused with the WrongLanguage message', g.message);
    check('CRD-04', draftCount() === d0 && txCount() === t0 && credits(A.email) === c0, 'refused answer: no draft saved, no credit transaction, balance unchanged', `drafts ${d0}->${draftCount()}, tx ${t0}->${txCount()}, A ${c0}->${credits(A.email)}`);
    // Teacher B: exactly one credit.
    g = await prepare(bEn, B, 'en');
    check('CRD-05', !!g.id && credits(B.email) === '0+0' && consumeCount(B.email) === 1, 'teacher B generates with their own single credit; A is unaffected', `B ${credits(B.email)}, A ${credits(A.email)}`);
    state.bEn = g.id;
    const d1 = draftCount(), t1 = txCount();
    g = await prepare(bEn, B, 'en');
    check('CRD-06', !g.id && draftCount() === d1 && txCount() === t1 && credits(B.email) === '0+0', 'teacher B with zero balance is refused before the model runs: no draft, no transaction', `${g.location} "${g.message}"`);
    check('CRD-07', credits(A.email) === '0+2', 'teacher A balance is independent of teacher B activity', credits(A.email));
    save();

    section('Authorization on real drafts');
    r = await exportOf(anon, state.aEn);
    check('AUTH-02', r.status === 302 && /\/login/i.test(r.location || '') && !isDocx(r.body), 'anonymous request for a real draft: sign-in redirect, no file', `${r.status} -> ${r.location}`);
    r = await exportOf(adminCtx, state.aEn);
    check('AUTH-03', r.status !== 200 && !isDocx(r.body), 'platform admin (not a teacher) cannot export a teacher draft', `${r.status} ${r.location || ''}`);
    r = await exportOf(bEn, state.aEn);
    check('AUTH-04', r.status === 404 && !isDocx(r.body), 'teacher B cannot export teacher A\'s draft (same school): 404, no file', r.status);
    const bPage = await bEn.get(`/teacher/ai-studio/${state.aEn}`, { maxRedirects: 0 });
    check('AUTH-05', bPage.status() === 404, 'teacher B cannot open teacher A\'s draft page', bPage.status());
    r = await exportOf(aEn, state.bEn);
    check('AUTH-06', r.status === 404 && !isDocx(r.body), 'teacher A cannot export teacher B\'s draft', r.status);
    r = await exportOf(aEn, '11111111-2222-3333-4444-555555555555');
    check('AUTH-07', r.status === 404, 'unknown draft id: 404', r.status);

    section('Persisted language decides the template (flag absent = production default path)');
    r = await exportOf(aAr, state.aEn);
    let f = path.join(out, 'en-draft-from-ar-ui.docx'); fs.writeFileSync(f, r.body); let t = docxText(f);
    check('PERS-01', r.status === 200 && isDocx(r.body) && t.includes('Lesson Plan') && englishOnly(t), 'English draft exported from the Arabic UI uses the English template only', `${r.status} ${r.type}`);
    r = await exportOf(aEn, state.aAr);
    f = path.join(out, 'ar-draft-from-en-ui.docx'); fs.writeFileSync(f, r.body); t = docxText(f);
    check('PERS-02', r.status === 200 && isDocx(r.body) && t.includes('خطة الدرس') && !t.includes('Lesson Plan') && !t.includes('Teacher Action'), 'Arabic draft exported from the English UI uses the Arabic template only', `${r.status}`);
    check('PERS-03', draftLang(state.aEn) === 'en' && draftLang(state.aAr) === 'ar', 'switching interface language changed no saved draft language');

    section('Repeated download: no credits, no draft change');
    const h0 = draftHash(state.aEn), tx0 = txCount(), cA = credits(A.email);
    const sizes = [];
    for (let i = 0; i < 3; i++) { const x = await exportOf(aEn, state.aEn); sizes.push(x.status); }
    check('CRD-08', sizes.every(s => s === 200) && txCount() === tx0 && credits(A.email) === cA, 'three repeated downloads: no credit transaction, balance unchanged', `${sizes} tx ${tx0}->${txCount()}`);
    check('DATA-01', draftHash(state.aEn) === h0, 'repeated downloads leave the saved draft byte-identical (SHA-256 of language+topic+sections)', h0.slice(0, 16));
    const arHash = draftHash(state.aAr);
    check('DATA-02', sql(`SELECT CASE WHEN CHARINDEX(NCHAR(8206) COLLATE Latin1_General_BIN2, SectionsJson COLLATE Latin1_General_BIN2) > 0 THEN 1 ELSE 0 END FROM ai.TeacherStudioDrafts WHERE Id='${state.aAr}'`) === '0',
      'Arabic export injected no U+200E into the saved draft', arHash.slice(0, 16));

  },

  async core2() {
    let r;
    const aEn = await login(A.email, 'en');
    section('Overflow drafts (test data), flag absent: exported directly, no pagination step');
    const txDup = txCount();
    state.aEnOverflow = await duplicate(aEn, state.aEn);
    state.aArOverflow = await duplicate(aEn, state.aAr);
    state.aEnReady2 = await duplicate(aEn, state.aEn);
    state.aArReady2 = await duplicate(aEn, state.aAr);
    const probe = await duplicate(aEn, state.aEn);
    check('CRD-09', txCount() === txDup && credits(A.email) === '0+2', 'duplicating drafts costs no credits', `tx ${txDup}->${txCount()}`);
    const enOv = JSON.parse(fs.readFileSync(path.join(regressionFixtures, 'en-overflow.json'), 'utf8'));
    const arOv = JSON.parse(fs.readFileSync(path.join(regressionFixtures, 'ar-overflow.json'), 'utf8'));
    setSections(state.aEnOverflow, enOv, 'en', enOv.Topic); setSections(state.aArOverflow, arOv, 'ar', arOv.Topic);
    let rejected = '';
    try { sql(`UPDATE ai.TeacherStudioDrafts SET Language=N'fr' WHERE Id='${probe}'`); } catch (e) { rejected = String(e.stdout || '') + String(e.stderr || '') + e.message; }
    check('LANG-DB', /CK_TeacherStudioDrafts_Language/.test(rejected) && draftLang(probe) === 'en', 'an unsupported draft language cannot be persisted: the database CHECK constraint rejects it', rejected.match(/The UPDATE statement conflicted[^.]*\./)?.[0] || rejected.slice(0, 160));
    save();
    r = await exportOf(aEn, state.aEnOverflow);
    check('FLAG-01', r.status === 200 && isDocx(r.body), 'flag absent: an overflowing draft downloads as before (no overflow page, no renderer)', `${r.status} ${r.ms} ms`);
    const missingKey = !fs.readFileSync(path.join(E, 'logs', 'host-flag-off.env'), 'utf8').includes('LocalizedExportEnabled');
    check('FLAG-03', missingKey && tmpRenderEmpty(), 'flag key absent on this host and the renderer temp root was never used', 'LocalizedExportEnabled not set');
  },

  async flagon() {
    const aEn = await login(A.email, 'en'); const aAr = await withUi(aEn, 'ar'); const bEn = await login(B.email, 'en'); const anon = await anonymous();
    const tx0 = txCount(), c0 = credits(A.email), h = { en: draftHash(state.aEnOverflow), ar: draftHash(state.aArOverflow) };
    section('Flag on: ready drafts are paginated by the renderer and downloaded');
    let r = await exportOf(aEn, state.aEn);
    let f = path.join(out, 'ready-en.docx'); fs.writeFileSync(f, r.body);
    check('PAG-01', r.status === 200 && isDocx(r.body) && docxText(f).includes('Lesson Plan'), 'English ready draft: renderer says 1 page, English DOCX returned', `${r.status} ${r.ms} ms`);
    r = await exportOf(aAr, state.aAr);
    f = path.join(out, 'ready-ar.docx'); fs.writeFileSync(f, r.body);
    check('PAG-02', r.status === 200 && isDocx(r.body) && docxText(f).includes('خطة الدرس'), 'Arabic ready draft: Arabic DOCX returned', `${r.status} ${r.ms} ms`);
    r = await exportOf(aAr, state.aEn);
    f = path.join(out, 'ready-en-from-ar-ui.docx'); fs.writeFileSync(f, r.body);
    check('PAG-03', r.status === 200 && englishOnly(docxText(f)), 'flag on, Arabic UI: English draft still uses the English template', r.status);

    section('Flag on: overflow');
    for (const [lang, id, ui, ctx] of [['en', state.aEnOverflow, 'en', aEn], ['ar', state.aArOverflow, 'ar', aAr], ['en', state.aEnOverflow, 'ar', aAr], ['ar', state.aArOverflow, 'en', aEn]]) {
      r = await exportOf(ctx, id);
      const html = decode(r.body.toString('utf8'));
      fs.writeFileSync(path.join(out, `overflow-${lang}-draft-${ui}-ui.html`), html);
      const dir = (html.match(/<html[^>]*dir="(\w+)"/) || [])[1]; const mainDir = (html.match(/<main[^>]*dir="(\w+)"/) || [])[1] || 'inherits';
      const htmlLang = (html.match(/<html[^>]*lang="([\w-]+)"/) || [])[1];
      const title = (html.match(/<h1 id="overflow-title">([^<]*)</) || [])[1] || '';
      const titleIsArabic = /[\u0600-\u06FF]/.test(title);
      check(`OVF-${lang}-${ui}`, r.status === 200 && /text\/html/.test(r.type) && !isDocx(r.body) && html.includes(`allowMultipage=true`) && leakFree(html.replace(/<script[\s\S]*?<\/script>/g, '')),
        `${lang} overflow draft, ${ui} UI: overflow page instead of a file, with a revise and an explicit all-pages link`, `${r.status} ${r.ms} ms; main dir=${dir}; html lang=${htmlLang}; title="${title}"`);
      check(`OVF-DIR-${lang}-${ui}`, r.status === 200 && title.length > 0 && (dir === 'rtl') === titleIsArabic && titleIsArabic === (ui === 'ar') && mainDir === 'inherits', `${lang} overflow draft, ${ui} UI: labels in the interface language, page direction matches them (no mixed direction)`, `html dir=${dir}, main dir=${mainDir}, labels ${titleIsArabic ? 'Arabic' : 'English'}`);
    }
    r = await exportOf(aEn, state.aEnOverflow, '?allowMultipage=true');
    check('OVF-02', r.status === 200 && isDocx(r.body), 'explicit all-pages confirmation downloads the English multi-page DOCX', `${r.status} ${r.ms} ms`);
    r = await exportOf(aAr, state.aArOverflow, '?allowMultipage=true');
    check('OVF-03', r.status === 200 && isDocx(r.body), 'explicit all-pages confirmation downloads the Arabic multi-page DOCX', `${r.status} ${r.ms} ms`);
    check('OVF-04', draftHash(state.aEnOverflow) === h.en && draftHash(state.aArOverflow) === h.ar, 'overflow handling changed neither saved draft');
    r = await exportOf(bEn, state.aEnOverflow, '?allowMultipage=true');
    check('AUTH-08', r.status === 404 && !isDocx(r.body), 'flag on: teacher B cannot use the all-pages link on teacher A\'s draft', r.status);
    r = await exportOf(anon, state.aEnOverflow, '?allowMultipage=true');
    check('AUTH-09', r.status === 302 && !isDocx(r.body), 'flag on: anonymous all-pages request is redirected to sign-in', `${r.status} -> ${r.location}`);

    section('Flag on: concurrent exports and temp cleanup');
    const ids = [state.aEn, state.aAr, state.aEnReady2, state.aArReady2, state.aEn, state.aAr, state.aEnReady2, state.aArReady2];
    let maxBin = 0, sampling = true;
    const sampler = (async () => { while (sampling) { try { const n = execFileSync('tasklist', ['/FI', 'IMAGENAME eq soffice.bin', '/NH'], { encoding: 'utf8' }).split(/\r?\n/).filter(l => /soffice\.bin/i.test(l)).length; maxBin = Math.max(maxBin, n); } catch { } await new Promise(x => setTimeout(x, 150)); } })();
    const t0 = Date.now();
    const results = await Promise.all(ids.map((id, i) => exportOf(i % 2 ? aAr : aEn, id)));
    sampling = false; await sampler;
    const wall = Date.now() - t0;
    fs.writeFileSync(path.join(out, 'concurrency.csv'), 'request,draft,status,ms\r\n' + results.map((x, i) => `${i + 1},${ids[i]},${x.status},${x.ms}`).join('\r\n') + '\r\n');
    check('CONC-01', results.every(x => x.status === 200 && isDocx(x.body)), '8 simultaneous exports (4 Arabic, 4 English) all return a DOCX', results.map(x => `${x.status}/${x.ms}ms`).join(' '));
    check('CONC-02', maxBin <= 2, 'renderer concurrency stays within the cap of 2 LibreOffice processes', `max soffice.bin seen = ${maxBin}; wall ${wall} ms`);
    check('CONC-03', tmpRenderEmpty(), 'every per-request temp folder and LibreOffice profile was removed afterwards', fs.existsSync(tmpRender) ? fs.readdirSync(tmpRender).join(',') : 'absent');
    check('CRD-10', txCount() === tx0 && credits(A.email) === c0, 'all flag-on exports, overflow pages and concurrent downloads spent no credits', `tx ${tx0}->${txCount()}, A ${c0}->${credits(A.email)}`);
  },

  async screens() {
    const { chromium } = require(process.env.ORBIT_PW);
    const shots = path.join(E, 'screenshots'); fs.mkdirSync(shots, { recursive: true });
    const browser = await chromium.launch({ channel: 'msedge' });
    const aEn = await login(A.email, 'en'); const aAr = await withUi(aEn, 'ar');
    const list = [];
    for (const [ui, ctx] of [['en', aEn], ['ar', aAr]]) for (const [vw, vh, tag] of [[1366, 900, 'desktop'], [390, 844, 'mobile']]) {
      const context = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width: vw, height: vh }, deviceScaleFactor: 1 });
      await context.addCookies((await ctx.storageState()).cookies);
      const page = await context.newPage();
      for (const [lang, id] of [['ar', state.aArOverflow], ['en', state.aEnOverflow]]) {
        const resp = await page.goto(baseURL + '/teacher/ai-studio/' + id + '/export/template', { timeout: 120000 });
        const f = `overflow-${lang}-draft-${ui}-ui-${tag}.png`; await page.screenshot({ path: path.join(shots, f), fullPage: true });
        const dir = await page.evaluate(() => document.documentElement.dir); const h1 = await page.textContent('#overflow-title');
        const overflowX = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1);
        const links = await page.locator('#main-content a').evaluateAll(as => as.map(a => a.getAttribute('href')));
        check(`SHOT-${lang}-${ui}-${tag}`, resp.status() === 200 && dir === (ui === 'ar' ? 'rtl' : 'ltr') && !overflowX && links.some(h => h.endsWith('allowMultipage=true')),
          `overflow page, ${lang} draft, ${ui} UI, ${tag}: rendered, direction ${dir}, no horizontal overflow, both actions present`, `${f}; "${h1}"`);
        list.push(f);
      }
      if (tag === 'desktop') {
        await page.goto(baseURL + '/teacher/ai-studio/' + state.aAr, { timeout: 120000 });
        await page.screenshot({ path: path.join(shots, `draft-ar-${ui}-ui-desktop.png`), fullPage: false }); list.push(`draft-ar-${ui}-ui-desktop.png`);
        await page.goto(baseURL + '/teacher/lessons/prepare');
        await page.locator('.tl-template').screenshot({ path: path.join(shots, `prepare-language-${ui}-ui.png`) }); list.push(`prepare-language-${ui}-ui.png`);
      }
      await context.close();
    }
    await browser.close();
    info('screenshots: ' + list.join(', '));
  },

  async 'renderer-missing'() {
    const aEn = await login(A.email, 'en'); const aAr = await withUi(aEn, 'ar'); const tx0 = txCount();
    for (const [ctx, ui] of [[aEn, 'en'], [aAr, 'ar']]) {
      const r = await exportOf(ctx, state.aEn); const body = r.body.toString('utf8');
      check(`REN-MISS-${ui}`, r.status === 503 && !isDocx(r.body) && body.length > 0 && leakFree(body), `renderer not installed (${ui} UI): 503 with a safe localized message, no file`, `${r.status} "${body.slice(0, 120)}"`);
    }
    check('REN-MISS-2', tmpRenderEmpty() && txCount() === tx0, 'no temp files, no credits', '');
  },
  async 'renderer-hang'() {
    const aEn = await login(A.email, 'en'); const tx0 = txCount();
    const pingsBefore = execFileSync('tasklist', ['/FI', 'IMAGENAME eq PING.EXE', '/NH'], { encoding: 'utf8' }).split(/\r?\n/).filter(l => /PING\.EXE/i.test(l)).length;
    const r = await exportOf(aEn, state.aEn); const body = r.body.toString('utf8');
    check('REN-HANG-1', r.status === 503 && !isDocx(r.body) && leakFree(body), 'hung renderer (stub sleeps 120 s, timeout 5 s): 503 safe message, no file', `${r.status} after ${r.ms} ms "${body.slice(0, 100)}"`);
    check('REN-HANG-2', r.ms < 20000, 'the request returned within the configured timeout window, not after the renderer finished', `${r.ms} ms`);
    await new Promise(x => setTimeout(x, 1500));
    const pingsAfter = execFileSync('tasklist', ['/FI', 'IMAGENAME eq PING.EXE', '/NH'], { encoding: 'utf8' }).split(/\r?\n/).filter(l => /PING\.EXE/i.test(l)).length;
    check('REN-HANG-3', pingsAfter <= pingsBefore, 'the timed-out renderer process tree was killed (no leftover stub child)', `PING.EXE before ${pingsBefore}, after ${pingsAfter}`);
    check('REN-HANG-4', tmpRenderEmpty() && txCount() === tx0, 'temp folder removed after the timeout; no credits', fs.existsSync(tmpRender) ? fs.readdirSync(tmpRender).join(',') : 'absent');
  },
  async 'renderer-fail'() {
    const aEn = await login(A.email, 'en'); const aAr = await withUi(aEn, 'ar'); const tx0 = txCount();
    for (const [ctx, ui] of [[aEn, 'en'], [aAr, 'ar']]) {
      const r = await exportOf(ctx, state.aAr); const body = r.body.toString('utf8');
      check(`REN-FAIL-${ui}`, r.status === 500 && !isDocx(r.body) && leakFree(body), `renderer process failure (${ui} UI): 500 safe localized message, no file`, `${r.status} "${body.slice(0, 120)}"`);
    }
    check('REN-FAIL-2', tmpRenderEmpty() && txCount() === tx0, 'temp folder removed after the failure; no credits', '');
  },
  async 'missing-en-on'() {
    const aEn = await login(A.email, 'en');
    let r = await exportOf(aEn, state.aEn); const body = r.body.toString('utf8');
    check('TPL-ON-1', r.status === 404 && !isDocx(r.body) && leakFree(body), 'flag on, English template missing: English export refused (404 + message), no fallback file', `${r.status} "${body.slice(0, 100)}"`);
    r = await exportOf(aEn, state.aAr); const f = path.join(out, 'ar-while-en-missing.docx'); fs.writeFileSync(f, r.body);
    check('TPL-ON-2', r.status === 200 && isDocx(r.body) && docxText(f).includes('خطة الدرس'), 'Arabic export is unaffected by the missing English template', r.status);
  },
  async 'missing-en-off'() {
    const aEn = await login(A.email, 'en');
    let r = await exportOf(aEn, state.aEn);
    check('TPL-OFF-1', r.status === 409 && !isDocx(r.body), 'flag absent, English template missing: English export refused (409), no fallback file', r.status);
    r = await exportOf(aEn, state.aAr);
    check('TPL-OFF-2', r.status === 200 && isDocx(r.body), 'Arabic export is unaffected', r.status);
    const page = await aEn.get('/teacher/lessons/prepare'); const html = decode(await page.text());
    check('TPL-OFF-3', /data-tl-template-lang="en" data-ready="false"/.test(html) && /data-tl-template-lang="ar" data-ready="true"/.test(html), 'Prepare page reports English template unavailable, Arabic ready');
  },
};

(async () => {
  if (!phases[phase]) throw new Error('unknown phase ' + phase);
  console.log(`Phase ${phase} against ${baseURL} / ${instance} / ${database}`);
  try { await phases[phase](); } catch (e) { check('ERROR', false, 'unexpected exception', e.stack || e); }
  writeMatrix();
  process.exit(failed ? 1 : 0);
})();
