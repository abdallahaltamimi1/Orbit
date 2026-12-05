// Phase 5.2.6 focused live check of the verification fixes (rate limit scope, theme script, citation version, loading hooks).
//   node tests/student-ai-limits-phase526.cjs <fixture.json>
// Needs the isolated host (scripted model + verification quota, 60 chat/AI actions per minute) and knowledge seeded by
// "node tests/chatbot-phase525.cjs <fixture.json> seed". Environment: ORBIT_UI_PASSWORD, ORBIT_PW, ORBIT_UI_URL (default https://localhost:5525).
const assert = require('node:assert/strict');
const fs = require('node:fs');
const { execFileSync } = require('node:child_process');
const { request } = require(process.env.ORBIT_PW || 'playwright');

const fixture = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
const baseURL = process.env.ORBIT_UI_URL || 'https://localhost:5525';
const database = 'ORBIT_Phase524_SchoolAi_20261205';
const instance = '(localdb)\\ORBIT_Phase524_SchoolAi_20261205';
const sql = (statement) => execFileSync('sqlcmd', ['-S', instance, '-E', '-C', '-I', '-b', '-h', '-1', '-W', '-d', database, '-Q',
  `SET NOCOUNT ON; IF DB_NAME()<>N'${database}' THROW 51000,'Wrong database',1; ` + statement], { encoding: 'utf8' }).trim();
let passed = 0;
const check = (condition, text) => { assert.ok(condition, 'FAILED: ' + text); passed++; console.log('  PASS  ' + text); };

async function login(email) {
  const ctx = await request.newContext({ baseURL, ignoreHTTPSErrors: true });
  const token = (await (await ctx.get('/login')).text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
  const response = await ctx.post('/login', { maxRedirects: 0, form: { Email: email, Password: process.env.ORBIT_UI_PASSWORD, __RequestVerificationToken: token } });
  assert.equal(response.status(), 302, 'login');
  return ctx;
}
const tokenOf = (html) => html.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];

(async () => {
  sql(`UPDATE ai.FeatureSwitches SET IsEnabled=1 WHERE Feature='StudentLearning'`);
  const student = await login(fixture.studentA);
  const other = await login(fixture.studentB);

  console.log('\n== Pages: theme script, loading hooks, ordinary reads are never rate limited ==');
  let page = await (await student.get('/student/ai-learning')).text();
  check(page.includes('/shared/public-appearance.js'), 'the learning entry page loads the saved-theme script (theme survives redirects)');
  let token = tokenOf(page);
  const start = await student.post('/student/ai-learning/start', { maxRedirects: 0, form: { nodeId: fixture.physics1, topic: 'السرعة المتجهة', mode: 'Smart', __RequestVerificationToken: token } });
  check(start.status() === 302 && /\/student\/ai-learning\/[0-9a-f-]{36}$/.test(start.headers().location), 'a student starts a session');
  const sessionPath = new URL(start.headers().location, baseURL).pathname;
  page = await (await student.get(sessionPath)).text();
  check(page.includes('/shared/public-appearance.js') && page.includes('data-sa-working=') && page.includes('data-sa-cancel='), 'the session page has the theme script and the loading/cancel texts');
  token = tokenOf(page);
  let limited = 0;
  for (let i = 0; i < 80; i++) if ((await student.get(sessionPath)).status() === 429) limited++;
  check(limited === 0, '80 ordinary page reads in a minute are never rate limited');

  console.log('\n== Model-calling actions keep their limit; protections are intact ==');
  const post = (ctx, path, form, withToken = true) => ctx.post(path, { maxRedirects: 0, form: withToken ? { ...form, __RequestVerificationToken: token } : form });
  check((await post(student, `${sessionPath}/explain`, {}, false)).status() === 400, 'a model action without the anti-forgery token is rejected');
  const explain = await post(student, `${sessionPath}/explain`, {});
  check(explain.status() === 302, 'the explanation request is accepted');
  page = await (await student.get(sessionPath)).text();
  check(/· v\d+ ·/.test(page) && !page.includes('v@citation'), 'citations show the version as a number (v1), not template text');
  check(!/answer key|مفتاح الإجابة/i.test(page) && !page.includes('أربعة أمتار'), 'no teacher answer key text reaches the student page');
  let answersLimited = 0, generated = 0, generatedLimited = 0;
  for (let i = 0; i < 70; i++) {
    const r = await post(student, `${sessionPath}/follow-up`, { question: 'ما هي السرعة المتجهة؟' });
    generated++;
    if (r.status() === 429) generatedLimited++;
  }
  check(generatedLimited > 0, `repeated model calls are still limited per student (${generatedLimited} of ${generated} answered 429)`);
  for (let i = 0; i < 5; i++) if ((await post(student, `${sessionPath}/answer`, { number: 1, answer: 'x' })).status() === 429) answersLimited++;
  check(answersLimited === 0, 'practice answers (no model call) are not counted by that limit');
  check((await student.get(sessionPath)).status() === 200, 'reading the session still works while model calls are limited');
  check((await other.get('/student/ai-learning')).status() === 200, 'another student is not affected');
  check((await other.get(sessionPath, { maxRedirects: 0 })).status() === 404, 'another student cannot open this student\'s session (cross-student denial)');
  check((await post(other, `${sessionPath}/explain`, {}, false)).status() !== 302, 'nor act on it');

  console.log(`\n${passed} focused Student AI checks passed.`);
  await student.dispose(); await other.dispose();
})().catch((error) => { console.error(error.message || error); process.exit(1); });
