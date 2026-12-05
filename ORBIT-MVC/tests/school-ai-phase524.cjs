// Phase 5.2.4 HTTPS verification of the School AI Workspace against the isolated catalog created by tests/SchoolAiUiFixture.
// It signs in as real accounts (cookie + anti-forgery, exactly like a browser) and checks access, workflow, isolation and files.
//   node tests/school-ai-phase524.cjs <fixture.json>      environment: ORBIT_UI_PASSWORD, ORBIT_PW (path to playwright)
const assert = require('node:assert/strict');
const fs = require('node:fs');
const { execFileSync } = require('node:child_process');
const { request } = require(process.env.ORBIT_PW || 'playwright');

const fixture = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
const password = process.env.ORBIT_UI_PASSWORD;
assert.ok(password, 'ORBIT_UI_PASSWORD is required');
const baseURL = process.env.ORBIT_UI_URL || 'https://localhost:5524';
const database = 'ORBIT_Phase524_SchoolAi_20261205';
const instance = '(localdb)\\ORBIT_Phase524_SchoolAi_20261205';
const sql = (statement) => { const value = runSql(statement); if (process.env.SQL_DEBUG) console.log('    sql>', JSON.stringify(value)); return value; };
const runSql = (statement) => execFileSync('sqlcmd', ['-S', instance, '-E', '-C', '-I', '-b', '-h', '-1', '-W', '-d', database, '-Q',
  `SET NOCOUNT ON; IF DB_NAME()<>N'${database}' THROW 51000,'Wrong database',1; ` + statement], { encoding: 'utf8' }).trim();

let passed = 0;
const check = (condition, text) => { assert.ok(condition, 'FAILED: ' + text); passed++; console.log('  PASS  ' + text); };
const section = (title) => console.log(`\n== ${title} ==`);
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

const A = fixture.schoolA, B = fixture.schoolB;
const root = (school) => `/schools/${school}/ai/knowledge`;
const policyText = 'سياسة الحضور: على الطالب الحضور قبل بداية الحصة الأولى بعشر دقائق ويجب تقديم عذر مكتوب عند الغياب.';

async function session() { return request.newContext({ baseURL, ignoreHTTPSErrors: true }); }
async function token(ctx, path) {
  const response = await ctx.get(path);
  assert.equal(response.status(), 200, 'token page ' + path);
  const match = (await response.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/);
  assert.ok(match, 'no token on ' + path);
  return match[1];
}
async function login(email) {
  const ctx = await session();
  const response = await ctx.post('/login', { maxRedirects: 0, form: { Email: email, Password: password, __RequestVerificationToken: await token(ctx, '/login') } });
  assert.equal(response.status(), 302, 'login ' + email);
  return ctx;
}
async function setCulture(ctx, culture) { await ctx.get(`/culture?culture=${culture}&returnUrl=/`, { maxRedirects: 0 }); }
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
/** POST with a fresh anti-forgery token taken from the given page (the page's own forms carry the token). */
async function post(ctx, path, fields, tokenPage, files) {
  const form = { ...fields, __RequestVerificationToken: await token(ctx, tokenPage) };
  return files ? ctx.post(path, { maxRedirects: 0, multipart: multipartBody({ ...form, ...files }) }) : ctx.post(path, { maxRedirects: 0, form });
}
const denied = (response) => response.status() === 403 || (response.status() === 302 && /access-denied|login/i.test(response.headers().location || ''));
const file = (name, text) => ({ file: { name, mimeType: 'text/plain', buffer: Buffer.from(text, 'utf8') } });
const sourceIdFrom = (response) => decodeURIComponent((response.headers().location || '').split('/').pop());

async function waitFor(ctx, path, predicate, what) {
  for (let i = 0; i < 60; i++) {
    const body = await (await ctx.get(path)).text();
    if (predicate(body)) return body;
    await sleep(500);
  }
  assert.fail('timed out waiting for ' + what);
}

(async () => {
  const [managerA, managerB, teacher, student, admin] = await Promise.all(
    [fixture.managerA, fixture.managerB, fixture.teacherA, fixture.studentA, fixture.admin].map(login));
  const visitor = await session();

  section('Access: only the school\'s own manager reaches the workspace');
  let response = await visitor.get(root(A), { maxRedirects: 0 });
  check(response.status() === 302 && /login/i.test(response.headers().location), 'a visitor is sent to sign in');
  for (const [name, ctx] of [['teacher', teacher], ['student', student], ['platform admin', admin]]) {
    response = await ctx.get(root(A), { maxRedirects: 0 });
    check(denied(response), `a ${name} is refused (${response.status()})`);
  }
  check(denied(await managerB.get(root(A), { maxRedirects: 0 })), 'school B\'s manager is refused school A\'s page');
  check(denied(await managerA.get(root(B), { maxRedirects: 0 })), 'school A\'s manager is refused school B\'s page');
  check((await managerA.get(`/schools/${'00000000-0000-0000-0000-000000000001'}/ai/knowledge`, { maxRedirects: 0 })).status() !== 200, 'an invented school id is refused');
  check((await managerA.get('/schools/not-a-guid/ai/knowledge', { maxRedirects: 0 })).status() === 404, 'a malformed school id does not match any route');

  section('Pages: English and Arabic, with the school navigation link');
  await setCulture(managerA, 'en');
  response = await managerA.get(root(A));
  let html = await response.text();
  check(response.status() === 200 && html.includes('School knowledge base') && html.includes('dir="ltr"'), 'English page renders left-to-right');
  check(html.includes(`href="/schools/${A}/ai/knowledge"`), 'the school sidebar links to the knowledge base');
  check(html.includes('No sources yet'), 'the empty state is shown before any upload');
  check(response.headers()['cache-control']?.includes('no-store'), 'the page is never cached');
  await setCulture(managerA, 'ar');
  html = await (await managerA.get(root(A))).text();
  check(html.includes('قاعدة معرفة المدرسة') && html.includes('dir="rtl"'), 'Arabic page renders right-to-left');
  await setCulture(managerA, 'en');

  section('Upload: validation, anti-forgery and private storage');
  response = await managerA.post(root(A), { maxRedirects: 0, multipart: { title: 'No token', schoolKind: 'Policy', language: 'ar', ...file('a.txt', policyText) } });
  check(response.status() === 400, 'an upload without the anti-forgery token is rejected');
  const create = (ctx, school, fields, files) => post(ctx, root(school), { language: 'ar', ...fields }, root(school), files);
  response = await create(managerA, A, { title: 'Bad type', schoolKind: 'Policy' }, { file: { name: 'virus.exe', mimeType: 'application/octet-stream', buffer: Buffer.from('MZ') } });
  check(response.status() === 400 && /PDF or txt/i.test(await response.text()), 'an .exe is refused with a clear message');
  response = await create(managerA, A, { title: 'Fake pdf', schoolKind: 'Policy' }, { file: { name: 'fake.pdf', mimeType: 'application/pdf', buffer: Buffer.from('not a pdf') } });
  check(response.status() === 400 && /not a valid PDF/i.test(await response.text()), 'a fake PDF is refused');
  response = await create(managerA, A, { title: 'Huge', schoolKind: 'Policy' }, { file: { name: 'big.txt', mimeType: 'text/plain', buffer: Buffer.alloc(26 * 1024 * 1024, 97) } });
  check(response.status() === 400 && /larger than the allowed size/i.test(await response.text()), 'a 26 MB file is refused');
  response = await create(managerA, A, { title: 'No kind', schoolKind: '' }, file('a.txt', policyText));
  check(response.status() === 400 && /classification/i.test(await response.text()), 'a missing classification is refused');
  response = await create(managerA, A, { title: 'Policy with curriculum', schoolKind: 'Policy', curriculumNodeId: fixture.unit1 }, file('a.txt', policyText));
  check(response.status() === 400, 'a policy linked to the curriculum is refused');
  response = await create(managerA, A, { title: 'Material without curriculum', schoolKind: 'EducationalMaterial' }, file('a.txt', policyText));
  check(response.status() === 400, 'learning material without a curriculum item is refused');
  response = await create(managerA, A, { title: 'Tampered', schoolKind: 'Policy', scope: 'Curriculum', schoolId: B, ownerSchoolId: B }, file('a.txt', policyText));
  const tampered = sourceIdFrom(response);
  check(response.status() === 302 && /\/schools\/[0-9a-f-]{36}\/ai\/knowledge\/[0-9a-f]{32}$/.test(response.headers().location) && response.headers().location.includes(A),
    'extra form fields (scope, a different school id) are ignored: the source is created under the URL\'s school');
  check(sql(`SELECT Scope + '|' + CAST(OwnerSchoolId AS varchar(40)) FROM ai.KnowledgeSources WHERE Id='${tampered}'`).toLowerCase() === `school|${A}`, 'the source is a School source owned by the manager\'s own school, whatever the form said');

  response = await create(managerA, A, { title: '<script>alert(1)</script> Attendance policy', schoolKind: 'Policy', publisher: 'School office' }, file('policy.txt', policyText));
  check(response.status() === 302 && /\/ai\/knowledge\/[0-9a-f]{32}$/.test(response.headers().location), 'a policy is uploaded and the browser is sent to its page');
  const policyId = sourceIdFrom(response);
  const detailsPath = `${root(A)}/${policyId}`;
  html = await waitFor(managerA, detailsPath, (body) => body.includes('Awaiting review'), 'ingestion to finish');
  check(!html.includes('<script>alert(1)</script>') && html.includes('&lt;script&gt;alert(1)&lt;/script&gt;'), 'a hostile title is HTML-encoded, never executed');
  check(html.includes('Succeeded') || html.includes('Processed'), 'the processing table shows the finished job');
  const stored = sql(`SELECT COUNT(*) FROM ai.OriginalDocuments WHERE SourceId='${policyId}'`);
  check(stored === '1', 'the original is retained privately (one OriginalDocuments row)');

  section('Review: nothing is served until the school approves a version');
  check(sql(`SELECT COUNT(*) FROM ai.SourceVersions WHERE SourceId='${policyId}' AND IsActive=1`) === '0', 'the new version is pending and not active');
  response = await post(managerA, `${detailsPath}/versions/1/approve`, { licenseNote: '  ' }, detailsPath);
  check(response.status() === 400, 'approval without a note is refused');
  response = await post(managerA, `${detailsPath}/versions/1/approve`, { licenseNote: 'Approved by the principal' }, detailsPath);
  check(response.status() === 302, 'the manager approves the version with a note');
  check(sql(`SELECT [Authorization] + '|' + CAST(IsActive AS varchar(1)) FROM ai.KnowledgeSources s JOIN ai.SourceVersions v ON v.SourceId=s.Id WHERE s.Id='${policyId}'`) === 'Authorized|1',
    'the source is authorized and its version is the active one');

  response = await post(managerA, `${detailsPath}/versions`, {}, detailsPath, file('policy-v2.txt', policyText + ' نسخة معدلة.'));
  check(response.status() === 302, 'a second file is uploaded as a new version');
  html = await waitFor(managerA, detailsPath, (body) => /v2/.test(body) && body.includes('Awaiting review'), 'version 2');
  check(sql(`SELECT COUNT(*) FROM ai.SourceVersions WHERE SourceId='${policyId}' AND IsActive=1 AND Number=1`) === '1', 'version 2 stays pending: version 1 is still the active one');
  response = await post(managerA, `${detailsPath}/versions/2/reject`, { reason: '' }, detailsPath);
  check(response.status() === 400, 'rejecting needs a reason');
  response = await post(managerA, `${detailsPath}/versions/2/reject`, { reason: 'Wrong file' }, detailsPath);
  check(response.status() === 302 && sql(`SELECT ApprovalStatus FROM ai.SourceVersions WHERE SourceId='${policyId}' AND Number=2`) === 'Rejected', 'version 2 is rejected');
  response = await post(managerA, `${detailsPath}/revoke`, { reason: 'Policy under review' }, detailsPath);
  check(response.status() === 302 && sql(`SELECT [Authorization] FROM ai.KnowledgeSources WHERE Id='${policyId}'`) === 'Unverified', 'revoking withdraws the authorization');
  response = await post(managerA, `${detailsPath}/restore`, { licenseNote: 'Review finished' }, detailsPath);
  check(response.status() === 302 && sql(`SELECT [Authorization] FROM ai.KnowledgeSources WHERE Id='${policyId}'`) === 'Authorized', 'restoring serves the approved version again');
  response = await post(managerA, `${detailsPath}/edit`, { title: 'Attendance policy 2026', language: 'ar', publisher: 'Office', edition: '2026' }, detailsPath);
  check(response.status() === 302 && sql(`SELECT Title FROM ai.KnowledgeSources WHERE Id='${policyId}'`) === 'Attendance policy 2026', 'the details can be edited');
  response = await post(managerA, `${detailsPath}/edit`, { title: 'Hijack', language: 'ar', schoolKind: 'EducationalMaterial', scope: 'Curriculum' }, detailsPath);
  check(sql(`SELECT SchoolKind + '|' + Scope FROM ai.KnowledgeSources WHERE Id='${policyId}'`) === 'Policy|School', 'classification and scope cannot be changed through the edit form');

  section('Originals: private downloads');
  response = await managerA.get(`${detailsPath}/versions/1/original`);
  check(response.status() === 200 && (await response.text()) === policyText && /orbit-source-1\.txt/.test(response.headers()['content-disposition'] || '') &&
        response.headers()['cache-control']?.includes('no-store'), 'the owner downloads the exact original, never cached');
  check((await managerA.get(`${detailsPath}/versions/9/original`)).status() === 404, 'a version without an original answers 404');
  check(denied(await managerB.get(`${detailsPath}/versions/1/original`, { maxRedirects: 0 })), 'school B\'s manager cannot download it through school A\'s route');
  check((await managerB.get(`${root(B)}/${policyId}/versions/1/original`, { maxRedirects: 0 })).status() === 404, 'nor through their own school\'s route');
  for (const [name, ctx] of [['teacher', teacher], ['student', student], ['visitor', visitor]])
    check(denied(await ctx.get(`${detailsPath}/versions/1/original`, { maxRedirects: 0 })), `a ${name} cannot download it`);
  const originalName = sql(`SELECT CAST(Id AS varchar(40)) FROM ai.OriginalDocuments WHERE SourceId='${policyId}' AND VersionNumber=1`).replaceAll('-', '').toLowerCase();
  for (const guess of [`/App_Data/ai-originals/${originalName}.original`, `/ai-originals/${originalName}.original`, `/${originalName}.original`])
    check((await visitor.get(guess, { maxRedirects: 0 })).status() === 404, `no public static route serves ${guess.split('/').slice(0, 2).join('/')}...`);

  section('Isolation: another school\'s manager, teacher, student and the platform admin cannot touch it');
  check((await managerB.get(`${root(B)}/${policyId}`, { maxRedirects: 0 })).status() === 404, 'school B\'s manager opening the id on their own route gets 404');
  check(denied(await managerB.get(detailsPath, { maxRedirects: 0 })), 'school B\'s manager opening school A\'s route is refused');
  html = await (await managerB.get(root(B))).text();
  check(!html.includes('Attendance policy') && !html.includes(policyId), 'school B\'s list does not contain school A\'s source');
  for (const action of ['approve', 'reject', 'revoke', 'restore', 'retire']) {
    const path = action === 'approve' || action === 'reject' ? `${root(B)}/${policyId}/versions/1/${action}` : `${root(B)}/${policyId}/${action}`;
    response = await post(managerB, path, { licenseNote: 'x', reason: 'x' }, root(B));
    check(response.status() === 400 && (await response.text()).length > 3, `school B cannot ${action} school A's source (changes nothing)`);
  }
  check(sql(`SELECT [Authorization] + '|' + CAST(IsRetired AS varchar(1)) FROM ai.KnowledgeSources WHERE Id='${policyId}'`) === 'Authorized|0', 'school A\'s source is exactly as it was');
  for (const [name, ctx] of [['teacher', teacher], ['student', student], ['platform admin', admin], ['visitor', visitor]]) {
    response = await ctx.post(`${root(A)}/${policyId}/revoke`, { maxRedirects: 0, form: { reason: 'x' } });
    check(response.status() === 400 || denied(response), `a ${name} cannot revoke it (${response.status()})`);
  }
  check(sql(`SELECT [Authorization] FROM ai.KnowledgeSources WHERE Id='${policyId}'`) === 'Authorized', 'still authorized after every attempt');

  section('Global knowledge stays out of the school workspace, and the Admin AI pages still work');
  response = await admin.get('/admin/ai/sources');
  html = await response.text();
  check(response.status() === 200 && !html.includes('Attendance policy 2026'), 'the Admin AI sources page works and does not list school sources');
  check((await admin.get(`/admin/ai/sources/${policyId}`, { maxRedirects: 0 })).status() === 404, 'the Admin pages cannot open a school source');
  check((await admin.get('/admin/ai')).status() === 200 && (await admin.get('/admin/ai/curriculum')).status() === 200, 'the other Admin AI pages are unchanged');
  check(denied(await managerA.get('/admin/ai/sources', { maxRedirects: 0 })), 'a school manager cannot open the Admin AI pages');

  section('Failed-job retry and the jobs fragment');
  response = await post(managerA, `${root(A)}/jobs/${'11111111-1111-1111-1111-111111111111'}/retry`, {}, root(A));
  check(response.status() === 400, 'retrying a job that does not exist is refused');
  response = await managerA.get(`${root(A)}/jobs`);
  check(response.status() === 200 && (await response.text()).includes('Attendance policy') === false && (await managerA.get(`${root(A)}/jobs?sourceId=${policyId}`)).status() === 200,
    'the jobs fragment renders for the school (and for one source)');
  check((await managerB.get(`${root(B)}/jobs?sourceId=${policyId}`, { maxRedirects: 0 })).status() === 404, 'school B cannot read the jobs of school A\'s source');
  const failed = '22222222-2222-2222-2222-222222222222';
  sql(`INSERT ai.IngestionJobs(Id,SourceId,FileName,FileSizeBytes,Status,ErrorMessage,RequestedByUserId,CreatedAt,FinishedAt)
       SELECT '${failed}','${policyId}','timed-out.txt',100,'Failed','Error.Ingestion.TooLong',Id,SYSDATETIMEOFFSET(),SYSDATETIMEOFFSET() FROM AspNetUsers WHERE Email='${fixture.managerA}'`);
  html = await (await managerA.get(root(A))).text();
  check(html.includes('timed-out.txt') && html.includes(`${failed}/retry`), 'a timed-out job shows a Retry button');
  response = await post(managerA, `${root(A)}/jobs/${failed}/retry`, {}, root(A));
  check(response.status() === 400, 'but its upload file is gone, so the retry is refused with an explanation');
  check((await post(managerB, `${root(B)}/jobs/${failed}/retry`, {}, root(B))).status() === 400, 'school B cannot retry it either');
  sql(`DELETE FROM ai.IngestionJobs WHERE Id='${failed}'`);

  section('Feature switch: the workspace does not exist while it is off');
  const tokenBeforeSwitchOff = await token(managerA, root(A));   // a real token, taken while the page still exists
  sql(`UPDATE ai.FeatureSwitches SET IsEnabled=0 WHERE Feature='SchoolWorkspace'`);
  check((await managerA.get(root(A), { maxRedirects: 0 })).status() === 404, 'switched off: the page answers 404');
  check((await managerA.get(`/schools/${A}/subjects`, { maxRedirects: 0 })).status() !== 404, 'other school pages are unaffected');
  html = await (await managerA.get(`/schools/${A}/subjects`)).text();
  check(!html.includes(`/schools/${A}/ai/knowledge`), 'the sidebar link disappears');
  response = await managerA.post(root(A), { maxRedirects: 0, multipart: { title: 'While off', schoolKind: 'Policy', language: 'ar',
    __RequestVerificationToken: tokenBeforeSwitchOff, ...file('a.txt', policyText) } });
  check(response.status() === 404, 'an upload while switched off answers 404');
  check(sql(`SELECT COUNT(*) FROM ai.KnowledgeSources WHERE Title='While off'`) === '0', 'and nothing was stored');
  sql(`UPDATE ai.FeatureSwitches SET IsEnabled=1 WHERE Feature='SchoolWorkspace'`);
  check((await managerA.get(root(A))).status() === 200, 'switched on again: the page is back');

  console.log(`\n${passed} HTTPS checks passed.`);
  await Promise.all([managerA, managerB, teacher, student, admin, visitor].map((ctx) => ctx.dispose()));
})().catch((error) => { console.error(error.message || error); process.exit(1); });
