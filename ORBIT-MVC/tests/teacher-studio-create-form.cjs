// Teacher AI Studio "new lesson" form: a wrong or missing field is explained inside the form (never a bare HTTP 400), the typed values
// are kept, and the real generation workflow still starts for a valid request. Live HTTPS + Edge browser checks.
//   node tests/teacher-studio-create-form.cjs <teacher-fixture.json> <screenshot-folder>
// Needs the isolated catalog of tests/TeacherStudioUiFixture and a host started in the isolated environment with the scripted model
// (Orbit__Ai__Verification__Enabled=true). Environment: ORBIT_UI_PASSWORD, ORBIT_PW (path of playwright), ORBIT_UI_URL (default https://localhost:5527).
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const { request, chromium } = require(process.env.ORBIT_PW || 'playwright');

const fixture = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
const shots = process.argv[3];
if (shots) fs.mkdirSync(shots, { recursive: true });
const baseURL = process.env.ORBIT_UI_URL || 'https://localhost:5527';
const database = 'ORBIT_Phase527_TeacherAi_20261205';
const instance = '(localdb)\\ORBIT_Phase527_TeacherAi_20261205';
const sql = (statement) => execFileSync('sqlcmd', ['-S', instance, '-E', '-C', '-I', '-b', '-h', '-1', '-W', '-d', database, '-Q',
  `SET NOCOUNT ON; IF DB_NAME()<>N'${database}' THROW 51000,'Wrong database',1; ` + statement], { encoding: 'utf8' }).trim();
let passed = 0;
const check = (condition, text) => { assert.ok(condition, 'FAILED: ' + text); passed++; console.log('  PASS  ' + text); };
const section = (title) => console.log(`\n== ${title} ==`);
const cookies = (lang) => [{ name: '.AspNetCore.Culture', value: encodeURIComponent(`c=${lang}|uic=${lang}`), domain: 'localhost', path: '/', expires: -1, httpOnly: false, secure: false, sameSite: 'Lax' }];
const tokenOf = (html) => html.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)?.[1];
const text = (html) => html.replace(/<script[\s\S]*?<\/script>/g, ' ').replace(/<[^>]+>/g, ' ').replace(/&#x([0-9a-f]+);/gi, (_, h) => String.fromCodePoint(parseInt(h, 16))).replace(/&quot;/g, '"').replace(/\s+/g, ' ');
// Razor writes Arabic and quotes as HTML entities; compare what a person would read.
const decode = (s) => s.replace(/&#x([0-9a-f]+);/gi, (_, h) => String.fromCodePoint(parseInt(h, 16))).replace(/&#(d+);/g, (_, d) => String.fromCodePoint(+d)).replace(/&quot;/g, '"').replace(/&amp;/g, '&');
const attr = (html, id, name) => { const tag = html.match(new RegExp(`<[a-z]+[^>]*id="${id}"[^>]*>`))?.[0] ?? ''; const value = tag.match(new RegExp(`${name}="([^"]*)"`))?.[1]; return value === undefined ? undefined : decode(value); };

async function login(email, lang) {
  const ctx = await request.newContext({ baseURL, ignoreHTTPSErrors: true, storageState: { cookies: cookies(lang), origins: [] }, timeout: 120000 });
  const token = tokenOf(await (await ctx.get('/login')).text());
  const response = await ctx.post('/login', { maxRedirects: 0, form: { Email: email, Password: process.env.ORBIT_UI_PASSWORD, __RequestVerificationToken: token } });
  assert.equal(response.status(), 302, 'login ' + email);
  return ctx;
}
/** Posts the lesson form exactly as the browser would and follows the one redirect, returning where it went and the page it shows. */
async function submit(ctx, fields, withToken = true) {
  const page = await (await ctx.get('/teacher/ai-studio')).text();
  const body = { Workflow: 'Create', Topic: 'Force mass acceleration', DurationMinutes: '45', Language: 'en', Strategy: 'recommend', Format: 'docx', NodeId: fixture.lesson, ...fields };
  const response = await ctx.post('/teacher/ai-studio/generate', { maxRedirects: 0, form: { ...body, __RequestVerificationToken: withToken ? tokenOf(page) : '' } });
  const location = response.headers().location;
  const html = location ? await (await ctx.get(location)).text() : await response.text();
  return { status: response.status(), location, html };
}
const alertOf = (html) => decode(html.match(/id="tai-status"[^>]*>([^<]*)</)?.[1] ?? '');
const errorOf = (html, id) => decode(html.match(new RegExp(`id="${id}"[^>]*>([^<]*)<`))?.[1] ?? '').trim();
const draftCount = () => Number(sql('SELECT COUNT(*) FROM ai.TeacherStudioDrafts'));

(async () => {
  const en = await login(fixture.schoolTeacher, 'en');
  const ar = await login(fixture.schoolTeacher, 'ar');

  section('The reported failure: no lesson chosen is explained in the form, not a bare 400');
  let r = await submit(en, { NodeId: '', Topic: 'Newton and friction', DurationMinutes: '60', Strategy: 'inquiry', Format: 'pptx', Workflow: 'Prepare' });
  check(r.status === 302 && r.location === '/teacher/ai-studio', 'the request is answered with a redirect back to the form (no HTTP 400)');
  check(errorOf(r.html, 'tai-node-error') === 'Choose a lesson from the curriculum before generating.', 'the form shows the English message next to the lesson choice');
  check(attr(r.html, 'tai-topic', 'value') === 'Newton and friction' && attr(r.html, 'tai-duration', 'value') === '60', 'the topic and duration the teacher typed are still in the form');
  check(/value="Prepare"[^>]*checked/.test(r.html) && /value="inquiry" selected/.test(r.html) && /value="pptx" selected/.test(r.html), 'the workflow, strategy and format choices are kept too');
  check(alertOf(r.html) === 'Check the lesson fields and try again.', 'a general message at the top of the form says to check the fields');
  r = await submit(ar, { NodeId: '' });
  check(r.status === 302 && errorOf(r.html, 'tai-node-error') === 'اختر درسًا من المنهج قبل إنشاء المسودة.', 'in Arabic the same message appears in Arabic');
  check(draftCount() === 0, 'nothing reached the AI service: no draft was created');

  section('Every other field is explained too, with the typed text kept');
  r = await submit(en, { Topic: 'x' });
  check(errorOf(r.html, 'tai-topic-error').startsWith('Enter a topic') && attr(r.html, 'tai-topic', 'value') === 'x', 'a one-letter topic is explained and kept');
  r = await submit(en, { Topic: '' });
  check(errorOf(r.html, 'tai-topic-error').startsWith('Enter a topic'), 'an empty topic is explained');
  for (const bad of ['5', '241', 'abc', '']) {
    r = await submit(en, { DurationMinutes: bad });
    check(errorOf(r.html, 'tai-duration-error').startsWith('Enter a duration') && attr(r.html, 'tai-duration', 'value') === bad, `duration "${bad}" is explained and kept as typed`);
  }
  for (const [field, value] of [['Language', 'fr'], ['Strategy', 'magic'], ['Format', 'exe'], ['Workflow', 'Delete']]) {
    r = await submit(en, { [field]: value });
    check(r.status === 302 && errorOf(r.html, 'tai-choice-error').startsWith('Choose one of the options'), `an invalid ${field} (${value}) is explained`);
  }
  r = await submit(ar, { Topic: 'x', DurationMinutes: '1' });
  check(errorOf(r.html, 'tai-topic-error').startsWith('اكتب موضوعًا') && errorOf(r.html, 'tai-duration-error').startsWith('اكتب مدة'), 'two wrong fields at once are both explained in Arabic');
  r = await submit(en, { NodeId: 'not-a-guid' });
  check(errorOf(r.html, 'tai-node-error').startsWith('Choose a lesson'), 'a lesson id that is not even an id is explained as a missing lesson');
  r = await submit(en, { NodeId: '11111111-1111-1111-1111-111111111111' });
  check(alertOf(r.html) === 'Choose an active approved curriculum lesson.' && attr(r.html, 'tai-topic', 'value') === 'Force mass acceleration', 'a lesson that does not exist is refused by the service with its own message, values kept');
  const unit = sql(`SELECT TOP 1 CAST(Id AS varchar(40)) FROM ai.CurriculumNodes WHERE Kind='Unit'`);
  r = await submit(en, { NodeId: unit });
  check(alertOf(r.html) === 'Choose an active approved curriculum lesson.', 'a curriculum unit (not a lesson) is refused the same way');
  check(draftCount() === 0, 'still no draft and no AI call for any of these');

  section('Protections are unchanged');
  r = await submit(en, {}, false);
  check(r.status === 400, 'without the anti-forgery token the request is still rejected (400)');
  const visitor = await request.newContext({ baseURL, ignoreHTTPSErrors: true });
  const visitorPost = await visitor.post('/teacher/ai-studio/generate', { maxRedirects: 0, form: { NodeId: fixture.lesson, Topic: 'Force mass acceleration' } });
  check(visitorPost.status() === 302 && /login/i.test(visitorPost.headers().location), 'a visitor who is not signed in is sent to sign in');

  section('A valid request starts the real generation workflow (Create and Prepare, English and Arabic)');
  r = await submit(en, { Workflow: 'Create' });
  check(r.status === 302 && /\/teacher\/ai-studio\/[0-9a-f-]{36}$/.test(r.location), 'English Create: a draft is created and the browser goes to it');
  check(sql(`SELECT COUNT(*) FROM ai.TeacherStudioDrafts WHERE Workflow='Create' AND Language='en'`) === '1', 'the draft is stored as an English Create lesson');
  r = await submit(ar, { Workflow: 'Prepare', Language: 'ar', Topic: 'Force mass acceleration' });
  check(r.status === 302 && /\/teacher\/ai-studio\/[0-9a-f-]{36}$/.test(r.location), 'Arabic Prepare (Arabic interface and Arabic output): a draft is created');
  check(sql(`SELECT COUNT(*) FROM ai.TeacherStudioDrafts WHERE Workflow='Prepare' AND Language='ar'`) === '1', 'the draft is stored as an Arabic Prepare lesson');
  r = await submit(en, { Workflow: 'Prepare' });
  check(/\/teacher\/ai-studio\/[0-9a-f-]{36}$/.test(r.location), 'English Prepare works too');
  r = await submit(ar, { Workflow: 'Create', Language: 'ar' });
  check(/\/teacher\/ai-studio\/[0-9a-f-]{36}$/.test(r.location), 'Arabic Create works too');

  section('No approved source for the topic gives an accurate message and keeps the form');
  r = await submit(en, { Topic: 'Photosynthesis in leaves' });
  check(r.status === 302 && alertOf(r.html).startsWith('No approved source for this lesson covers the requested topic') && attr(r.html, 'tai-topic', 'value') === 'Photosynthesis in leaves',
    'English: "no approved source covers the topic", with the topic kept');
  r = await submit(ar, { Topic: 'البناء الضوئي في الأوراق', Language: 'ar' });
  check(alertOf(r.html).startsWith('لا يغطي أي مصدر معتمد') && attr(r.html, 'tai-topic', 'value') === 'البناء الضوئي في الأوراق', 'Arabic: the same explanation in Arabic, topic kept');
  const before = draftCount();
  check(before === 4, 'those two requests created no draft');

  section('Provider failure and time-out are explained in the form (scripted failure markers)');
  r = await submit(en, { Topic: 'Force mass acceleration F.A.I.L.D.O.W.N' });
  check(alertOf(r.html) === 'The AI service is temporarily unavailable.' && attr(r.html, 'tai-topic', 'value').includes('F.A.I.L'), 'provider down: friendly message, values kept');
  r = await submit(ar, { Topic: 'Force mass acceleration F.A.I.L.T.I.M.E', Language: 'ar' });
  check(alertOf(r.html) === 'انتهت مهلة الطلب. حاول مرة أخرى.', 'time-out in Arabic: the Arabic message');
  r = await submit(en, { Topic: 'Force mass acceleration F.A.I.L.T.I.M.E' });
  check(alertOf(r.html) === 'The request timed out. Please try again.', 'time-out in English: "The request timed out. Please try again."');
  check(draftCount() === before, 'failures created no draft');

  section('No curriculum lessons at all (as in an empty development database)');
  sql(`UPDATE ai.CurriculumNodes SET IsActive=0 WHERE Kind='Lesson'`);
  try {
    let html = await (await en.get('/teacher/ai-studio')).text();
    check(text(html).includes('No curriculum lessons are available yet') && /id="tai-node-id"/.test(html) && /data-explorer-open[^>]*disabled/.test(html), 'the page says no lessons exist and the lesson button is disabled');
    check(/<button class="tai-button ai" type="submit" disabled/.test(html), 'Generate is disabled until a lesson exists');
    html = await (await ar.get('/teacher/ai-studio')).text();
    check(text(html).includes('لا توجد دروس في المنهج متاحة بعد'), 'the Arabic page says it in Arabic');
    r = await submit(en, {});
    check(r.status === 302 && alertOf(r.html) === 'Choose an active approved curriculum lesson.', 'a request for an inactive lesson is refused by the service (no 400)');
  } finally { sql(`UPDATE ai.CurriculumNodes SET IsActive=1 WHERE Kind='Lesson'`); }

  section('In the browser: loading state, cancel, and the lesson check before sending');
  const browser = await chromium.launch({ channel: 'msedge' });
  try {
    for (const config of [{ tag: 'en-desktop-light', locale: 'en', theme: 'light', width: 1280, height: 900 }, { tag: 'ar-phone-dark', locale: 'ar', theme: 'dark', width: 390, height: 844 }]) {
      const context = await browser.newContext({ baseURL, ignoreHTTPSErrors: true, viewport: { width: config.width, height: config.height }, isMobile: config.width < 600 });
      await context.addInitScript((value) => { try { localStorage.setItem('orbitTheme', value); } catch {} }, config.theme);
      const page = await context.newPage();
      const errors = [];
      page.on('pageerror', (error) => errors.push(error.message));
      await page.goto(`/culture?culture=${config.locale}&returnUrl=/login`);
      await page.fill('input[name="Email"]', fixture.schoolTeacher);
      await page.fill('input[name="Password"]', process.env.ORBIT_UI_PASSWORD);
      await Promise.all([page.waitForURL((url) => !url.pathname.startsWith('/login')), page.click('button[type="submit"]')]);
      await page.goto('/teacher/ai-studio');
      const requests = [];
      page.on('request', (request) => { if (request.method() === 'POST') requests.push(request.url()); });
      await page.fill('#tai-topic', 'Force mass acceleration');
      await page.click('.tai-composer button[type="submit"]');
      await page.waitForTimeout(300);
      check(await page.locator('#tai-node-error').isVisible() && requests.length === 0, `${config.tag}: with no lesson chosen the page shows the message and sends nothing`);
      check(await page.evaluate(() => document.activeElement?.hasAttribute('data-explorer-open')), `${config.tag}: focus moves to the lesson button`);
      if (shots) await page.screenshot({ path: path.join(shots, `${config.tag}-no-lesson.png`), fullPage: true });
      await page.click('[data-explorer-open]');
      await page.waitForSelector('#tai-explorer[open]');
      await page.click('#tai-explorer [data-node]');
      check(await page.locator('#tai-node-error').isHidden() && (await page.locator('#tai-node-id').inputValue()) === fixture.lesson, `${config.tag}: choosing a lesson clears the message and fills the lesson`);
      // Loading + cancel: the scripted slow marker keeps the request busy for 8 seconds. While a page load is pending the test tool waits
      // for it before every click, so the person's "Cancel" click is made by a timer inside the page, 2 seconds after sending.
      await page.fill('#tai-topic', 'Force mass acceleration S.L.O.W.W.O.R.D');
      const drafts = draftCount();
      await page.evaluate(() => {
        // At 1 s: note what the page shows while generating. At 2 s: press Cancel.
        setTimeout(() => sessionStorage.setItem('taiLoading', JSON.stringify({ status: document.querySelector('form[data-ai-form] [role="status"]')?.textContent.trim() ?? '',
          cancel: document.querySelector('form[data-ai-form] [role="status"] + button')?.textContent.trim() ?? '', generate: document.querySelector('.tai-composer button[type="submit"]')?.disabled })), 1000);
        setTimeout(() => document.querySelector('form[data-ai-form] [role="status"] + button')?.click(), 2000);
      });
      await page.click('.tai-composer button[type="submit"]');
      await page.waitForFunction(() => document.querySelector('#tai-topic')?.value === '' && !document.querySelector('form[data-ai-form] [role="status"]') && sessionStorage.getItem('taiLoading'), null, { timeout: 20000 });
      const loading = JSON.parse(await page.evaluate(() => sessionStorage.getItem('taiLoading')));
      await page.evaluate(() => sessionStorage.removeItem('taiLoading'));
      check(loading.status.length > 5 && loading.cancel === (config.locale === 'ar' ? 'إلغاء' : 'Cancel') && loading.generate === true,
        `${config.tag}: while generating, the status line "${loading.status}" and a Cancel button show, and Generate is disabled`);
      check(!(await page.locator('#tai-status').count()), `${config.tag}: Cancel returns to a clean form`);
      await page.waitForTimeout(9000);   // let the abandoned scripted request finish on the server
      check(draftCount() === drafts, `${config.tag}: the cancelled request created no draft`);
      // A real submission through the browser ends on the draft page.
      await page.click('[data-explorer-open]'); await page.waitForSelector('#tai-explorer[open]'); await page.click('#tai-explorer [data-node]');
      await page.fill('#tai-topic', 'Force mass acceleration');
      await Promise.all([page.waitForURL(/\/teacher\/ai-studio\/[0-9a-f-]{36}$/, { timeout: 60000 }), page.click('.tai-composer button[type="submit"]')]);
      check(true, `${config.tag}: a valid browser submission opens the new draft`);
      check(errors.length === 0, `${config.tag}: no script errors` + (errors.length ? ': ' + errors[0] : ''));
      await context.close();
    }
  } finally { await browser.close(); }

  console.log(`\n${passed} Teacher Studio create-form checks passed.`);
  await Promise.all([en.dispose(), ar.dispose(), visitor.dispose()]);
})().catch((error) => { console.error(error.message || error); process.exit(1); });
