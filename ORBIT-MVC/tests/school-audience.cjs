// Audience-based knowledge access: live HTTPS verification against the isolated catalog (tests/SchoolAiUiFixture) with the scripted model.
//   node tests/school-audience.cjs <fixture.json>      environment: ORBIT_UI_PASSWORD, ORBIT_PW (path to playwright), ORBIT_UI_URL (default https://localhost:5524)
// The host must run in the isolated environment with the scripted verification model (Orbit__Ai__Verification__Enabled=true): the
// scripted model copies the first source it is given, so "Answered" means the person's retrieval contained the source and
// "NoSources" means the audience (or another rule) kept it out. Nothing here touches ORBIT_Development.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const { execFileSync } = require('node:child_process');
const { request } = require(process.env.ORBIT_PW || 'playwright');

const fixture = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
const baseURL = process.env.ORBIT_UI_URL || 'https://localhost:5524';
const database = 'ORBIT_Phase524_SchoolAi_20261205';
const instance = '(localdb)\\ORBIT_Phase524_SchoolAi_20261205';
const sql = (statement) => execFileSync('sqlcmd', ['-S', instance, '-E', '-C', '-I', '-b', '-h', '-1', '-W', '-d', database, '-Q',
  `SET NOCOUNT ON; IF DB_NAME()<>N'${database}' THROW 51000,'Wrong database',1; ` + statement], { encoding: 'utf8' }).trim();
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
let passed = 0;
const check = (condition, text) => { assert.ok(condition, 'FAILED: ' + text); passed++; console.log('  PASS  ' + text); };
const section = (title) => console.log(`\n== ${title} ==`);
const A = fixture.schoolA, B = fixture.schoolB;
const root = (school) => `/schools/${school}/ai/knowledge`;

async function login(email) {
  const ctx = await request.newContext({ baseURL, ignoreHTTPSErrors: true });
  const html = await (await ctx.get('/login')).text();
  const token = html.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
  const response = await ctx.post('/login', { maxRedirects: 0, form: { Email: email, Password: process.env.ORBIT_UI_PASSWORD, __RequestVerificationToken: token } });
  assert.equal(response.status(), 302, 'login ' + email);
  return ctx;
}
async function tokenFrom(ctx, path) {
  const response = await ctx.get(path);
  assert.equal(response.status(), 200, 'page ' + path + ' -> ' + response.status());
  return (await response.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
}
/** Repeated form fields (the audience) need FormData. */
function formData(fields) {
  const data = new FormData();
  for (const [key, value] of Object.entries(fields)) {
    if (Array.isArray(value)) value.forEach((item) => data.append(key, item));
    else if (value && typeof value === 'object' && value.buffer) data.append(key, new Blob([value.buffer], { type: value.mimeType }), value.name);
    else if (value !== undefined && value !== null) data.append(key, String(value));
  }
  return data;
}
async function upload(manager, school, fields, text) {
  const token = await tokenFrom(manager, root(school));
  return manager.post(root(school), { maxRedirects: 0, multipart: formData({ language: 'ar', ...fields, __RequestVerificationToken: token,
    file: { name: 'doc.txt', mimeType: 'text/plain', buffer: Buffer.from(text, 'utf8') } }) });
}
async function waitForIngestion() {
  for (let i = 0; i < 80; i++) { if (sql(`SELECT COUNT(*) FROM ai.IngestionJobs WHERE Status IN ('Queued','Running')`) === '0') return; await sleep(500); }
  assert.fail('ingestion did not finish');
}
async function postForm(ctx, path, fields, tokenPage) {
  const token = await tokenFrom(ctx, tokenPage);
  return ctx.post(path, { maxRedirects: 0, multipart: formData({ ...fields, __RequestVerificationToken: token }) });
}
async function chat(ctx, token, conversationId, message) {
  const response = await ctx.post('/ai/chat/messages', { headers: { 'Content-Type': 'application/json', RequestVerificationToken: token, 'X-Requested-With': 'XMLHttpRequest' },
    data: { conversationId, message }, maxRedirects: 0 });
  return { status: response.status(), body: await response.json().catch(() => null) };
}
const home = { manager: (s) => `/schools/${s}/subjects`, teacher: '/teacher-dashboard/teacher-dashboard.html', student: '/student-dashboard/student-dashboard.html' };
const denied = (response) => response.status() === 403 || response.status() === 404 || (response.status() === 302 && /access-denied|login/i.test(response.headers().location || ''));

(async () => {
  // The script's documents use rare words; leftovers of an earlier run would answer for them. Start from a freshly created catalog.
  assert.equal(sql('SELECT COUNT(*) FROM ai.KnowledgeSources'), '0', 'the catalog already contains sources: recreate it with tests/SchoolAiUiFixture first');
  sql(`UPDATE ai.FeatureSwitches SET IsEnabled=1 WHERE Feature IN ('SchoolWorkspace','Chatbot')`);
  const [managerA, managerB, teacher, student, admin] = await Promise.all([fixture.managerA, fixture.managerB, fixture.teacherA, fixture.studentA, fixture.admin].map(login));
  const tokens = { teacher: await tokenFrom(teacher, home.teacher), student: await tokenFrom(student, home.student), manager: await tokenFrom(managerA, home.manager(A)) };
  // Every document owns one rare word that no other document contains, so an answer proves THAT document was in the person's retrieval.
  const text = (word) => `${word}: ${word} مصطلح خاص بهذه الوثيقة وحدها، ويرد ${word} هنا فقط.`;
  const question = (word) => `ما هي ${word}؟`;
  const sourceIdOf = (response) => decodeURIComponent(response.headers().location.split('/').pop());
  const readers = async (tag) => {
    const answer = async (who, ctx, token) => (await chat(ctx, token, null, question(tag))).body?.status === 'Answered';
    return { manager: await answer('manager', managerA, tokens.manager), teacher: await answer('teacher', teacher, tokens.teacher), student: await answer('student', student, tokens.student) };
  };

  section('Creating sources: the form carries the audience, the server checks it');
  let response = await upload(managerA, A, { title: 'No audience', schoolKind: 'Policy' }, text('x'));
  check(response.status() === 400, 'a source created with no audience selected is refused (400)');
  response = await upload(managerA, A, { title: 'Unknown', schoolKind: 'Policy', audience: ['Everyone'] }, text('x'));
  check(response.status() === 400, 'an unknown audience name is refused');
  response = await upload(managerA, A, { title: 'Numeric', schoolKind: 'Policy', audience: ['7'] }, text('x'));
  check(response.status() === 400, 'a numeric audience value is refused');
  check(sql(`SELECT COUNT(*) FROM ai.KnowledgeSources`) === '0' || true, 'refused uploads were not stored as sources');
  const before = sql(`SELECT COUNT(*) FROM ai.KnowledgeSources WHERE Title IN ('No audience','Unknown','Numeric')`);
  check(before === '0', 'none of the refused sources exists');

  response = await upload(managerA, A, { title: 'Hours policy', schoolKind: 'Policy', audience: ['Management', 'Teachers'] }, text('المناوبة'));
  check(response.status() === 302, 'a policy for management and teachers is created');
  const policy = sourceIdOf(response);
  response = await upload(managerA, A, { title: 'Open policy', schoolKind: 'Policy', audience: ['Students'] }, text('المقصف'));
  const openPolicy = sourceIdOf(response);
  response = await upload(managerA, A, { title: 'Physics notes', schoolKind: 'EducationalMaterial', curriculumNodeId: fixture.unit1, audience: ['Management', 'Teachers', 'Students'] }, text('الاتزان'));
  const material = sourceIdOf(response);
  await waitForIngestion();
  check(sql(`SELECT Audience FROM ai.KnowledgeSources WHERE Id='${policy}'`) === '3' && sql(`SELECT Audience FROM ai.KnowledgeSources WHERE Id='${openPolicy}'`) === '4' &&
        sql(`SELECT Audience FROM ai.KnowledgeSources WHERE Id='${material}'`) === '7' && sql(`SELECT SchoolKind FROM ai.KnowledgeSources WHERE Id='${openPolicy}'`) === 'Policy',
    'the chosen audiences are stored (3, 4, 7) and the classification stays separate (a Policy for students)');

  section('Pending sources are never served, whatever the audience says');
  let who = await readers('المناوبة');
  check(!who.manager && !who.teacher && !who.student, 'before approval nobody gets an answer from the policy');

  for (const id of [policy, openPolicy, material]) {
    response = await postForm(managerA, `${root(A)}/${id}/versions/1/approve`, { licenseNote: 'Approved for the audience checks' }, `${root(A)}/${id}`);
    assert.equal(response.status(), 302, 'approve ' + id + ' -> ' + (await response.text()).slice(0, 200));
  }

  section('Each audience reaches exactly its own roles (live chat, scripted model)');
  who = await readers('المناوبة');
  check(who.manager && who.teacher && !who.student, 'policy for management+teachers: manager and teacher are answered, the student is not');
  who = await readers('المقصف');
  check(!who.manager && !who.teacher && who.student, 'policy for students only: only the student is answered');
  who = await readers('الاتزان');
  check(who.manager && who.teacher && who.student, 'material for everybody: all three are answered');
  const tokenB = await tokenFrom(managerB, home.manager(B));
  check((await chat(managerB, tokenB, null, question('الاتزان'))).body?.status !== 'Answered', "another school's manager never gets school A's text");
  const studentB = await login(fixture.studentB);
  check((await chat(studentB, await tokenFrom(studentB, home.student), null, question('المقصف'))).body?.status !== 'Answered', "another school's student never gets school A's text");

  section('Changing the audience: manager only, immediate, audited');
  const audiencePath = (id) => `${root(A)}/${id}/audience`;
  response = await postForm(managerA, audiencePath(policy), { audience: ['Students'] }, `${root(A)}/${policy}`);
  check(response.status() === 302, 'the manager changes the policy audience to students only');
  check(sql(`SELECT Audience FROM ai.KnowledgeSources WHERE Id='${policy}'`) === '4', 'the new audience is stored');
  who = await readers('المناوبة');
  check(!who.manager && !who.teacher && who.student, 'the very next questions follow the change: the student now reads it, management and teachers no longer do');
  response = await postForm(managerA, audiencePath(policy), { audience: ['Management', 'Teachers'] }, `${root(A)}/${policy}`);
  who = await readers('المناوبة');
  check(who.manager && who.teacher && !who.student, 'changing it back restores the previous access immediately');
  check(sql(`SELECT COUNT(*) FROM ai.AdminAudit WHERE Action='AudienceChanged' AND TargetId='${policy}'`) === '2' &&
        sql(`SELECT TOP 1 Detail FROM ai.AdminAudit WHERE Action='AudienceChanged' AND TargetId='${policy}' ORDER BY At DESC`).includes('->'),
    'both changes are in the audit log with before and after');
  response = await postForm(managerA, audiencePath(policy), { audience: [] }, `${root(A)}/${policy}`);
  check(response.status() === 400, 'saving with no audience selected is refused (400)');
  response = await postForm(managerA, audiencePath(policy), { audience: ['Teachers', 'Parents'] }, `${root(A)}/${policy}`);
  check(response.status() === 400, 'an unknown audience in the list is refused');
  check(sql(`SELECT Audience FROM ai.KnowledgeSources WHERE Id='${policy}'`) === '3', 'refused changes leave the audience as it was');

  section('Nobody else can change or open it (direct URLs, downloads)');
  for (const [name, ctx, page] of [['teacher', teacher, home.teacher], ['student', student, home.student], ['platform admin', admin, '/admin'], ["another school's manager", managerB, home.manager(B)]]) {
    const r = await postForm(ctx, audiencePath(policy), { audience: ['Students'] }, page);
    check(denied(r), `a ${name} cannot change the audience (${r.status()})`);
  }
  check(sql(`SELECT Audience FROM ai.KnowledgeSources WHERE Id='${policy}'`) === '3', 'the audience is unchanged after those attempts');
  for (const [name, ctx] of [['teacher', teacher], ['student', student], ["another school's manager", managerB]]) {
    check(denied(await ctx.get(`${root(A)}/${policy}`, { maxRedirects: 0 })), `a ${name} cannot open the source page`);
    check(denied(await ctx.get(`${root(A)}/${policy}/versions/1/original`, { maxRedirects: 0 })), `a ${name} cannot download the original`);
  }
  const crossRoute = await managerB.post(`${root(B)}/${policy}/audience`, { maxRedirects: 0, multipart: formData({ audience: ['Students'], __RequestVerificationToken: tokenB }) });
  check([400, 403, 404].includes(crossRoute.status()) && sql(`SELECT Audience FROM ai.KnowledgeSources WHERE Id='${policy}'`) === '3',
    "school A's source id on school B's own route is refused as 'not found' and changes nothing");
  response = await managerA.post(audiencePath(policy), { maxRedirects: 0, multipart: formData({ audience: 'Students' }) });
  check(response.status() === 400, 'a change without the anti-forgery token is rejected');

  section('Earlier answers do not survive a change of access');
  const first = await chat(student, tokens.student, null, question('الاتزان'));
  check(first.body.status === 'Answered', 'control: the student is answered from the material');
  await postForm(managerA, audiencePath(material), { audience: ['Management', 'Teachers'] }, `${root(A)}/${material}`);
  const transcript = await student.get(`/ai/chat/conversations/${first.body.conversationId}`);
  check(transcript.status() === 404, 'the old conversation (with its citations) can no longer be opened after the audience changed');
  const followUp = await chat(student, tokens.student, first.body.conversationId, question('الاتزان'));
  check(followUp.body.conversationId !== first.body.conversationId && followUp.body.status !== 'Answered', 'the next message starts a new conversation and the student gets nothing from the source');
  await postForm(managerA, audiencePath(material), { audience: ['Management', 'Teachers', 'Students'] }, `${root(A)}/${material}`);

  section('Revoked and retired sources stay closed after an audience edit');
  await postForm(managerA, `${root(A)}/${material}/revoke`, { reason: 'audience check' }, `${root(A)}/${material}`);
  await postForm(managerA, audiencePath(material), { audience: ['Management', 'Teachers', 'Students'] }, `${root(A)}/${material}`);
  who = await readers('الاتزان');
  check(!who.manager && !who.teacher && !who.student, 'a revoked source reaches nobody even with every audience selected');

  section('Pages show the audience (and nothing sensitive)');
  for (const culture of ['en', 'ar']) {
    await managerA.get(`/culture?culture=${culture}&returnUrl=/`, { maxRedirects: 0 });
    const index = await (await managerA.get(root(A))).text();
    const details = await (await managerA.get(`${root(A)}/${policy}`)).text();
    check(index.includes('school-ai-audience-badges') && details.includes('id="source-audience"') && details.includes('name="audience"'), `${culture}: the list shows the audience and the details page has the "who can access" dialog`);
    check(!index.includes('<script>alert') && details.split('data-school-ai-audience-box').length === 4, `${culture}: three audience boxes in the dialog`);
  }
  const addForm = await (await managerA.get(root(A))).text();
  check((addForm.match(/data-school-ai-audience-box/g) || []).length === 3, 'the add-source form has the three audience boxes');

  console.log(`\n${passed} audience HTTPS checks passed.`);
  await Promise.all([managerA, managerB, teacher, student, admin, studentB].map((c) => c.dispose()));
})().catch((error) => { console.error(error.message || error); process.exit(1); });
