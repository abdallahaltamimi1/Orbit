// School registration, ORBIT verification and decision, end to end over HTTP against an ISOLATED copy (never ORBIT_Development).
// Env: ORBIT_TEST_URL, ORBIT_SMOKE_ADMIN_EMAIL, ORBIT_SMOKE_ADMIN_PASSWORD, ORBIT_PW (Playwright path).
const { randomUUID } = require('node:crypto');
const { request } = require(process.env.ORBIT_PW || 'playwright');
const { application, checks, digits, pdf } = require('./school-application-fixture.cjs');
const base = process.env.ORBIT_TEST_URL;
if (!base || /:5153\b/.test(base)) throw Error('Set ORBIT_TEST_URL to an isolated copy, never the live application.');
const tag = randomUUID().slice(0, 8), password = 'Aa1!' + randomUUID();
const register = '/school-registration/school-registration.html';
let passed = 0; const failures = [];
const check = (ok, text) => { if (ok) passed++; else failures.push(text); console.log((ok ? 'PASS ' : 'FAIL ') + text); };
const contexts = [];
const client = async () => { const c = await request.newContext({ baseURL: base, ignoreHTTPSErrors: true }); contexts.push(c); return c; };
const token = async (c, path) => (await (await c.get(path)).text()).match(/name="__RequestVerificationToken"[^>]+value="([^"]+)"/)?.[1] ?? '';
const post = async (c, action, fields, page = action) =>
  c.post(action, { multipart: { ...fields, __RequestVerificationToken: await token(c, page) }, maxRedirects: 0 });
const signIn = async (email, secret, page = '/login') => { const c = await client();
  const r = await post(c, page, { Email: email, Password: secret }); if (r.status() !== 302) throw Error('sign-in failed: ' + email); return c; };
const denied = r => [401, 403, 404].includes(r.status()) || r.status() === 302 && /access-denied|login/.test(r.headers().location);

(async () => {
  const guest = await client();
  let n = 0;
  const apply = async (extra = {}) => { const email = `apply-${tag}-${++n}@example.test`, name = extra.Name ?? `Workflow School ${tag} ${n}`;
    const fields = application({ Name: name, email, password, confirmPassword: password, ...extra });
    for (const key of Object.keys(fields)) if (fields[key] === undefined) delete fields[key];
    return { email, name, fields, response: await post(guest, register, fields) }; };
  const refused = async (extra, text) => check((await apply(extra)).response.status() === 200, text);

  // --- Registration rules
  for (const field of ['Name', 'Governorate', 'EducationDirectorate', 'Address', 'Phone', 'ApplicantName', 'ApplicantJobTitle', 'LicenseNumber', 'NationalNumber'])
    await refused({ [field]: '' }, `private school without ${field} is refused`);
  await refused({ Evidence: undefined }, 'private school without the license document is refused');
  await refused({ SchoolType: 'International', LicenseNumber: '' }, 'foreign school without a license number is refused');
  await refused({ SchoolType: 'Public', Evidence: undefined }, 'government school without institutional evidence is refused');
  await refused({ SchoolType: 'Other' }, 'an unknown school type is refused');
  await refused({ Governorate: 'Paris' }, 'an unknown governorate is refused');
  await refused({ Evidence: { name: 'license.pdf', mimeType: 'application/pdf', buffer: Buffer.from('<script>alert(1)</script>') } }, 'a disguised file is refused');
  await refused({ Evidence: { ...pdf('big.pdf'), buffer: Buffer.concat([pdf('x').buffer, Buffer.alloc(5 * 1024 * 1024)]) } }, 'a document over 5 MB is refused');
  const generic = await post(guest, '/register', { Role: 'School', Name: 'x', Email: `g-${tag}@example.test`, Password: password, ConfirmPassword: password });
  check(generic.status() === 200, 'the unified form validates an incomplete school application');

  const first = await apply(); check(first.response.status() === 302, 'complete private-school application is accepted');
  const gov = await apply({ SchoolType: 'Public', LicenseNumber: undefined, NationalNumber: undefined, AuthorizationLetter: pdf('letter.pdf') });
  check(gov.response.status() === 302, 'government school needs no license or establishment number');

  // --- Duplicates
  const variant = `  ${first.name.toLowerCase().replaceAll(' ', ' - ')} `;
  await refused({ Name: variant }, 'same name, governorate and directorate in another spelling is a duplicate');
  await refused({ LicenseNumber: first.fields.LicenseNumber.toLowerCase() }, 'same license number is a duplicate');
  await refused({ NationalNumber: first.fields.NationalNumber.replace(/\d/g, d => '٠١٢٣٤٥٦٧٨٩'[d]) }, 'same establishment number in Arabic digits is a duplicate');
  const same = digits(12); const race = await Promise.all([apply({ NationalNumber: same }), apply({ NationalNumber: same })]);
  check(race.map(x => x.response.status()).sort().join() === '200,302', 'two simultaneous applications for one school: only one is stored');

  // --- Admin review
  const admin = await signIn(process.env.ORBIT_SMOKE_ADMIN_EMAIL, process.env.ORBIT_SMOKE_ADMIN_PASSWORD);
  const html = async (c, path) => (await (await c.get(path)).text()).replace(/&#x([0-9A-F]+);/g, (_, hex) => String.fromCodePoint(parseInt(hex, 16)));
  const list = await html(admin, '/admin/school-reviews');
  const reviewOf = name => list.split('<tr>').find(row => row.includes(name))?.match(/\/admin\/school-reviews\/([0-9a-f-]{36})/)?.[1];
  check(!/school-reviews\/[^"]*\/(approve|reject)|data-o-open/.test(list), 'the list has no direct approve or reject');
  const id = reviewOf(first.name), govId = reviewOf(gov.name), review = `/admin/school-reviews/${id}`, govReview = `/admin/school-reviews/${govId}`;
  const page = await html(admin, review);
  check(['EducationDirectorate', 'Address', 'ApplicantName', 'ApplicantJobTitle', 'LicenseNumber', 'NationalNumber'].every(k => page.includes(first.fields[k])) && page.includes(first.email), 'the review page shows the submitted information');
  const act = (what, fields = {}, at = review) => post(admin, `${at}/${what}`, fields, at);
  check((await act('approve')).status() === 409, 'approval without verification is refused by the server');
  check((await act('verify', { ...checks(page), information: 'false' })).status() === 302 && (await act('approve')).status() === 409, 'approval with one missing check is refused');
  check((await act('verify', { ...checks(await html(admin, review)), note: '' })).status() === 400, 'authority without a letter needs a written note');
  check((await act('verify', { ...checks(page) })).status() === 409, 'an outdated page cannot record checks');
  check((await act('reject', { reason: '  ' })).status() === 400, 'rejection needs a reason');
  check((await act('request-information', { message: ' ' })).status() === 400, 'an information request needs a message');

  // --- Documents
  const doc = page.match(/\/admin\/school-reviews\/[0-9a-f-]{36}\/documents\/[0-9a-f-]{36}/)[0], docId = doc.split('/').pop();
  const opened = await admin.get(doc);
  check(opened.status() === 200 && opened.headers()['content-type'] === 'application/pdf' && /^inline/.test(opened.headers()['content-disposition']) &&
    /no-store/.test(opened.headers()['cache-control']) && opened.headers()['x-content-type-options'] === 'nosniff', 'admin opens the document inline, never cached');
  const applicant = await signIn(first.email, password, '/school-login/school-login.html');
  const other = await signIn(gov.email, password, '/school-login/school-login.html');
  check((await applicant.get('/school-application/documents/' + docId)).status() === 200, 'the applicant opens their own document');
  check((await other.get('/school-application/documents/' + docId)).status() === 404, 'another school cannot open it');
  check(denied(await guest.get(doc, { maxRedirects: 0 })) && denied(await guest.get('/school-application/documents/' + docId, { maxRedirects: 0 })), 'a visitor cannot open it');
  check(denied(await applicant.get(doc, { maxRedirects: 0 })) && denied(await applicant.get(review, { maxRedirects: 0 })), 'the applicant cannot open the admin page or document route');
  check((await admin.get(`${govReview}/documents/${docId}`)).status() === 404, 'a document is only served under its own application');
  const student = `student-${tag}@example.test`;
  await post(guest, '/register', { Role: 'Student', Name: 'Student', Email: student, Password: password, ConfirmPassword: password });
  const studentClient = await signIn(student, password);
  check(denied(await studentClient.get('/school-application/documents/' + docId, { maxRedirects: 0 })) && denied(await studentClient.get(doc, { maxRedirects: 0 })), 'a student cannot open it');
  check(denied(await applicant.post(`${review}/approve`, { multipart: { __RequestVerificationToken: await token(applicant, '/account') }, maxRedirects: 0 })), 'the applicant cannot approve their own school');

  // --- Request information and resubmission
  const edited = { ...first.fields, OfficialEmail: first.email, Address: 'Corrected street 2', AuthorizationLetter: pdf('letter.pdf') };
  delete edited.Evidence; for (const key of ['email', 'password', 'confirmPassword']) delete edited[key];
  check((await post(applicant, '/school-application', edited, '/account')).status() === 409, 'no edit while the application is under review');
  await act('verify', checks(await html(admin, review)));
  check((await act('request-information', { message: 'Attach the authorization letter ' + tag })).status() === 302, 'the admin requests missing information');
  check((await act('approve')).status() === 409, 'no approval while information is outstanding, even with all checks saved');
  check((await act('request-information', { message: 'again' })).status() === 409, 'only one open request at a time');
  const asked = await html(applicant, '/school-application');
  check(asked.includes('Attach the authorization letter ' + tag) && asked.includes('school-application-form'), 'the applicant sees the message and the form');
  check((await html(applicant, '/school-dashboard/school-dashboard.html')).includes('نحتاج معلومات إضافية لإكمال مراجعة طلب مدرستك.'), 'the applicant is notified');
  check((await post(applicant, '/school-application', { ...edited, NationalNumber: '' })).status() === 200, 'an incomplete resubmission is refused');
  check((await post(applicant, '/school-application', { ...edited, NationalNumber: same })).status() === 200, "a resubmission cannot take another school's number");
  check((await post(applicant, '/school-application', edited)).status() === 302, 'the applicant resubmits');
  const again = await html(admin, review);
  check(again.includes('Corrected street 2') && again.includes('letter.pdf') && again.includes('license.pdf') && !/name="legitimacy"[^>]*checked/.test(again), 'the new values are shown, the old file is kept and the checks are cleared');
  check((await act('approve')).status() === 409, 'resubmitted values must be verified again');

  // --- Decisions
  check((await act('verify', { ...checks(again), note: '' })).status() === 302, 'with a letter no note is needed');
  const manage = '/school-management/school-management.html';
  const decisions = await Promise.all([act('approve'), act('approve')]);
  check(decisions.map(r => r.status()).sort().join() === '302,409', 'two simultaneous approvals: only one is applied');
  check((await act('reject', { reason: 'late' })).status() === 409, 'a decided application cannot be decided again');
  check((await html(applicant, '/school-dashboard/school-dashboard.html')).includes(manage), 'the approved applicant manages the school');
  check((await html(applicant, '/school-application')).includes('data-application-status="Approved"'), 'the applicant sees the approval');
  check((await act('reject', { reason: 'Not a real school ' + tag }, govReview)).status() === 302, 'the admin rejects with a reason');
  const rejected = await html(other, '/school-application');
  check(rejected.includes('Not a real school ' + tag) && !rejected.includes('school-application-form'), 'the rejected applicant sees the reason and cannot edit');
  check(!(await html(other, '/school-dashboard/school-dashboard.html')).includes(manage), 'the rejected applicant manages nothing');
  check((await apply({ Name: gov.name, SchoolType: 'Public', LicenseNumber: undefined, NationalNumber: undefined })).response.status() === 302, 'a rejected school can apply again');
  await refused({ Name: first.name }, 'an approved school cannot be registered again');
})().catch(error => failures.push(error.stack)).finally(async () => {
  for (const c of contexts) await c.dispose();
  console.log(`${passed} passed, ${failures.length} failed`); for (const f of failures) console.log('FAILED: ' + f);
  process.exitCode = failures.length ? 1 : 0;
});
