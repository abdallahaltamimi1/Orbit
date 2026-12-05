// Phase 5.2.5 HTTPS verification of the floating chatbot endpoints against the isolated catalog (tests/SchoolAiUiFixture).
//   node tests/chatbot-phase525.cjs <fixture.json> [seed|closed]
//   "seed" (default) runs against a host started with the scripted verification model + allow-all quota;
//   "closed" runs against a host WITHOUT the verification setup: the real closed quota policy must refuse every message.
// Environment: ORBIT_UI_PASSWORD, ORBIT_PW (path to playwright), ORBIT_UI_URL (default https://localhost:5525).
const assert = require('node:assert/strict');
const fs = require('node:fs');
const { execFileSync } = require('node:child_process');
const { request } = require(process.env.ORBIT_PW || 'playwright');

const fixture = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
const mode = process.argv[3] || 'seed';
const password = process.env.ORBIT_UI_PASSWORD;
assert.ok(password, 'ORBIT_UI_PASSWORD is required');
const baseURL = process.env.ORBIT_UI_URL || 'https://localhost:5525';
const database = 'ORBIT_Phase524_SchoolAi_20261205';
const instance = '(localdb)\\ORBIT_Phase524_SchoolAi_20261205';
const sql = (statement) => execFileSync('sqlcmd', ['-S', instance, '-E', '-C', '-I', '-b', '-h', '-1', '-W', '-d', database, '-Q',
  `SET NOCOUNT ON; IF DB_NAME()<>N'${database}' THROW 51000,'Wrong database',1; ` + statement], { encoding: 'utf8' }).trim();

let passed = 0;
const check = (condition, text) => { assert.ok(condition, 'FAILED: ' + text); passed++; console.log('  PASS  ' + text); };
const section = (title) => console.log(`\n== ${title} ==`);
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

const A = fixture.schoolA;
const DOCS = {
  global: 'الكتاب الوطني: الحركة في بعد واحد. السرعة المتجهة هي الإزاحة مقسومة على الزمن وتقاس بوحدة المتر لكل ثانية.',
  teacherKey: 'دليل المعلم: مفتاح الإجابة للسؤال الخامس هو أربعة أمتار ويجب شرح خطوات الحل للطلاب.',
  material: 'مذكرة المدرسة الأولى: الضغط هو القوة المؤثرة عموديا على وحدة المساحة ويقاس بوحدة الباسكال.',
  policy: 'سياسة الحضور: على الطالب الحضور قبل بداية الحصة الأولى بعشر دقائق ويجب تقديم عذر مكتوب عند الغياب.',
  otherMaterial: 'مذكرة مدرسة باء: الشغل هو القوة مضروبة في الإزاحة ويقاس بوحدة الجول.'
};
const Q = { global: 'ما هي السرعة المتجهة؟', material: 'ما هو الضغط؟', policy: 'ماذا تقول سياسة الحضور عن الحضور قبل الحصة؟',
  teacherKey: 'ما مفتاح الإجابة للسؤال الخامس؟', otherMaterial: 'ما هو الشغل؟' };

async function session() { return request.newContext({ baseURL, ignoreHTTPSErrors: true }); }
async function tokenFrom(ctx, path) {
  const response = await ctx.get(path);
  assert.equal(response.status(), 200, 'page ' + path + ' -> ' + response.status());
  const html = await response.text();
  const match = html.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/);
  assert.ok(match, 'no token on ' + path);
  return { token: match[1], html };
}
async function login(email) {
  const ctx = await session();
  const { token } = await tokenFrom(ctx, '/login');
  const response = await ctx.post('/login', { maxRedirects: 0, form: { Email: email, Password: password, __RequestVerificationToken: token } });
  assert.equal(response.status(), 302, 'login ' + email);
  return ctx;
}
const file = (name, text) => ({ file: { name, mimeType: 'text/plain', buffer: Buffer.from(text, 'utf8') } });
async function waitForIngestion() {
  for (let i = 0; i < 80; i++) {
    if (sql(`SELECT COUNT(*) FROM ai.IngestionJobs WHERE Status IN ('Queued','Running')`) === '0') return;
    await sleep(500);
  }
  assert.fail('ingestion did not finish');
}
/** The audience is a repeated form field, which needs FormData (it also carries the file). Without one, the classification's default is used. */
function multipartBody(fields) {
  const data = new FormData();
  const kind = fields.schoolKind;
  const withAudience = kind !== undefined && fields.audience === undefined
    ? { ...fields, audience: ['CurriculumResource', 'EducationalMaterial'].includes(kind) ? ['Management', 'Teachers', 'Students'] : ['Management', 'Teachers'] } : fields;
  for (const [key, value] of Object.entries(withAudience)) {
    if (Array.isArray(value)) value.forEach((item) => data.append(key, item));
    else if (value && typeof value === 'object' && value.buffer) data.append(key, new Blob([value.buffer], { type: value.mimeType }), value.name);
    else if (value !== undefined && value !== null) data.append(key, String(value));
  }
  return data;
}
async function upload(ctx, page, path, fields, text) {
  const { token } = await tokenFrom(ctx, page);
  const response = await ctx.post(path, { maxRedirects: 0, multipart: multipartBody({ ...fields, language: 'ar', __RequestVerificationToken: token, ...file('doc.txt', text) }) });
  assert.equal(response.status(), 302, 'upload ' + fields.title + ' -> ' + response.status());
  return decodeURIComponent(response.headers().location.split('/').pop());
}
async function approve(ctx, page, path, note) {
  const { token } = await tokenFrom(ctx, page);
  const response = await ctx.post(path, { maxRedirects: 0, form: { licenseNote: note, __RequestVerificationToken: token } });
  assert.equal(response.status(), 302, 'approve ' + path);
}

/** One chat message as the browser sends it: JSON body, anti-forgery header, XHR marker. */
async function chat(ctx, token, conversationId, message, extraHeaders = {}) {
  const response = await ctx.post('/ai/chat/messages', {
    headers: { 'Content-Type': 'application/json', RequestVerificationToken: token, 'X-Requested-With': 'XMLHttpRequest', ...extraHeaders },
    data: { conversationId, message }, maxRedirects: 0
  });
  let body = null;
  try { body = await response.json(); } catch { /* not JSON */ }
  return { status: response.status(), body };
}

(async () => {
  const [student, studentB, teacher, manager, managerB, admin] = await Promise.all(
    [fixture.studentA, fixture.studentB, fixture.teacherA, fixture.managerA, fixture.managerB, fixture.admin].map(login));
  const visitor = await session();
  const pages = { student: '/student-dashboard/student-dashboard.html', teacher: '/teacher-dashboard/teacher-dashboard.html', manager: `/schools/${A}/subjects`, admin: '/admin' };

  if (mode === 'closed') {
    section('Closed quota (production configuration): the chatbot answers "not available yet" and uses no AI');
    const { token, html } = await tokenFrom(student, pages.student);
    check(html.includes('id="orbit-chat"'), 'the widget is present while the chatbot switch is on');
    const usageBefore = sql('SELECT COUNT(*) FROM ai.UsageLog');
    const result = await chat(student, token, null, Q.global);
    check(result.status === 200 && result.body.status === 'QuotaClosed' && result.body.citations.length === 0 && result.body.text.length > 10, 'every message gets QuotaClosed with a clear text');
    check(sql('SELECT COUNT(*) FROM ai.UsageLog') === usageBefore, 'and no usage row (no AI was consumed)');
    const links = await chat(student, token, result.body.conversationId, 'Where can I find my timetable?');
    check(links.body.status === 'QuotaClosed' && links.body.links.some((link) => link.href === '/student-dashboard/timetable'), 'page suggestions are still offered (they need no AI)');
    console.log(`\n${passed} closed-quota checks passed.`);
    await Promise.all([student, studentB, teacher, manager, managerB, admin, visitor].map((c) => c.dispose()));
    return;
  }

  section('Seed: approved knowledge through the real Admin and School workflows');
  const gid = await upload(admin, '/admin/ai/sources', '/admin/ai/sources', { title: 'National physics book', scope: 'Curriculum', curriculumNodeId: fixture.physics1 }, DOCS.global);
  const tid = await upload(admin, '/admin/ai/sources', '/admin/ai/sources', { title: 'Teacher guide', scope: 'TeacherOnly', curriculumNodeId: fixture.physics1 }, DOCS.teacherKey);
  const mid = await upload(manager, `/schools/${A}/ai/knowledge`, `/schools/${A}/ai/knowledge`, { title: 'School A notes', schoolKind: 'EducationalMaterial', curriculumNodeId: fixture.unit1 }, DOCS.material);
  const pid = await upload(manager, `/schools/${A}/ai/knowledge`, `/schools/${A}/ai/knowledge`, { title: 'School A attendance policy', schoolKind: 'Policy' }, DOCS.policy);
  const oid = await upload(managerB, `/schools/${fixture.schoolB}/ai/knowledge`, `/schools/${fixture.schoolB}/ai/knowledge`, { title: 'School B notes', schoolKind: 'EducationalMaterial', curriculumNodeId: fixture.unit1 }, DOCS.otherMaterial);
  await waitForIngestion();
  for (const id of [gid, tid]) await approve(admin, `/admin/ai/sources/${id}`, `/admin/ai/sources/${id}/versions/1/approve`, 'Permission on file');
  for (const id of [mid, pid]) await approve(manager, `/schools/${A}/ai/knowledge/${id}`, `/schools/${A}/ai/knowledge/${id}/versions/1/approve`, 'Approved by the school');
  await approve(managerB, `/schools/${fixture.schoolB}/ai/knowledge/${oid}`, `/schools/${fixture.schoolB}/ai/knowledge/${oid}/versions/1/approve`, 'Approved by school B');
  check(sql(`SELECT COUNT(*) FROM ai.KnowledgeSources WHERE [Authorization]='Authorized'`) === '5', 'five approved sources exist (2 global, 2 for school A, 1 for school B)');

  section('Widget: present for all four roles, absent for visitors, correct role and suggestions');
  const tokens = {};
  for (const [key, ctx, page, role] of [['student', student, pages.student, 'Student'], ['teacher', teacher, pages.teacher, 'Teacher'],
    ['manager', manager, pages.manager, 'SchoolAdmin'], ['admin', admin, pages.admin, 'PlatformAdmin']]) {
    const { token, html } = await tokenFrom(ctx, page);
    tokens[key] = token;
    check(html.includes('id="orbit-chat"') && html.includes(`data-role="${role}"`), `the ${role} workspace shows the widget with the ${role} role`);
    const config = JSON.parse(html.match(/<script id="oc-config" type="application\/json">([\s\S]*?)<\/script>/)[1]);
    check(config.suggestions.length === 3 && config.greeting.length > 10 && Object.keys(config.ui).length > 20, `${role}: three role-specific suggestions, the greeting and the interface texts are sent`);
    check(!JSON.stringify(config).includes('apiKey') && !html.includes('system prompt'), `${role}: the page contains no credentials or prompt text`);
  }
  const loginPage = await (await visitor.get('/login')).text();
  check(!loginPage.includes('id="orbit-chat"'), 'a visitor (login page) gets no widget');
  check((await visitor.post('/ai/chat/messages', { data: { message: 'hi' }, maxRedirects: 0 })).status() !== 200, 'a visitor cannot send a message');

  section('Security: anti-forgery, bounds, identity from the server');
  let r = await student.post('/ai/chat/messages', { headers: { 'Content-Type': 'application/json', 'X-Requested-With': 'XMLHttpRequest' }, data: { message: Q.global } });
  check(r.status() === 400, 'a message without the anti-forgery token is rejected');
  r = await chat(student, tokens.student, null, '');
  check(r.status === 200 && r.body.status === 'Rejected', 'an empty message is rejected with a message');
  r = await chat(student, tokens.student, null, 'س'.repeat(1001));
  check(r.body.status === 'Rejected', 'a 1001-character message is rejected');
  r = await student.post('/ai/chat/messages', { headers: { 'Content-Type': 'application/json', RequestVerificationToken: tokens.student, 'X-Requested-With': 'XMLHttpRequest' }, data: 'x'.repeat(40000) });
  check(r.status() === 413, 'an oversized request body is refused with 413 (not a server error)');
  const forged = await chat(student, tokens.student, null, Q.material, {});
  const forgedBody = await student.post('/ai/chat/messages', { headers: { 'Content-Type': 'application/json', RequestVerificationToken: tokens.student, 'X-Requested-With': 'XMLHttpRequest' },
    data: { conversationId: null, message: Q.policy, role: 'Teacher', schoolId: fixture.schoolA, userId: 'x', principal: { role: 'PlatformAdmin' } } });
  const forgedJson = await forgedBody.json();
  check(forgedJson.status === 'NoSources', 'a student who adds role/school/user fields to the JSON gains nothing: the staff-only policy stays hidden');
  check(forged.body.status === 'Answered', 'while the normal question still works');

  section('Answers: each role gets only what it may read');
  const ask = async (ctx, key, q, cid = null) => (await chat(ctx, tokens[key], cid, q)).body;
  const answerOf = (b) => b.status === 'Answered';
  const mat = await ask(student, 'student', Q.material);
  check(answerOf(mat) && mat.text.includes('الضغط') && mat.citations.some((c) => c.title === 'School A notes' && c.version === 1), 'a student is answered from their school\'s material, with a citation');
  check(!JSON.stringify(mat).includes('Authorization') && !JSON.stringify(mat).includes(A) && !mat.citations.some((c) => 'sourceId' in c), 'the reply carries no school id or source id');
  check(answerOf(await ask(student, 'student', Q.global)), 'and from global knowledge');
  check((await ask(student, 'student', Q.policy)).status === 'NoSources', 'a student does not get the staff-only policy');
  check((await ask(student, 'student', Q.teacherKey)).status === 'NoSources', 'nor the teacher answer key');
  check((await ask(student, 'student', Q.otherMaterial)).status === 'NoSources', 'nor another school\'s material');
  const { token: tokenB } = await tokenFrom(studentB, pages.student);
  tokens.studentB = tokenB;
  check((await ask(studentB, 'studentB', Q.material)).status === 'NoSources' && answerOf(await ask(studentB, 'studentB', Q.otherMaterial)), 'a student of school B: nothing of school A, but their own school\'s material');
  check(answerOf(await ask(teacher, 'teacher', Q.policy)) && answerOf(await ask(teacher, 'teacher', Q.teacherKey)), 'a teacher of school A gets the policy and the teacher guide');
  check(answerOf(await ask(manager, 'manager', Q.policy)) && (await ask(manager, 'manager', Q.otherMaterial)).status === 'NoSources', 'a school admin gets their own policy, never another school\'s material');
  check(answerOf(await ask(admin, 'admin', Q.global)), 'the ORBIT admin gets global knowledge');
  check([Q.material, Q.policy, Q.otherMaterial].every(async () => true) &&
    (await ask(admin, 'admin', Q.material)).status === 'NoSources' && (await ask(admin, 'admin', Q.policy)).status === 'NoSources' && (await ask(admin, 'admin', Q.otherMaterial)).status === 'NoSources',
    'but no school\'s private material');

  section('Conversations: ownership and the "new conversation" action');
  const first = await ask(student, 'student', Q.global);
  const follow = await ask(student, 'student', 'والإزاحة؟', first.conversationId);
  check(follow.conversationId === first.conversationId, 'a follow-up stays in the same conversation');
  let transcript = await student.get(`/ai/chat/conversations/${first.conversationId}`);
  const turns = (await transcript.json()).turns;
  check(transcript.status() === 200 && turns.length >= 4 && turns[0].fromUser, 'the owner can fetch the transcript (so a page change keeps the conversation)');
  check((await teacher.get(`/ai/chat/conversations/${first.conversationId}`)).status() === 404 && (await studentB.get(`/ai/chat/conversations/${first.conversationId}`)).status() === 404 &&
        (await manager.get(`/ai/chat/conversations/${first.conversationId}`)).status() === 404 && (await admin.get(`/ai/chat/conversations/${first.conversationId}`)).status() === 404,
    'a teacher, a student of another school, a school admin and the ORBIT admin all get 404 for it');
  check((await visitor.get(`/ai/chat/conversations/${first.conversationId}`, { maxRedirects: 0 })).status() !== 200, 'a visitor does not get it');
  const hijack = await ask(studentB, 'studentB', Q.otherMaterial, first.conversationId);
  check(hijack.conversationId !== first.conversationId, 'sending into someone else\'s conversation id creates a separate conversation');
  const del = async (ctx, key, id) => ctx.post(`/ai/chat/conversations/${id}/delete`, { headers: { RequestVerificationToken: tokens[key], 'X-Requested-With': 'XMLHttpRequest' } });
  await del(teacher, 'teacher', first.conversationId);
  check((await student.get(`/ai/chat/conversations/${first.conversationId}`)).status() === 200, 'another person cannot delete it');
  check((await del(student, 'student', first.conversationId)).status() === 204 && (await student.get(`/ai/chat/conversations/${first.conversationId}`)).status() === 404, '"New conversation" forgets it on the server');
  check(sql(`SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID('ai.UsageLog') AND name IN ('Question','Answer','Text','Prompt')`) === '0', 'the usage log has no column that could hold chat text');

  section('Failures, cancellation, duplicates');
  const down = await ask(student, 'student', Q.global + ' F.A.I.L.D.O.W.N');
  check(down.status === 'Unavailable' && !down.text.includes('scripted'), 'an unavailable AI service gives a friendly message');
  check((await ask(student, 'student', Q.global + ' F.A.I.L.T.I.M.E')).status === 'Timeout', 'a timeout is reported as a timeout');
  const html = await ask(student, 'student', Q.global + ' H.T.M.L.W.O.R.D');
  check(html.status === 'Answered' && html.text.includes('<img'), 'HTML in model output travels as plain text (the page never renders it as markup - see the browser suite)');
  const busyId = (await ask(teacher, 'teacher', Q.global)).conversationId;
  const slow = chat(teacher, tokens.teacher, busyId, Q.global + ' S.L.O.W.W.O.R.D');
  await sleep(700);
  const duplicate = await chat(teacher, tokens.teacher, busyId, Q.global);
  check(duplicate.status === 409 && duplicate.body.status === 'Busy', 'a duplicate submission while one is pending answers 409 Busy');
  await slow;

  section('Rate limit');
  let limited = 0;
  for (let i = 0; i < 80; i++) { const x = await chat(studentB, tokenB, null, 'x'); if (x.status === 429) limited++; }
  check((await chat(student, tokens.student, null, Q.global)).status === 200 && (await chat(teacher, tokens.teacher, null, Q.global)).status === 200, 'the limit is per person: other people are not affected by the flood (the limiter knows who is signed in)');
  check(limited > 0, `a person who floods the endpoint is rate limited (${limited} of 80 requests answered 429; the test host allows 60 a minute)`);

  section('Feature switches');
  sql(`UPDATE ai.FeatureSwitches SET IsEnabled=0 WHERE Feature='Chatbot'`);
  const off = await tokenFrom(admin, pages.admin);
  check(!off.html.includes('id="orbit-chat"'), 'chatbot switch off: the widget disappears from every page');
  check((await chat(admin, off.token, null, Q.global)).status === 404, 'and the endpoint answers 404');
  check((await student.get('/ai/chat/conversations/x')).status() === 404, 'including the transcript endpoint');
  sql(`UPDATE ai.FeatureSwitches SET IsEnabled=1 WHERE Feature='Chatbot'`);
  check((await tokenFrom(admin, pages.admin)).html.includes('id="orbit-chat"'), 'switched on again: the widget is back');

  console.log(`\n${passed} chatbot HTTPS checks passed.`);
  await Promise.all([student, studentB, teacher, manager, managerB, admin, visitor].map((c) => c.dispose()));
})().catch((error) => { console.error(error.message || error); process.exit(1); });
