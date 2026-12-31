// Final verification fixture: this script can connect only to the dedicated LocalDB catalog.
const assert = require('node:assert/strict');
const { registerSchool, verifySchool } = require('./school-application-fixture.cjs');
const { randomUUID } = require('node:crypto');
const { spawn, execFileSync } = require('node:child_process');
const { createServer } = require('node:net');
const { once } = require('node:events');
const path = require('node:path');
const catalog = require('./isolated-catalog.cjs');
const { request, chromium } = require(catalog.playwrightPath);
const { auditAccessibility } = require('./final-accessibility.cjs');

const { database, instance, repository } = catalog;
const root = path.join(repository, 'Orbit.Web');
function sql(statement) {
  return execFileSync('sqlcmd', ['-S', instance, '-d', database, '-E', '-C', '-I', '-b', '-W', '-h', '-1', '-Q',
    `SET NOCOUNT ON; IF DB_NAME() <> N'${database}' THROW 51000, 'Wrong database', 1; ${statement}`],
    { encoding: 'utf8' }).trim();
}
async function main() {
  catalog.provision(); // the instance and catalog are created on demand: no dependency on a database somebody deleted
  assert.equal(sql('SELECT DB_NAME();'), database);
  const socket = createServer(); socket.listen(0, '127.0.0.1'); await once(socket, 'listening');
  const baseURL = `https://localhost:${socket.address().port}`; await new Promise(resolve => socket.close(resolve));
  const env = { ...process.env, ASPNETCORE_ENVIRONMENT: 'AreaMigrationTest', DOTNET_ENVIRONMENT: 'AreaMigrationTest',
    Orbit__AreaMigrationTest__Database: database, Orbit__AreaMigrationTest__SqlInstance: instance,
    Orbit__SecurityMail__EnableSmtp: 'false', ASPNETCORE_URLS: baseURL, Logging__LogLevel__Default: 'Warning' };
  delete env.Orbit__DevelopmentDatabase;
  const fixtureTag = randomUUID().slice(0, 8);
  const adminEmail = `final-${fixtureTag}-admin@example.test`;
  const adminPassword = 'FinalAdmin!1' + randomUUID();
  const secondAdminEmail = `final-${fixtureTag}-admin2@example.test`;
  const secondAdminPassword = 'FinalAdmin!1' + randomUUID();
  execFileSync('dotnet', ['run', '--project', 'tests/FinalVerificationAdmin/FinalVerificationAdmin.csproj', '-c', 'Release'],
    { cwd: repository, env: { ...env,
      ORBIT_FINAL_ADMIN_EMAIL: adminEmail, ORBIT_FINAL_ADMIN_PASSWORD: adminPassword }, encoding: 'utf8' });
  execFileSync('dotnet', ['run', '--project', 'tests/FinalVerificationAdmin/FinalVerificationAdmin.csproj', '-c', 'Release', '--no-build'],
    { cwd: repository, env: { ...env,
      ORBIT_FINAL_ADMIN_EMAIL: secondAdminEmail, ORBIT_FINAL_ADMIN_PASSWORD: secondAdminPassword }, encoding: 'utf8' });
  const host = spawn('dotnet', ['bin/Release/net10.0/Orbit.Web.dll'],
    { cwd: root, env, windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] });
  let logs = ''; for (const stream of [host.stdout, host.stderr]) stream.on('data', chunk => logs += chunk);
  const contexts = []; let browser;
  try {
    const session = async () => { const ctx = await request.newContext({ baseURL, maxRedirects: 0, ignoreHTTPSErrors: true }); contexts.push(ctx); return ctx; };
    const guest = await session();
    for (let n = 0; n < 100; n++) {
      try { if ((await guest.get('/login', { timeout: 500 })).status() === 200) break; } catch {}
      if (n === 99 || host.exitCode !== null) throw Error('Host did not start: ' + logs);
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    const dashboard = '/student-dashboard/student-dashboard.html';
    const guestDashboard = await guest.get(dashboard);
    assert.equal(guestDashboard.status(), 302, 'guest student-dashboard challenge');
    assert.match(guestDashboard.headers().location, /\/login\?/i);
    const tag = fixtureTag, password = 'Final!1' + randomUUID();
    const subjects = sql("SELECT TOP (1) Id FROM dbo.SubjectCatalog WHERE IsActive=1 ORDER BY Id;");
    const accounts = [];
    async function postForm(ctx, path, fields, tokenPath = path, headers = {}) {
      const page = await ctx.get(tokenPath); assert.equal(page.status(), 200, tokenPath);
      const token = (await page.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)?.[1];
      assert.ok(token, 'antiforgery token ' + path);
      return ctx.post(path, { form: { ...fields, __RequestVerificationToken: token }, headers, maxRedirects: 0 });
    }
    for (const role of ['Student', 'Teacher', 'School', 'School2']) {
      const ctx = await session(), school = role.startsWith('School'), email = `final-${tag}-${role.toLowerCase()}@example.test`;
      const fields = { Role: school ? 'School' : role, Name: school ? `Final ${tag} ${role}` : `Final ${role}`, Email: email,
        Password: password, ConfirmPassword: password };
      if (role === 'Teacher') Object.assign(fields, { SubjectId: subjects, Phone: '079 123 4567', Qualification: 'Test degree', ExperienceYears: '3', TeacherLocation: 'Amman' });
      assert.equal((school ? await registerSchool(ctx, fields.Name, email, password) : await postForm(ctx, '/register', fields)).status(), 302, `${role} registration`);
      assert.equal((await postForm(ctx, school ? '/school-login/school-login.html' : '/login',
        { Email: email, Password: password })).status(), 302, `${role} sign-in`);
      accounts.push({ role, ctx, email });
    }
    const student = accounts[0].ctx, teacher = accounts[1].ctx, school = accounts[2].ctx;
    const admin = await session();
    assert.equal((await postForm(admin, '/login', { Email: adminEmail, Password: adminPassword })).status(), 302, 'admin sign-in');
    const secondAdmin = await session();
    assert.equal((await postForm(secondAdmin, '/login',
      { Email: secondAdminEmail, Password: secondAdminPassword })).status(), 302, 'second admin sign-in');
    const schoolIds = accounts.slice(2).map(account => sql(`SELECT m.SchoolId FROM dbo.SchoolMemberships m JOIN dbo.AspNetUsers u ON u.Id=m.UserId WHERE u.Email=N'${account.email}';`));
    for (const schoolId of schoolIds) {
      const reviewId = sql(`SELECT Id FROM dbo.SchoolRegistrationReviews WHERE SchoolId='${schoolId}';`);
      assert.equal((await verifySchool(admin, reviewId)).status(), 302, 'school verification');
      assert.equal((await postForm(admin, `/admin/school-reviews/${reviewId}/approve`,
        { reason: 'Final verification fixture' }, '/admin/school-reviews')).status(), 302, 'school approval');
    }
    for (const path of ['/admin', '/admin/school-reviews', '/admin/subscriptions', '/admin/moderation',
      '/admin/insights/reports', '/admin/audit-logs'])
      assert.equal((await admin.get(path)).status(), 200, 'admin route ' + path);
    const teacherId = sql(`SELECT Id FROM dbo.AspNetUsers WHERE Email=N'${accounts[1].email}';`);
    for (const [kind, ownerId] of [['teacher', teacherId], ['school', schoolIds[0]]]) {
      const activation = `/admin/subscriptions/${kind}/${ownerId}/activate`;
      assert.equal((await admin.get(activation)).status(), 200, kind + ' activation form');
      assert.equal((await postForm(admin, activation,
        { duration: 'ThirtyDays', reason: 'Final verification fixture', version: 'none', confirmed: 'true' })).status(),
      302, kind + ' manual activation');
    }
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.Subscriptions WHERE TeacherUserId='${teacherId}' OR SchoolId='${schoolIds[0]}';`), '2');
    assert.equal((await teacher.get('/lesson-planner')).status(), 200, 'teacher planner after activation');
    const yearsRoot = `/schools/${schoolIds[0]}/academic-years`, yearName = `Final ${tag} Year`;
    assert.equal((await postForm(school, yearsRoot + '/save',
      { Name: yearName, StartDate: '2026-09-01', EndDate: '2027-08-31' }, yearsRoot)).status(), 302, 'year create');
    const yearId = sql(`SELECT Id FROM dbo.AcademicYears WHERE SchoolId='${schoolIds[0]}' AND Name=N'${yearName}';`);
    const yearVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.AcademicYears WHERE Id='${yearId}';`);
    assert.equal((await postForm(school, yearsRoot + `/${yearId}/activate`,
      { version: yearVersion, confirmed: 'true' }, yearsRoot)).status(), 302, 'year activation');
    const sections = yearsRoot + `/${yearId}/sections`;
    assert.equal((await postForm(school, sections + '/create',
      { gradeLevel: '9', codes: 'A', confirmed: 'true' }, sections)).status(), 302, 'section create');
    const gradeId = sql(`SELECT TOP (1) GradeId FROM dbo.Sections WHERE SchoolId='${schoolIds[0]}' AND AcademicYearId='${yearId}';`);
    const sectionId = sql(`SELECT TOP (1) Id FROM dbo.Sections WHERE SchoolId='${schoolIds[0]}' AND AcademicYearId='${yearId}';`);
    const roster = yearsRoot + `/${yearId}/roster`;
    const issuedEmail = `final-${tag}-enrolled@example.test`;
    const issued = await postForm(school, roster + '/issue',
      { Name: `Final ${tag} Enrolled`, Email: issuedEmail, GradeId: gradeId, SectionId: sectionId, Confirmed: 'true' }, roster);
    assert.equal(issued.status(), 200, 'issue enrolled student');
    const issuedPassword = (await issued.text()).match(/id="issued-password"[^>]*value="([^"]+)"/)?.[1];
    assert.ok(issuedPassword, 'one-time issued password');
    const enrolled = await session();
    assert.equal((await postForm(enrolled, '/login', { Email: issuedEmail, Password: issuedPassword })).status(), 302, 'issued student login');
    assert.equal((await postForm(enrolled, '/account/change-password', { CurrentPassword: issuedPassword,
      NewPassword: password, ConfirmPassword: password })).status(), 302, 'forced password change');
    for (const path of ['/exchange', '/exchange/new', '/student-dashboard/student-dashboard.html'])
      assert.equal((await enrolled.get(path)).status(), 200, 'enrolled student route ' + path);
    assert.equal((await postForm(school, `/schools/${schoolIds[0]}/exam-grades/policies`,
      { yearId, semester: '1' }, `/schools/${schoolIds[0]}/exam-grades`)).status(), 302, 'grading policy draft');
    const planTitle = `Final ${tag} Worksheet`;
    browser = await chromium.launch({ channel: 'msedge', headless: true });
    const teacherBrowser = await browser.newContext({ ignoreHTTPSErrors: true });
    await teacherBrowser.addCookies((await teacher.storageState()).cookies);
    const planPage = await teacherBrowser.newPage();
    // The blank manual form is no longer offered: save a minimal preparation, then complete it in the kept editor.
    const seeded = await postForm(teacher, '/lesson-planner/save', { 'Input.Title': planTitle, 'Input.Subject': 'Physics',
      'Input.Topic': 'Forces', 'Input.GradeLevel': '9', 'Input.Status': 'Draft' }, '/account');
    assert.equal(seeded.status(), 302, 'minimal preparation saved');
    await planPage.goto(baseURL + seeded.headers().location + '/edit');
    for (const [field, value] of Object.entries({ Title: planTitle, Subject: 'Physics', Topic: 'Forces',
      GradeLevel: '9', Objectives: 'Understand forces', Strategies: 'Cooperative',
      Activities: 'Solve examples', Worksheet: 'Find acceleration', AnswerKey: 'PRIVATE ANSWER 5' }))
      await planPage.locator(`[name="Input.${field}"]`).fill(value);
    await planPage.locator('[name="Input.SessionCount"]').fill('4');
    await planPage.locator('[name="Input.UnitTitle"]').fill('Motion unit');
    await planPage.locator('[name="Input.Curriculum"]').fill('Jordan curriculum');
    await planPage.locator('[name="Input.FromDate"]').fill('2026-12-01');
    await planPage.locator('[name="Input.ToDate"]').fill('2026-12-31');
    await planPage.locator('[name="Input.StageRows[0].Outcomes"]').fill('Recognize acceleration');
    await planPage.locator('[name="Input.FollowUps[0].Achieved"]').fill('Students solved examples');
    await planPage.locator('[name="Input.ReflectionChallenges"]').fill('PRIVATE REFLECTION');
    await planPage.locator('form.planner-form button[type="submit"]').click();
    assert.match(planPage.url(), /\/lesson-planner\/[0-9a-f-]{36}$/i, 'plan save: ' + (await planPage.locator('body').innerText()).slice(0, 240));
    await teacherBrowser.close();
    const planId = sql(`SELECT Id FROM dbo.LessonPlans WHERE TeacherId='${teacherId}' AND Title=N'${planTitle}';`);
    assert.ok(/^[0-9a-f-]{36}$/i.test(planId), 'persisted plan');
    assert.equal(sql(`SELECT Status FROM dbo.LessonPlans WHERE Id='${planId}';`), 'Draft');
    assert.equal(sql(`SELECT SessionCount FROM dbo.LessonPlans WHERE Id='${planId}';`), '4',
      'four-session manual structure persisted');
    const exported = await teacher.get(`/lesson-planner/${planId}/export.json`);
    assert.equal(exported.status(), 200, 'owner JSON export');
    assert.ok((await exported.text()).includes('PRIVATE ANSWER 5'), 'owner can export private key');
    assert.ok((await exported.text()).includes('PRIVATE REFLECTION'), 'owner can export private reflection');
    assert.equal((await student.get(`/lesson-planner/${planId}/export.json`)).status(), 302, 'student private export denied');
    assert.equal((await postForm(teacher, `/lesson-planner/templates/from-plan/${planId}`,
      { name: `Final ${tag} Template` }, `/lesson-planner/${planId}`)).status(), 302, 'template from plan');
    // The school/teacher linking endpoints are covered by the historical isolated suite.
    // Seed their minimal result here to exercise the newer planner/worksheet integration.
    const schoolSubjectId = randomUUID(), schoolTeacherId = randomUUID(), teachingId = randomUUID();
    const schoolChannelId = randomUUID();
    const teacherProfileId = sql(`SELECT Id FROM dbo.Teachers WHERE UserId='${teacherId}';`);
    sql(`INSERT dbo.SchoolSubjects(Id,SchoolId,CatalogSubjectId,Name,NormalizedName)
      VALUES('${schoolSubjectId}','${schoolIds[0]}','${subjects}','Physics','PHYSICS');
      INSERT dbo.SchoolTeachers(Id,SchoolId,TeacherId) VALUES('${schoolTeacherId}','${schoolIds[0]}','${teacherProfileId}');
      INSERT dbo.TeachingAssignments(Id,SchoolId,AcademicYearId,SectionId,SubjectId,SchoolTeacherId)
      VALUES('${teachingId}','${schoolIds[0]}','${yearId}','${sectionId}','${schoolSubjectId}','${schoolTeacherId}');
      INSERT dbo.Channels(Id,SchoolId,AcademicYearId,SubjectId,OwnerUserId,Kind,NameEn,SchoolTargetKey,IsPrivate,Status,CreatedAt,UpdatedAt)
      VALUES('${schoolChannelId}','${schoolIds[0]}','${yearId}','${schoolSubjectId}','${teacherId}',
        'School','Final ${tag} school channel','Final ${tag}',1,'Active',SYSUTCDATETIME(),SYSUTCDATETIME());
      INSERT dbo.ChannelSections(ChannelId,SectionId,SchoolId,AcademicYearId,SubjectId)
      VALUES('${schoolChannelId}','${sectionId}','${schoolIds[0]}','${yearId}','${schoolSubjectId}');`);
    const readyPage = await browser.newContext({ ignoreHTTPSErrors: true });
    await readyPage.addCookies((await teacher.storageState()).cookies);
    const editor = await readyPage.newPage();
    await editor.goto(baseURL + `/lesson-planner/${planId}/edit`);
    await editor.locator('[name="Input.Status"]').selectOption('Ready');
    await editor.locator('[name="Input.TeachingAssignmentId"]').selectOption(teachingId);
    await editor.locator('form.planner-form button[type="submit"]').click();
    assert.match(editor.url(), new RegExp(`/lesson-planner/${planId}$`, 'i'), 'Ready plan save');
    await readyPage.close();
    assert.equal(sql(`SELECT Status FROM dbo.LessonPlans WHERE Id='${planId}';`), 'Ready');
    assert.equal((await postForm(teacher, `/lesson-planner/${planId}/shares`,
      { channelId: schoolChannelId, version: sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.LessonPlans WHERE Id='${planId}';`), confirmed: 'true' },
      `/lesson-planner/${planId}`)).status(), 302, 'plan shared');
    const shareId = sql(`SELECT Id FROM dbo.LessonPlanShares WHERE LessonPlanId='${planId}' AND ChannelId='${schoolChannelId}' AND RevokedAt IS NULL;`);
    const sharedPlan = await enrolled.get(`/lesson-planner/shared/${shareId}`);
    assert.equal(sharedPlan.status(), 200, 'student shared plan');
    assert.ok(!(await sharedPlan.text()).includes('PRIVATE ANSWER 5'), 'answer key hidden from student');
    assert.ok(!(await sharedPlan.text()).includes('PRIVATE REFLECTION'), 'reflection hidden from student');
    const previewToken = (await (await teacher.get(`/lesson-planner/${planId}`)).text())
      .match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)?.[1];
    assert.ok(previewToken);
    const onePixel = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jzS8AAAAASUVORK5CYII=', 'base64');
    assert.equal((await teacher.post(`/lesson-planner/${planId}/resources`, { multipart: {
      files: { name: 'figure.png', mimeType: 'image/png', buffer: onePixel },
      __RequestVerificationToken: previewToken }, maxRedirects: 0 })).status(), 302, 'plan resource upload');
    assert.equal((await teacher.post(`/lesson-planner/${planId}/resources`, { multipart: {
      files: { name: 'unsafe.txt', mimeType: 'text/plain', buffer: Buffer.from('not an image') },
      __RequestVerificationToken: previewToken }, maxRedirects: 0 })).status(), 400,
      'unsupported resource type rejected');
    assert.equal((await teacher.post(`/lesson-planner/${planId}/resources`, { multipart: {
      files: { name: 'large.png', mimeType: 'image/png', buffer: Buffer.alloc(5 * 1024 * 1024 + 1) },
      __RequestVerificationToken: previewToken }, maxRedirects: 0 })).status(), 400,
      'oversized resource rejected');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.LessonPlanResources WHERE LessonPlanId='${planId}';`), '1',
      'invalid resources not persisted');
    const resourceId = sql(`SELECT TOP (1) Id FROM dbo.LessonPlanResources WHERE LessonPlanId='${planId}' ORDER BY UploadedAt DESC;`);
    assert.equal((await teacher.get(`/lesson-planner/${planId}/resources/${resourceId}`)).status(), 200, 'owner download');
    assert.equal((await student.get(`/lesson-planner/${planId}/resources/${resourceId}`)).status(), 302, 'non-owner teacher route denied');
    assert.equal((await enrolled.get(`/lesson-planner/shared/${shareId}/resources/${resourceId}`)).status(), 200,
      'enrolled student shared resource');
    assert.equal((await student.get(`/lesson-planner/shared/${shareId}/resources/${resourceId}`)).status(), 404,
      'unenrolled student shared resource denied');
    const imageAtLimit = Buffer.concat([onePixel.subarray(0, -8),
      Buffer.alloc(5 * 1024 * 1024 - onePixel.length), onePixel.subarray(-8)]);
    const uploadAtLimit = () => teacher.post(`/lesson-planner/${planId}/resources`, { multipart: {
      files: { name: 'boundary.png', mimeType: 'image/png', buffer: imageAtLimit },
      __RequestVerificationToken: previewToken }, maxRedirects: 0 });
    assert.equal((await uploadAtLimit()).status(), 302, 'exact 5 MiB resource accepted');
    assert.equal((await uploadAtLimit()).status(), 302, 'second 5 MiB resource accepted');
    const concurrentUploads = await Promise.all([uploadAtLimit(), uploadAtLimit()]);
    assert.deepEqual(concurrentUploads.map(response => response.status()).sort(), [302, 400],
      'concurrent uploads cannot exceed four-file limit');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.LessonPlanResources WHERE LessonPlanId='${planId}';`), '4',
      'only one concurrent resource persisted');
    const prefill = await teacher.get(`/school-channels/${schoolChannelId}/assignments?worksheetPlanId=${planId}`);
    assert.equal(prefill.status(), 200, 'worksheet assignment prefill');
    const prefillHtml = await prefill.text();
    assert.ok(prefillHtml.includes('Find acceleration'), 'worksheet copied');
    assert.ok(!prefillHtml.includes('PRIVATE ANSWER 5'), 'answer key excluded from assignment');
    assert.equal((await enrolled.get(`/school-channels/${schoolChannelId}/assignments?worksheetPlanId=${planId}`)).status(), 404,
      'student cannot request worksheet prefill');
    const assignmentRoot = `/school-channels/${schoolChannelId}/assignments`;
    const worksheetTitle = `Final ${tag} Worksheet assignment`;
    assert.equal((await postForm(teacher, assignmentRoot,
      { Operation: 'draft', Title: worksheetTitle, Instructions: 'Find acceleration',
        Deadline: '2027-06-01T12:00', SectionIds: sectionId, MaximumScore: '100' },
      `${assignmentRoot}?worksheetPlanId=${planId}`)).status(), 302, 'worksheet saved as editable draft');
    const worksheetId = sql(`SELECT Id FROM dbo.EducationalAssignments WHERE ChannelId='${schoolChannelId}' AND Title=N'${worksheetTitle}';`);
    assert.equal(sql(`SELECT Status FROM dbo.EducationalAssignments WHERE Id='${worksheetId}';`), 'Draft');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.SubscriptionUsageEvents WHERE ResourceKind='Assignment' AND ResourceId='${worksheetId}';`),
      '0', 'draft does not consume quota');
    assert.equal((await enrolled.get(`${assignmentRoot}/${worksheetId}`)).status(), 404, 'student cannot read draft');
    const worksheetVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.EducationalAssignments WHERE Id='${worksheetId}';`);
    const publish = await Promise.all([postForm(teacher, `${assignmentRoot}/${worksheetId}`,
      { Operation: 'publish', Version: worksheetVersion }), postForm(teacher, `${assignmentRoot}/${worksheetId}`,
      { Operation: 'publish', Version: worksheetVersion })]);
    assert.deepEqual(publish.map(response => response.status()).sort(), [302, 409], 'one concurrent publication');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.SubscriptionUsageEvents WHERE ResourceKind='Assignment' AND ResourceId='${worksheetId}';`),
      '1', 'publication consumes quota once');
    assert.equal((await enrolled.get(`${assignmentRoot}/${worksheetId}`)).status(), 200, 'student sees published worksheet');
    const studentWorksheet = await enrolled.get(`${assignmentRoot}/${worksheetId}`);
    assert.ok(!(await studentWorksheet.text()).includes('PRIVATE ANSWER 5'), 'published worksheet excludes answer key');
    assert.equal((await postForm(enrolled, `${assignmentRoot}/${worksheetId}/submission`,
      { Text: 'Acceleration is five' })).status(), 302, 'student submission');
    const submissionId = sql(`SELECT TOP (1) s.Id FROM dbo.AssignmentSubmissions s
      WHERE s.AssignmentId='${worksheetId}' ORDER BY s.SubmittedAt DESC;`);
    const reviewPath = `${assignmentRoot}/${worksheetId}/submissions/${submissionId}`;
    assert.equal((await teacher.get(reviewPath)).status(), 200, 'teacher submission review');
    assert.equal((await student.get(reviewPath)).status(), 302, 'student cannot open teacher review');
    assert.equal((await postForm(teacher, `${reviewPath}/evaluation`,
      { Operation: 'save', Version: '', Score: '85', Feedback: 'Good reasoning' }, reviewPath)).status(), 302,
      'evaluation draft');
    const evaluationVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.AssignmentEvaluations WHERE SubmissionId='${submissionId}';`);
    assert.equal((await postForm(teacher, `${reviewPath}/evaluation`,
      { Operation: 'release', Version: evaluationVersion, Confirmed: 'true' }, reviewPath)).status(), 302,
      'evaluation released');
    const ownSubmission = await enrolled.get(`${assignmentRoot}/${worksheetId}/submission`);
    assert.equal(ownSubmission.status(), 200);
    assert.ok((await ownSubmission.text()).includes('85'), 'student sees released score');
    assert.equal((await student.get(`${assignmentRoot}/${worksheetId}/submission`)).status(), 404,
      'other student cannot read submission');
    const examRoot = `/schools/${schoolIds[0]}/exam-grades`;
    const enrollmentId = sql(`SELECT e.Id FROM dbo.StudentEnrollments e JOIN dbo.SchoolStudents ss
      ON ss.Id=e.SchoolStudentId JOIN dbo.Students st ON st.Id=ss.StudentId
      JOIN dbo.AspNetUsers u ON u.Id=st.UserId WHERE u.Email=N'${issuedEmail}' AND e.AcademicYearId='${yearId}';`);
    const secondCatalog = sql(`SELECT TOP (1) Id FROM dbo.SubjectCatalog WHERE IsActive=1 AND Id<>'${subjects}' ORDER BY Id;`);
    assert.ok(secondCatalog, 'distinct second catalog subject');
    const secondSubjectId = randomUUID(), secondTeachingId = randomUUID();
    sql(`INSERT dbo.SchoolSubjects(Id,SchoolId,CatalogSubjectId,Name,NormalizedName)
      VALUES('${secondSubjectId}','${schoolIds[0]}','${secondCatalog}','Mathematics','MATHEMATICS');
      INSERT dbo.TeachingAssignments(Id,SchoolId,AcademicYearId,SectionId,SubjectId,SchoolTeacherId)
      VALUES('${secondTeachingId}','${schoolIds[0]}','${yearId}','${sectionId}','${secondSubjectId}','${schoolTeacherId}');`);
    const examIds = [];
    for (const semester of [1, 2]) {
      let policyId = sql(`SELECT TOP (1) Id FROM dbo.GradingPolicies WHERE SchoolId='${schoolIds[0]}'
        AND AcademicYearId='${yearId}' AND SemesterNumber=${semester} ORDER BY CreatedAt DESC;`);
      if (!policyId) {
        assert.equal((await postForm(school, `${examRoot}/policies`, { yearId, semester: String(semester) }, examRoot)).status(), 302);
        policyId = sql(`SELECT TOP (1) Id FROM dbo.GradingPolicies WHERE SchoolId='${schoolIds[0]}'
          AND AcademicYearId='${yearId}' AND SemesterNumber=${semester} ORDER BY CreatedAt DESC;`);
      }
      const policyVersion = () => sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.GradingPolicies WHERE Id='${policyId}';`);
      assert.equal((await postForm(school, `${examRoot}/policies/${policyId}/categories`,
        { name: 'Exam', weight: semester === 1 ? '40' : '100', version: policyVersion() }, `${examRoot}/policies/${policyId}`)).status(), 302,
      'weighted category');
      if (semester === 1)
        assert.equal((await postForm(school, `${examRoot}/policies/${policyId}/categories`,
          { name: 'Project', weight: '60', version: policyVersion() }, `${examRoot}/policies/${policyId}`)).status(), 302,
        'second weighted category');
      assert.equal((await postForm(school, `${examRoot}/policies/${policyId}/activate`,
        { version: policyVersion(), confirmed: 'true' }, `${examRoot}/policies/${policyId}`)).status(), 302,
      'grading policy activation');
      const categoryId = sql(`SELECT Id FROM dbo.GradingCategories WHERE PolicyId='${policyId}' AND Name='Exam';`);
      const examTitle = `Final ${tag} Exam ${semester}`;
      assert.equal((await postForm(school, `${examRoot}/assessments`,
        { yearId, semester: String(semester), assignmentId: teachingId, categoryId,
          title: examTitle, maximumScore: '100', scheduledDate: '2026-12-15' }, examRoot)).status(), 302,
      'exam draft');
      const examId = sql(`SELECT Id FROM dbo.ExamAssessments WHERE SchoolId='${schoolIds[0]}' AND Title=N'${examTitle}';`);
      examIds.push(examId);
      const examVersion = () => sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.ExamAssessments WHERE Id='${examId}';`);
      assert.equal((await postForm(school, `${examRoot}/assessments/${examId}/open`,
        { version: examVersion(), confirmed: 'true' }, `${examRoot}/assessments/${examId}`)).status(), 302,
      'exam opened');
      assert.equal((await teacher.get(`/teacher/exams/${examId}`)).status(), 200, 'assigned teacher exam');
      assert.equal((await postForm(teacher, `/teacher/exams/${examId}/marks/${enrollmentId}`,
        { state: 'Recorded', score: semester === 1 ? '80' : '90', version: '' }, `/teacher/exams/${examId}`)).status(), 302,
      'teacher mark');
      assert.equal((await postForm(teacher, `/teacher/exams/${examId}/submit`,
        { version: examVersion(), confirmed: 'true' }, `/teacher/exams/${examId}`)).status(), 302,
      'exam submitted');
      assert.equal((await postForm(school, `${examRoot}/assessments/${examId}/publish`,
        { version: examVersion(), confirmed: 'true' }, `${examRoot}/assessments/${examId}`)).status(), 302,
      'exam published');
      if (semester === 1) {
        const projectCategory = sql(`SELECT Id FROM dbo.GradingCategories WHERE PolicyId='${policyId}' AND Name='Project';`);
        const projectTitle = `Final ${tag} Project`;
        assert.equal((await postForm(school, `${examRoot}/assessments`,
          { yearId, semester: '1', assignmentId: teachingId, categoryId: projectCategory,
            title: projectTitle, maximumScore: '100', scheduledDate: '2026-12-16' }, examRoot)).status(), 302,
        'project assessment draft');
        const projectId = sql(`SELECT Id FROM dbo.ExamAssessments WHERE SchoolId='${schoolIds[0]}' AND Title=N'${projectTitle}';`);
        const projectVersion = () => sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.ExamAssessments WHERE Id='${projectId}';`);
        assert.equal((await postForm(school, `${examRoot}/assessments/${projectId}/open`,
          { version: projectVersion(), confirmed: 'true' }, `${examRoot}/assessments/${projectId}`)).status(), 302);
        assert.equal((await postForm(teacher, `/teacher/exams/${projectId}/marks/${enrollmentId}`,
          { state: 'Recorded', score: '60', version: '' }, `/teacher/exams/${projectId}`)).status(), 302);
        assert.equal((await postForm(teacher, `/teacher/exams/${projectId}/submit`,
          { version: projectVersion(), confirmed: 'true' }, `/teacher/exams/${projectId}`)).status(), 302);
        assert.equal((await postForm(school, `${examRoot}/assessments/${projectId}/publish`,
          { version: projectVersion(), confirmed: 'true' }, `${examRoot}/assessments/${projectId}`)).status(), 302);
      }
      for (const [categoryName, score] of (semester === 1 ? [['Exam', '70'], ['Project', '50']] : [['Exam', '80']])) {
        const secondCategoryId = sql(`SELECT Id FROM dbo.GradingCategories WHERE PolicyId='${policyId}' AND Name='${categoryName}';`);
        const secondTitle = `Final ${tag} Mathematics ${categoryName} ${semester}`;
        assert.equal((await postForm(school, `${examRoot}/assessments`,
          { yearId, semester: String(semester), assignmentId: secondTeachingId, categoryId: secondCategoryId,
            title: secondTitle, maximumScore: '100', scheduledDate: '2026-12-17' }, examRoot)).status(), 302,
        'second-subject assessment draft');
        const secondExamId = sql(`SELECT Id FROM dbo.ExamAssessments WHERE SchoolId='${schoolIds[0]}' AND Title=N'${secondTitle}';`);
        const secondVersion = () => sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.ExamAssessments WHERE Id='${secondExamId}';`);
        assert.equal((await postForm(school, `${examRoot}/assessments/${secondExamId}/open`,
          { version: secondVersion(), confirmed: 'true' }, `${examRoot}/assessments/${secondExamId}`)).status(), 302);
        assert.equal((await postForm(teacher, `/teacher/exams/${secondExamId}/marks/${enrollmentId}`,
          { state: 'Recorded', score, version: '' }, `/teacher/exams/${secondExamId}`)).status(), 302);
        assert.equal((await postForm(teacher, `/teacher/exams/${secondExamId}/submit`,
          { version: secondVersion(), confirmed: 'true' }, `/teacher/exams/${secondExamId}`)).status(), 302);
        assert.equal((await postForm(school, `${examRoot}/assessments/${secondExamId}/publish`,
          { version: secondVersion(), confirmed: 'true' }, `${examRoot}/assessments/${secondExamId}`)).status(), 302);
      }
      const reportPath = `${examRoot}/reports/${yearId}/${semester}/${enrollmentId}`;
      assert.equal((await school.get(reportPath)).status(), 200, 'semester report preview');
      assert.equal((await postForm(school, `${reportPath}/publish`, { confirmed: 'true' }, reportPath)).status(), 302,
      'semester report published');
      const published = sql(`SELECT TOP (1) Percentage FROM dbo.SemesterReportSubjects WHERE SubjectId='${schoolSubjectId}' AND ReportCardId IN
        (SELECT Id FROM dbo.SemesterReportCards WHERE EnrollmentId='${enrollmentId}' AND SemesterNumber=${semester})`);
      assert.equal(Number(published), semester === 1 ? 68 : 90, 'weighted semester percentage');
      const secondPublished = sql(`SELECT Percentage FROM dbo.SemesterReportSubjects WHERE SubjectId='${secondSubjectId}'
        AND ReportCardId IN (SELECT Id FROM dbo.SemesterReportCards WHERE EnrollmentId='${enrollmentId}' AND SemesterNumber=${semester});`);
      assert.equal(Number(secondPublished), semester === 1 ? 58 : 80, 'second-subject weighted semester percentage');
      assert.equal(sql(`SELECT COUNT(DISTINCT SubjectId) FROM dbo.SemesterReportSubjects WHERE ReportCardId IN
        (SELECT Id FROM dbo.SemesterReportCards WHERE EnrollmentId='${enrollmentId}' AND SemesterNumber=${semester});`),
        '2', 'semester report isolates two subjects');
    }
    const annualPath = `${examRoot}/annual-reports/${yearId}/${enrollmentId}`;
    assert.equal((await school.get(annualPath)).status(), 200, 'annual report preview');
    const cardIds = [1, 2].map(semester => sql(`SELECT TOP (1) Id FROM dbo.SemesterReportCards WHERE EnrollmentId='${enrollmentId}'
      AND SemesterNumber=${semester} ORDER BY VersionNumber DESC;`));
    assert.equal((await postForm(school, `${annualPath}/publish`,
      { semester1Id: cardIds[0], semester2Id: cardIds[1], confirmed: 'true' }, annualPath)).status(), 302,
      'annual report published');
    assert.equal(Number(sql(`SELECT TOP (1) AnnualPercentage FROM dbo.AnnualReportSubjects WHERE SubjectId='${schoolSubjectId}' AND ReportCardId IN
      (SELECT Id FROM dbo.AnnualReportCards WHERE EnrollmentId='${enrollmentId}')`)), 79,
      'annual calculation from semester snapshots');
    assert.equal(Number(sql(`SELECT AnnualPercentage FROM dbo.AnnualReportSubjects WHERE SubjectId='${secondSubjectId}'
      AND ReportCardId IN (SELECT TOP (1) Id FROM dbo.AnnualReportCards WHERE EnrollmentId='${enrollmentId}' ORDER BY VersionNumber DESC)`)),
      69, 'second-subject annual calculation');
    assert.equal((await enrolled.get('/student/exam-results')).status(), 200, 'student published results');
    const markId = sql(`SELECT Id FROM dbo.ExamMarks WHERE AssessmentId='${examIds[0]}' AND EnrollmentId='${enrollmentId}';`);
    assert.equal((await postForm(teacher, `/teacher/exams/${examIds[0]}/marks/${markId}/correction`,
      { state: 'Recorded', score: '100', reason: 'Final verification correction' }, `/teacher/exams/${examIds[0]}`)).status(),
    302, 'teacher correction request');
    const correctionId = sql(`SELECT Id FROM dbo.ExamMarkCorrections WHERE MarkId='${markId}' AND State='Pending';`);
    const correctionVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.ExamMarkCorrections WHERE Id='${correctionId}';`);
    assert.equal((await postForm(school, `${examRoot}/corrections/${correctionId}/approve`,
      { version: correctionVersion, confirmed: 'true' }, `${examRoot}/assessments/${examIds[0]}`)).status(), 302,
      'manager correction approval');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.SemesterReportCards WHERE EnrollmentId='${enrollmentId}' AND SemesterNumber=1;`),
      '1', 'original semester snapshot retained');
    assert.equal((await postForm(school, `${examRoot}/reports/${yearId}/1/${enrollmentId}/publish`,
      { previousId: cardIds[0], reason: 'Approved mark correction', confirmed: 'true' },
      `${examRoot}/reports/${yearId}/1/${enrollmentId}`)).status(), 302, 'corrected semester card');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.SemesterReportCards WHERE EnrollmentId='${enrollmentId}' AND SemesterNumber=1;`),
      '2', 'semester versions retained');
    const correctedCardId = sql(`SELECT TOP (1) Id FROM dbo.SemesterReportCards WHERE EnrollmentId='${enrollmentId}'
      AND SemesterNumber=1 ORDER BY VersionNumber DESC;`);
    const annualVersion1 = sql(`SELECT TOP (1) Id FROM dbo.AnnualReportCards WHERE EnrollmentId='${enrollmentId}' ORDER BY VersionNumber DESC;`);
    assert.equal((await postForm(school, `${annualPath}/publish`,
      { semester1Id: correctedCardId, semester2Id: cardIds[1], previousId: annualVersion1,
        reason: 'Corrected semester result', confirmed: 'true' }, annualPath)).status(), 302,
      'corrected annual card');
    assert.equal(Number(sql(`SELECT TOP (1) AnnualPercentage FROM dbo.AnnualReportSubjects WHERE SubjectId='${schoolSubjectId}' AND ReportCardId IN
      (SELECT TOP (1) Id FROM dbo.AnnualReportCards WHERE EnrollmentId='${enrollmentId}' ORDER BY VersionNumber DESC)`)), 83,
      'corrected annual calculation');
    assert.equal(Number(sql(`SELECT AnnualPercentage FROM dbo.AnnualReportSubjects WHERE SubjectId='${secondSubjectId}'
      AND ReportCardId IN (SELECT TOP (1) Id FROM dbo.AnnualReportCards WHERE EnrollmentId='${enrollmentId}' ORDER BY VersionNumber DESC)`)),
      69, 'second subject unaffected by first-subject correction');
    assert.equal(Number(sql(`SELECT AnnualPercentage FROM dbo.AnnualReportSubjects WHERE SubjectId='${schoolSubjectId}'
      AND ReportCardId='${annualVersion1}';`)), 79, 'original first-subject annual snapshot retained');
    assert.equal(Number(sql(`SELECT AnnualPercentage FROM dbo.AnnualReportSubjects WHERE SubjectId='${secondSubjectId}'
      AND ReportCardId='${annualVersion1}';`)), 69, 'original second-subject annual snapshot retained');
    const permissionPath = `/schools/${schoolIds[0]}/teachers/${schoolTeacherId}/subscription-permissions`;
    assert.equal((await postForm(teacher, assignmentRoot, { Operation: 'draft', Title: `Final ${tag} permission draft`,
      Instructions: 'Preserve this draft', Deadline: '2027-06-01T12:00', SectionIds: sectionId,
      MaximumScore: '100' })).status(), 302, 'second assignment draft');
    const permissionDraftId = sql(`SELECT Id FROM dbo.EducationalAssignments WHERE ChannelId='${schoolChannelId}'
      AND Title=N'Final ${tag} permission draft';`);
    const permissionVersion = () => sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2)
      FROM dbo.SchoolTeacherSubscriptionPermissions WHERE SchoolTeacherId='${schoolTeacherId}';`) || 'none';
    const savePermissions = enabled => postForm(school, permissionPath,
      { Version: permissionVersion(), Confirmed: 'true', Publishing: 'true', Assignments: String(enabled),
        LessonPublishing: 'true', Planning: 'true', Labs: 'true', Classes: 'true', BasicReports: 'true',
        AdvancedReports: 'true', Productivity: 'true' });
    assert.equal((await savePermissions(false)).status(), 302, 'manager disables assignment publication');
    const draftVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2)
      FROM dbo.EducationalAssignments WHERE Id='${permissionDraftId}';`);
    assert.equal((await postForm(teacher, `${assignmentRoot}/${permissionDraftId}`,
      { Operation: 'publish', Version: draftVersion })).status(), 403, 'school permission blocks publication');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.SubscriptionUsageEvents WHERE ResourceKind='Assignment'
      AND ResourceId='${permissionDraftId}';`), '0', 'denied publication does not consume quota');
    assert.equal((await teacher.get(`${assignmentRoot}/${worksheetId}`)).status(), 200,
      'existing published assignment retained after permission change');
    assert.equal((await savePermissions(true)).status(), 302, 'manager restores assignment publication');
    assert.equal((await postForm(teacher, `${assignmentRoot}/${permissionDraftId}`,
      { Operation: 'publish', Version: draftVersion })).status(), 302, 'restored permission publishes draft');
    const shareVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.LessonPlanShares WHERE Id='${shareId}';`);
    assert.equal((await postForm(teacher, `/lesson-planner/${planId}/shares/${shareId}/revoke`,
      { version: shareVersion, confirmed: 'true' }, `/lesson-planner/${planId}`)).status(), 302, 'plan share revoked');
    assert.equal((await enrolled.get(`/lesson-planner/shared/${shareId}`)).status(), 404, 'revoked student access');
    assert.equal((await enrolled.get(`/lesson-planner/shared/${shareId}/resources/${resourceId}`)).status(), 404,
      'revoked resource access');
    assert.equal((await postForm(teacher, `/lesson-planner/${planId}/resources/${resourceId}/delete`,
      { confirmed: 'true' }, `/lesson-planner/${planId}`)).status(), 302, 'remove small resource for aggregate boundary');
    const imageAtOneMiB = Buffer.concat([onePixel.subarray(0, -8),
      Buffer.alloc(1024 * 1024 - onePixel.length), onePixel.subarray(-8)]);
    const uploadAggregate = extra => teacher.post(`/lesson-planner/${planId}/resources`, { multipart: {
      files: { name: 'aggregate.png', mimeType: 'image/png', buffer: Buffer.concat([imageAtOneMiB.subarray(0, -8),
        Buffer.alloc(extra), imageAtOneMiB.subarray(-8)]) }, __RequestVerificationToken: previewToken }, maxRedirects: 0 });
    assert.equal((await uploadAggregate(1)).status(), 400, '16 MiB plus one byte rejected with only four files');
    assert.equal((await uploadAggregate(0)).status(), 302, 'exact 16 MiB accepted with four files');
    assert.equal(sql(`SELECT SUM(Size) FROM dbo.LessonPlanResources WHERE LessonPlanId='${planId}';`),
      String(16 * 1024 * 1024), 'persisted resources total exactly 16 MiB');
    const channelName = `Final ${tag} Channel`;
    assert.equal((await postForm(teacher, '/channel-workspace/independent',
      { name: channelName, description: 'Final verification', subjectId: subjects, privateChannel: 'false' },
      '/channel-workspace')).status(), 302, 'independent channel create');
    const channelId = sql(`SELECT Id FROM dbo.Channels WHERE OwnerUserId='${teacherId}' AND NameEn=N'${channelName}';`);
    assert.equal((await postForm(student, `/channel-workspace/${channelId}/join`, {},
      `/channel-workspace/${channelId}/join`)).status(), 302, 'student channel join');
    assert.equal((await student.get(`/channel-workspace/${channelId}`)).status(), 200, 'member channel view');
    assert.equal((await postForm(teacher, `/channel-workspace/${channelId}/posts`,
      { kind: 'Lesson', title: `Final ${tag} Lesson`, body: 'Forces explanation' },
      `/channel-workspace/${channelId}`)).status(), 302, 'lesson publication');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.SubscriptionUsageEvents WHERE ResourceKind='Lesson' AND ResourceId IN
      (SELECT Id FROM dbo.ChannelPosts WHERE ChannelId='${channelId}' AND Kind='Lesson');`), '1', 'one lesson usage event');
    const secondEmail = `final-${tag}-requester@example.test`;
    const secondIssue = await postForm(school, roster + '/issue',
      { Name: `Final ${tag} Requester`, Email: secondEmail, GradeId: gradeId, SectionId: sectionId, Confirmed: 'true' }, roster);
    assert.equal(secondIssue.status(), 200, 'second enrolled student');
    const secondPassword = (await secondIssue.text()).match(/id="issued-password"[^>]*value="([^"]+)"/)?.[1];
    assert.ok(secondPassword);
    const requester = await session();
    assert.equal((await postForm(requester, '/login', { Email: secondEmail, Password: secondPassword })).status(), 302);
    assert.equal((await postForm(requester, '/account/change-password', { CurrentPassword: secondPassword,
      NewPassword: password, ConfirmPassword: password })).status(), 302);
    // Book Exchange business rules: books for sale, free loan or free gift, a governorate, a grade
    // and a catalog subject are required, and the owner's phone number stays hidden until the owner accepts a request.
    // A title or description may not contain a phone-like run of digits, so the random tag is written with letters here.
    const letters = tag.replace(/\d/g, digit => 'ghijklmnop'[digit]);
    const listingTitle = `Final ${letters} Book`;
    const ownerPhone = '0791234567', requesterPhone = '0797654321';
    const listingFields = { schoolId: schoolIds[0], type: 'donate', category: 'book', condition: 'good', title: listingTitle,
      description: 'Physics book', governorate: 'Amman', gradeLevel: '9', catalogSubjectId: subjects, contact: ownerPhone,
      contactConsent: 'true', quantity: '1' };
    for (const [label, change] of [['trade', { type: 'exchange' }], ['unpriced sale', { type: 'sale' }], ['loan without terms', { type: 'lend' }], ['price', { price: '5' }],
      ['loan days', { loanDays: '7' }], ['return terms', { returnTerms: 'Return it' }], ['not a book', { category: 'toy' }],
      ['no governorate', { governorate: '' }], ['no grade', { gradeLevel: '' }], ['no subject', { catalogSubjectId: '' }],
      ['phone in title', { title: 'Call 0791234567' }], ['contact without consent', { contactConsent: 'false' }]])
      assert.equal((await postForm(enrolled, '/exchange', { ...listingFields, ...change }, '/exchange/new')).status(), 400,
        'Exchange refuses: ' + label);
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.ExchangeListings WHERE Title LIKE N'Final ${letters}%';`), '0', 'refused listings are not stored');
    assert.equal((await postForm(enrolled, '/exchange', listingFields, '/exchange/new')).status(), 302, 'Exchange donation listing');
    const listingId = sql(`SELECT Id FROM dbo.ExchangeListings WHERE Title=N'${listingTitle}';`);
    assert.equal((await postForm(enrolled, `/exchange/${listingId}/requests`,
      { contact: requesterPhone, message: 'Mine', consent: 'true' }, `/exchange/${listingId}`)).status(), 404, 'owner cannot request own listing');
    assert.equal((await postForm(requester, `/exchange/${listingId}/requests`,
      { contact: requesterPhone, consent: 'false' }, `/exchange/${listingId}`)).status(), 400, 'request needs consent');
    assert.equal((await postForm(requester, `/exchange/${listingId}/requests`,
      { contact: requesterPhone, message: 'Interested', consent: 'true' }, `/exchange/${listingId}`)).status(), 302, 'Exchange request');
    assert.equal((await postForm(requester, `/exchange/${listingId}/requests`,
      { contact: requesterPhone, message: 'Again', consent: 'true' }, `/exchange/${listingId}`)).status(), 409, 'duplicate request rejected');
    assert.ok(!(await (await requester.get(`/exchange/${listingId}`)).text()).includes(ownerPhone),
      'owner phone hidden before acceptance');
    const thirdEmail = `final-${tag}-third-requester@example.test`;
    const thirdIssue = await postForm(school, roster + '/issue',
      { Name: `Final ${tag} Third`, Email: thirdEmail, GradeId: gradeId, SectionId: sectionId, Confirmed: 'true' }, roster);
    assert.equal(thirdIssue.status(), 200);
    const thirdPassword = (await thirdIssue.text()).match(/id="issued-password"[^>]*value="([^"]+)"/)?.[1];
    const thirdRequester = await session();
    assert.equal((await postForm(thirdRequester, '/login', { Email: thirdEmail, Password: thirdPassword })).status(), 302);
    assert.equal((await postForm(thirdRequester, '/account/change-password', { CurrentPassword: thirdPassword,
      NewPassword: password, ConfirmPassword: password })).status(), 302);
    assert.equal((await postForm(thirdRequester, `/exchange/${listingId}/requests`,
      { contact: requesterPhone, message: 'Also interested', consent: 'true' }, `/exchange/${listingId}`)).status(), 302);
    const requestId = sql(`SELECT Id FROM dbo.ExchangeRequests WHERE ListingId='${listingId}';`);
    const requestVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.ExchangeRequests WHERE Id='${requestId}';`);
    const otherRequestId = sql(`SELECT TOP (1) Id FROM dbo.ExchangeRequests WHERE ListingId='${listingId}' AND Id<>'${requestId}';`);
    const otherRequestVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.ExchangeRequests WHERE Id='${otherRequestId}';`);
    const decisions = await Promise.all([[requestId, requestVersion], [otherRequestId, otherRequestVersion]]
      .map(([id, version]) => postForm(enrolled, `/exchange/${listingId}/requests/${id}/decision`,
        { decision: 'Accepted', version }, '/exchange')));
    const decisionStatuses = decisions.map(response => response.status());
    assert.equal(decisionStatuses.filter(status => status === 302).length, 1, 'one acceptance at quantity one');
    assert.ok(decisionStatuses.every(status => [302, 404, 409].includes(status)),
      'other concurrent decision denied after listing closes');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.ExchangeRequests WHERE ListingId='${listingId}' AND Status='Accepted';`),
      '1', 'Exchange capacity preserved under concurrent decisions');
    // Only the accepted requester learns the owner's phone number.
    const acceptedEmail = sql(`SELECT u.Email FROM dbo.ExchangeRequests r JOIN dbo.AspNetUsers u ON u.Id=r.RequesterId
      WHERE r.ListingId='${listingId}' AND r.Status='Accepted';`);
    const [acceptedCtx, otherCtx] = acceptedEmail === secondEmail ? [requester, thirdRequester] : [thirdRequester, requester];
    assert.ok((await (await acceptedCtx.get(`/exchange/${listingId}`)).text()).includes(ownerPhone), 'accepted requester sees the owner phone');
    assert.ok(!(await (await otherCtx.get(`/exchange/${listingId}`)).text()).includes(ownerPhone), 'other requester does not see the owner phone');
    const jobRoot = `/schools/${schoolIds[0]}/opportunities`, jobTitle = `Final ${tag} Physics Teacher`;
    assert.equal((await postForm(school, jobRoot + '/create', { Operation: 'save', SubjectId: subjects,
      Title: jobTitle, Location: 'Amman', Employment: 'FullTime', Experience: '2' },
    jobRoot + '/create')).status(), 302, 'recruitment draft');
    const jobId = sql(`SELECT Id FROM dbo.Opportunities WHERE Title=N'${jobTitle}';`);
    const jobVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.Opportunities WHERE Id='${jobId}';`);
    assert.equal((await postForm(school, `${jobRoot}/${jobId}`, { Operation: 'publish', Version: jobVersion },
      `${jobRoot}/${jobId}`)).status(), 302, 'job publication');
    assert.equal((await postForm(teacher, `/jobs/${jobId}/apply`,
      { Consent: 'true', Message: 'Final verification' }, `/jobs/jobs.html?id=${jobId}`)).status(), 302, 'teacher application');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.Applications WHERE OpportunityId='${jobId}';`), '1');
    const managerId = sql(`SELECT Id FROM dbo.AspNetUsers WHERE Email=N'${accounts[2].email}';`);
    const managerNotificationId = sql(`SELECT TOP (1) Id FROM dbo.Notifications WHERE RecipientId='${managerId}' ORDER BY CreatedAt DESC;`);
    assert.ok(/^[0-9a-f-]{36}$/i.test(managerNotificationId), 'manager application notification generated');
    assert.equal((await postForm(student, `/notifications/${managerNotificationId}/read`, {},
      '/notifications/notifications.html')).status(), 404, 'other user notification denied');
    assert.equal((await postForm(school, `/notifications/${managerNotificationId}/read`, {},
      '/notifications/notifications.html')).status(), 302, 'recipient notification read');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.Notifications WHERE Id='${managerNotificationId}' AND ReadAt IS NOT NULL;`), '1');
    assert.equal((await school.get(`/schools/${schoolIds[0]}/academic-years`)).status(), 200, 'own school years');
    assert.equal((await school.get(`/schools/${schoolIds[1]}/academic-years`)).status(), 302, 'cross-school years denied');
    const studentPage = await student.get(dashboard);
    assert.equal(studentPage.status(), 200, 'authenticated student dashboard: ' + (await studentPage.text()).slice(0, 300));
    const html = await studentPage.text();
    // The student home is the redesigned search-first page: a greeting, one search form and three shortcut tiles.
    for (const marker of ['id="sd-title"', 'id="student-search-form"', 'class="sd-tiles"', 'href="/lessons/lessons.html"',
      'href="/channels/channels.html"', 'href="/lab/lab.html"'])
      assert.ok(html.includes(marker), 'student home contains ' + marker);
    assert.ok(!html.includes('/shared/auth.js') && !html.includes('/shared/subscriptions.js'), 'no legacy authority scripts');
    // The fixed-answer Forces quiz is retired (Orbit:LegacyForcesQuiz:Enabled is off): its pages and endpoint answer 404.
    for (const retired of ['/quiz/quiz.html', '/result/result.html']) assert.equal((await student.get(retired)).status(), 404, retired + ' retired');
    const practicePage = await student.get('/practice/practice.html'); assert.equal(practicePage.status(), 200);
    const learningToken = (await practicePage.text()).match(/name="orbit-learning-token" content="([^"]+)"/)?.[1];
    assert.ok(learningToken, 'learning antiforgery token');
    const learningPost = (path, body, token = learningToken) => student.post('/api/student-learning/' + path, {
      data: body, headers: { RequestVerificationToken: token, 'Content-Type': 'application/json' }, maxRedirects: 0 });
    assert.equal((await student.get('/api/student-learning/summary')).status(), 200);
    assert.equal((await learningPost('quiz', { Answers: [0, 1, 0] }, '')).status(), 400, 'quiz antiforgery');
    assert.equal((await learningPost('quiz', { Answers: [0, 1, 0] })).status(), 404, 'legacy quiz endpoint retired');
    assert.equal((await learningPost('practice', { Kind: 'practice', Answer: 5 })).status(), 200);
    assert.equal((await learningPost('forces-lab', { Mass: 2, Force: 10 })).status(), 200);
    assert.equal((await learningPost('topics/forces-secondary', { Understood: true, Question: 0, Answer: 10 })).status(), 200);
    const summary = await (await student.get('/api/student-learning/summary')).json();
    assert.equal(summary.quiz, null); assert.equal(summary.xp, 85, 'XP from practice, lab and topics (no quiz)');
    assert.ok(summary.topics['forces-secondary'].understood, 'server progress persisted');
    const secondDevice = await session();
    assert.equal((await postForm(secondDevice, '/login',
      { Email: accounts[0].email, Password: password })).status(), 302, 'second-device login');
    const secondSummary = await (await secondDevice.get('/api/student-learning/summary')).json();
    assert.equal(secondSummary.xp, 85, 'XP survives a new authenticated session');
    assert.ok(secondSummary.topics['forces-secondary'].understood, 'progress survives a new authenticated session');
    assert.equal((await postForm(secondDevice, '/logout', {}, '/account')).status(), 302, 'second-device logout');
    assert.equal((await secondDevice.get('/api/student-learning/summary')).status(), 401,
      'logged-out learning summary denied');
    assert.equal((await postForm(secondDevice, '/login',
      { Email: accounts[0].email, Password: password })).status(), 302, 'second-device login again');
    assert.equal((await (await secondDevice.get('/api/student-learning/summary')).json()).xp, 85,
      'XP survives logout and login');
    assert.equal((await student.get(dashboard)).status(), 200, 'dashboard with persisted learning');
    for (const ctx of [teacher, school]) assert.equal((await ctx.get(dashboard)).status(), 302, 'non-student denied dashboard');
    for (const path of ['/teacher-dashboard/teacher-dashboard.html', '/school-dashboard/school-dashboard.html',
      '/lessons/lessons.html', '/notifications/notifications.html']) {
      const ctx = path.startsWith('/teacher') ? teacher : path.startsWith('/school') ? school : student;
      const response = await ctx.get(path); assert.equal(response.status(), 200, path);
    }
    for (const [ctx, paths] of [[student, ['/channel-workspace', '/school-channels',
      '/student/exam-results']], [teacher, ['/teacher-studio/teacher-studio.html', '/lesson-planner/templates',
      '/channel-workspace']], [school, [`/schools/${schoolIds[0]}/exam-grades`, `/schools/${schoolIds[0]}/academic-years`]]]) {
      for (const path of paths) assert.equal((await ctx.get(path)).status(), 200, 'module route ' + path);
    }
    assert.equal((await school.get(`/schools/${schoolIds[0]}/access`)).status(), 204, 'school access probe');
    // Exchange is open to any active student, but a listing that belongs to a school is visible only to that school's enrolled students.
    for (const path of ['/exchange', '/exchange/new'])
      assert.equal((await student.get(path)).status(), 200, 'unenrolled student can open Exchange ' + path);
    assert.ok(!(await (await student.get('/exchange')).text()).includes(listingTitle), 'school listing hidden from an unenrolled student');
    assert.equal((await student.get(`/exchange/${listingId}`)).status(), 404, 'school listing details denied to an unenrolled student');
    assert.equal((await postForm(student, `/exchange/${listingId}/requests`,
      { contact: requesterPhone, message: 'Outsider', consent: 'true' }, '/exchange/new')).status(), 404, 'unenrolled student cannot request a school listing');
    assert.ok([302, 403].includes((await teacher.get('/exchange')).status()), 'Exchange is for students only');
    for (const [role, ctx, path] of [['student', student, dashboard],
      ['teacher', teacher, '/teacher-dashboard/teacher-dashboard.html'],
      ['school', school, '/school-dashboard/school-dashboard.html'], ['admin', admin, '/admin']])
      for (const width of [1440, 390]) {
        const context = await browser.newContext({ viewport: { width, height: 850 }, ignoreHTTPSErrors: true });
        await context.addCookies((await ctx.storageState()).cookies);
        const page = await context.newPage(); const errors = [];
        page.on('pageerror', error => errors.push(error.message));
        await page.goto(baseURL + path);
        assert.ok(await page.locator('h1').count() >= 1, `${role} dashboard heading at ${width}`);
        assert.equal(await page.locator('html').getAttribute('dir'), 'rtl', `${role} RTL`);
        assert.ok((await page.evaluate(() => document.documentElement.scrollWidth)) <= width + 2,
          `${role} horizontal overflow at ${width}`);
        assert.deepEqual(errors, [], `${role} browser errors at ${width}`);
        if (width === 1440) {
          const navLinks = [...new Set(await page.locator('nav a[href]').evaluateAll(anchors =>
            anchors.map(anchor => anchor.getAttribute('href')).filter(href => href?.startsWith('/') && !href.startsWith('//'))))];
          assert.ok(navLinks.length > 0, `${role} navigation present`);
          for (const href of navLinks) {
            const target = await context.request.get(baseURL + href, { maxRedirects: 0 });
            assert.ok(target.status() !== 404 && target.status() < 500,
              `${role} broken navigation ${href}: ${target.status()}`);
          }
          const unlabelled = await page.locator('main input:not([type="hidden"]):not([aria-label]):not([aria-labelledby])')
            .evaluateAll(inputs => inputs.filter(input => !input.labels?.length).length);
          assert.equal(unlabelled, 0, `${role} main form inputs have accessible labels`);
        }
        await context.close();
      }
    if (process.env.ORBIT_SKIP_A11Y !== '1') {
      // The full crawl (Arabic, account theme) plus smaller crawls of the main pages in the other language and theme combinations.
      const sessions = { student, teacher, school, admin };
      const audits = [await auditAccessibility(browser, baseURL, sessions, schoolIds[0])];
      for (const variant of [{ culture: 'en', theme: 'light', label: 'en-light' }, { culture: 'ar', theme: 'dark', label: 'ar-dark' },
        { culture: 'en', theme: 'dark', label: 'en-dark' }])
        audits.push(await auditAccessibility(browser, baseURL, sessions, schoolIds[0], { ...variant, maxPages: 60, maxDepth: 1 }));
      for (const audit of audits)
        assert.deepEqual({ variant: audit.variant, violations: audit.violationCount, failures: audit.failures },
          { variant: audit.variant, violations: 0, failures: [] }, 'accessibility crawl is clean: ' + audit.variant);
    }
    sql(`UPDATE dbo.Subscriptions SET ProActivatedAt=DATEADD(day,-3,SYSUTCDATETIME()),
      ProExpiresAt=DATEADD(day,-2,SYSUTCDATETIME()) WHERE SchoolId='${schoolIds[0]}' AND PlanId='school-pro';`);
    async function checkSchoolPlan(premium) {
      // Inspect only the current plan. Both tiers also appear in the comparison table.
      for (const [ctx, route, pattern] of [
        [school, 'subscription', /id="plan-current"[^<]*<\/span>\s*<strong><bdi>([^<]+)/],
        [teacher, 'teacher-subscription', /class="o-badge brand"><bdi>([^<]+)/]
      ]) {
        for (const language of ['ar', 'en']) {
          const state = await ctx.storageState();
          state.cookies = state.cookies.filter(cookie => cookie.name !== '.AspNetCore.Culture');
          state.cookies.push({ name: '.AspNetCore.Culture', value: 'c%3D' + language + '%7Cuic%3D' + language,
            domain: 'localhost', path: '/', expires: -1, httpOnly: false, secure: true, sameSite: 'Lax' });
          const localized = await request.newContext({ baseURL, storageState: state, ignoreHTTPSErrors: true, maxRedirects: 0 });
          try {
            const response = await localized.get('/schools/' + schoolIds[0] + '/' + route);
            assert.equal(response.status(), 200);
            const label = (await response.text()).match(pattern)?.[1].replace(/&#x([0-9a-f]+);/gi, (_, hex) => String.fromCodePoint(parseInt(hex, 16)));
            const expected = premium ? ['مدرسة مميزة', 'School Premium'] : ['مدرسة مجانية', 'Free School'];
            assert.equal(label, expected[language === 'ar' ? 0 : 1], route + ' current plan ' + language);
          } finally { await localized.dispose(); }
        }
      }
    }
    await checkSchoolPlan(false);
    assert.equal((await enrolled.get(`${assignmentRoot}/${worksheetId}`)).status(), 200,
      'published assignment retained after school expiration');
    const schoolSubscriptionVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2)
      FROM dbo.Subscriptions WHERE SchoolId='${schoolIds[0]}';`);
    assert.equal((await postForm(admin, `/admin/subscriptions/school/${schoolIds[0]}/activate`,
      { duration: 'ThirtyDays', reason: 'Final verification renewal', version: schoolSubscriptionVersion,
        confirmed: 'true' })).status(), 302, 'manual school Pro reactivation');
    await checkSchoolPlan(true);
    const planVersionForExpiry = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2)
      FROM dbo.LessonPlans WHERE Id='${planId}';`);
    sql(`UPDATE dbo.Subscriptions SET ProActivatedAt=DATEADD(day,-3,SYSUTCDATETIME()),
      ProExpiresAt=DATEADD(day,-2,SYSUTCDATETIME()) WHERE TeacherUserId='${teacherId}' AND PlanId='teacher-pro';`);
    const expiredDuplicate = await postForm(teacher, `/lesson-planner/${planId}/duplicate`,
      { version: planVersionForExpiry }, `/lesson-planner/${planId}`);
    assert.equal(expiredDuplicate.status(), 302, 'expired teacher Pro denial redirect');
    assert.match(expiredDuplicate.headers().location, /access-denied/, 'expired teacher Pro cannot duplicate');
    assert.equal((await teacher.get(`/lesson-planner/${planId}`)).status(), 200,
      'expired teacher retains existing plan');
    const downgrade = `/admin/subscriptions/teacher/${teacherId}/downgrade`;
    const subscriptionVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.Subscriptions WHERE TeacherUserId='${teacherId}';`);
    assert.equal((await postForm(admin, downgrade, { reason: 'Final verification downgrade',
      version: subscriptionVersion, confirmed: 'true' })).status(), 302, 'manual downgrade');
    assert.equal((await teacher.get(`/lesson-planner/${planId}`)).status(), 200, 'historical plan retained');
    // Owner decision 2026-12-18: lesson publication has NO commercial monthly cap on any plan. The former Free cap was 3,
    // so lessons 4 and 5 (published as a downgraded Free teacher) must now succeed and be recorded.
    for (let index = 2; index <= 5; index++)
      assert.equal((await postForm(teacher, `/channel-workspace/${channelId}/posts`,
        { kind: 'Lesson', title: `Free lesson ${index}`, body: 'No commercial lesson cap' },
        `/channel-workspace/${channelId}`)).status(), 302, 'Free lesson published (beyond the former cap of 3 from lesson 4)');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.SubscriptionUsageEvents WHERE ResourceKind='Lesson' AND ActorUserId='${teacherId}';`), '5');
    const expiry = '2026-12-20T00:00:00.0000000+00:00';
    const beforeExpiry = '2026-12-19T23:59:59.9999999+00:00';
    const afterExpiry = '2026-12-20T00:00:00.0000001+00:00';
    sql(`UPDATE dbo.Subscriptions SET PlanId='teacher-pro', ProActivatedAt='2026-12-01T00:00:00+00:00',
      ProExpiresAt='${expiry}' WHERE TeacherUserId='${teacherId}';`);
    const boundaryLesson = (label, instant) => postForm(teacher, `/channel-workspace/${channelId}/posts`,
      { kind: 'Lesson', title: `Boundary ${label}`, body: 'Controlled publication instant' },
      `/channel-workspace/${channelId}`, { 'X-Orbit-Verification-UtcNow': instant });
    assert.equal((await boundaryLesson('before', beforeExpiry)).status(), 302,
      'Pro publication succeeds one tick before expiration');
    assert.equal((await boundaryLesson('exact', expiry)).status(), 302,
      'lesson publication still allowed at exact expiration (no commercial lesson cap on Free)');
    assert.equal((await boundaryLesson('after', afterExpiry)).status(), 302,
      'lesson publication still allowed one tick after expiration (no commercial lesson cap on Free)');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.SubscriptionUsageEvents WHERE ResourceKind='Lesson' AND ActorUserId='${teacherId}';`),
      '8', 'every allowed boundary publication records exactly one usage event');
    const boundaryVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2)
      FROM dbo.Subscriptions WHERE TeacherUserId='${teacherId}';`);
    assert.equal((await postForm(admin, `/admin/subscriptions/teacher/${teacherId}/activate`,
      { duration: 'ThirtyDays', reason: 'Boundary renewal', version: boundaryVersion,
        confirmed: 'true' })).status(), 302, 'teacher Pro renewal');
    assert.equal((await boundaryLesson('renewed', afterExpiry)).status(), 302,
      'renewed Pro permits publication one tick after old expiration');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.SubscriptionUsageEvents WHERE ResourceKind='Lesson' AND ActorUserId='${teacherId}';`),
      '9', 'renewed publication records exactly one event');
    const renewalStart = '2026-12-21T00:00:00.0000000+00:00';
    sql(`UPDATE dbo.Subscriptions SET ProActivatedAt='${renewalStart}',
      ProExpiresAt='2027-01-20T00:00:00+00:00' WHERE TeacherUserId='${teacherId}';`);
    assert.equal((await boundaryLesson('renewal-before', '2026-12-20T23:59:59.9999999+00:00')).status(), 302,
      'lesson publication allowed one tick before renewal start (no commercial lesson cap on Free)');
    assert.equal((await boundaryLesson('renewal-exact', renewalStart)).status(), 302,
      'Pro applies at exact renewal start');
    assert.equal((await boundaryLesson('renewal-after', '2026-12-21T00:00:00.0000001+00:00')).status(), 302,
      'Pro applies one tick after renewal start');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.SubscriptionUsageEvents WHERE ResourceKind='Lesson' AND ActorUserId='${teacherId}';`),
      '12', 'renewal boundary records every allowed publication');
    const studentId = sql(`SELECT Id FROM dbo.AspNetUsers WHERE Email=N'${accounts[0].email}';`);
    const studentVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.AspNetUsers WHERE Id='${studentId}';`);
    const profileVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.UserProfiles WHERE UserId='${studentId}';`);
    const editPath = `/admin/users/${studentId}/edit`;
    assert.equal((await postForm(admin, editPath, { Id: studentId, Name: `Final ${tag} Edited`,
      Contact: 'Fixture contact', Location: 'Amman', Version: studentVersion, ProfileVersion: profileVersion })).status(),
    302, 'admin profile edit');
    assert.equal((await postForm(admin, editPath, { Id: studentId, Name: 'Stale edit',
      Version: studentVersion, ProfileVersion: profileVersion })).status(), 409, 'stale profile rejected');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.AdminAccountAudits WHERE TargetId='${studentId}' AND Action='ProfileEdit';`), '1');
    sql(`UPDATE dbo.AspNetUsers SET DisplayName=N'=SUM(1,1)' WHERE Id='${studentId}';`);
    const accountsCsv = await admin.get('/admin/users/export.csv');
    assert.equal(accountsCsv.status(), 200, 'admin account CSV');
    assert.ok((await accountsCsv.text()).includes('"\'=SUM(1,1)"'), 'formula-like name escaped in CSV');
    assert.notEqual((await student.get('/admin/users/export.csv')).status(), 200,
      'non-admin account CSV denied');
    sql(`UPDATE dbo.AspNetUsers SET DisplayName=N'Quote'+NCHAR(34)+N' first'+NCHAR(10)+N'second' WHERE Id='${studentId}';`);
    const quotedCsv = await (await admin.get('/admin/users/export.csv')).text();
    assert.ok(quotedCsv.includes('"Quote"" first second"'), 'CSV quotes doubled and multiline input safely normalized');
    const archiveVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.AspNetUsers WHERE Id='${studentId}';`);
    const archiveToken = (await (await admin.get(`/admin/users/${studentId}/confirm?operation=Archive`)).text())
      .match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)?.[1];
    assert.ok(archiveToken, 'archive antiforgery token');
    assert.equal((await postForm(admin, `/admin/users/${studentId}/status`, { operation: 'Archive',
      version: archiveVersion, confirmed: 'true', reason: 'Wrong confirmation',
      confirmationEmail: 'wrong@example.test' }, `/admin/users/${studentId}/confirm?operation=Archive`)).status(), 400,
    'archive requires exact email');
    assert.equal((await postForm(admin, `/admin/users/${studentId}/status`, { operation: 'Archive',
      version: archiveVersion, confirmed: 'true', reason: 'Final verification archive',
      confirmationEmail: accounts[0].email }, `/admin/users/${studentId}/confirm?operation=Archive`)).status(), 302, 'admin archive');
    assert.equal(sql(`SELECT AccountStatus FROM dbo.AspNetUsers WHERE Id='${studentId}';`), 'Archived');
    assert.equal((await admin.post(`/admin/users/${studentId}/status`, { form: { operation: 'Archive',
      version: archiveVersion, confirmed: 'true', reason: 'Repeated archive',
      confirmationEmail: accounts[0].email, __RequestVerificationToken: archiveToken }, maxRedirects: 0 })).status(), 409,
    'repeated archive rejected');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.StudentQuizAttempts WHERE UserId='${studentId}';`), '2', 'learning history retained');
    assert.equal((await student.get(dashboard)).status(), 302, 'archived session denied');
    const archivedLogin = await session();
    assert.equal((await postForm(archivedLogin, '/login',
      { Email: accounts[0].email, Password: password })).status(), 200, 'archived account cannot sign in');
    const secondSchoolUserId = sql(`SELECT Id FROM dbo.AspNetUsers WHERE Email=N'${accounts[3].email}';`);
    const secondSchoolVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2)
      FROM dbo.AspNetUsers WHERE Id='${secondSchoolUserId}';`);
    assert.equal((await postForm(admin, `/admin/users/${secondSchoolUserId}/status`,
      { operation: 'Suspend', version: secondSchoolVersion, confirmed: 'true', reason: 'Archive transition fixture' },
      `/admin/users/${secondSchoolUserId}/confirm?operation=Suspend`)).status(), 302,
      'second school account suspended');
    assert.equal((await postForm(admin, `/admin/users/${secondSchoolUserId}/status`,
      { operation: 'Archive', version: secondSchoolVersion, confirmed: 'true', reason: 'Stale decision',
        confirmationEmail: accounts[3].email },
      `/admin/users/${secondSchoolUserId}/confirm?operation=Archive`)).status(), 409,
      'stale archive version rejected');
    const suspendedVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2)
      FROM dbo.AspNetUsers WHERE Id='${secondSchoolUserId}';`);
    assert.equal((await postForm(admin, `/admin/users/${secondSchoolUserId}/status`,
      { operation: 'Archive', version: suspendedVersion, confirmed: 'true', reason: 'Suspended archive',
        confirmationEmail: accounts[3].email },
      `/admin/users/${secondSchoolUserId}/confirm?operation=Archive`)).status(), 302,
      'Suspended-to-Archived transition');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.AdminAccountAudits WHERE TargetId='${secondSchoolUserId}'
      AND Action='Archive' AND PreviousStatus='Suspended' AND NewStatus='Archived';`), '1',
      'suspended archive audit preserved');
    const adminId = sql(`SELECT Id FROM dbo.AspNetUsers WHERE Email=N'${adminEmail}';`);
    const secondAdminId = sql(`SELECT Id FROM dbo.AspNetUsers WHERE Email=N'${secondAdminEmail}';`);
    const adminVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2)
      FROM dbo.AspNetUsers WHERE Id='${adminId}';`);
    const secondAdminVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2)
      FROM dbo.AspNetUsers WHERE Id='${secondAdminId}';`);
    const adminToken = (await (await admin.get(`/admin/users/${secondAdminId}/confirm?operation=Archive`)).text())
      .match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)?.[1];
    assert.ok(adminToken, 'admin archive antiforgery token');
    const selfArchive = await admin.post(`/admin/users/${adminId}/status`, { form: { operation: 'Archive',
      version: adminVersion, confirmed: 'true', confirmationEmail: adminEmail,
      __RequestVerificationToken: adminToken }, maxRedirects: 0 });
    assert.notEqual(selfArchive.status(), 200, 'self-archive denied');
    assert.equal(sql(`SELECT AccountStatus FROM dbo.AspNetUsers WHERE Id='${adminId}';`), 'Active',
      'self-archive does not change account');
    sql(`UPDATE dbo.AspNetUsers SET AccountStatus='Suspended' WHERE AccountStatus='Active'
      AND Id NOT IN ('${adminId}','${secondAdminId}') AND Id IN
      (SELECT ur.UserId FROM dbo.AspNetUserRoles ur JOIN dbo.AspNetRoles r ON r.Id=ur.RoleId
        WHERE r.NormalizedName='ADMIN');`);
    assert.equal(sql(`SELECT COUNT(DISTINCT u.Id) FROM dbo.AspNetUsers u JOIN dbo.AspNetUserRoles ur ON ur.UserId=u.Id
      JOIN dbo.AspNetRoles r ON r.Id=ur.RoleId WHERE u.AccountStatus='Active' AND r.NormalizedName='ADMIN';`),
      '2', 'two active isolated admins before mutual decision');
    const secondAdminToken = (await (await secondAdmin.get(`/admin/users/${adminId}/confirm?operation=Archive`)).text())
      .match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)?.[1];
    assert.ok(secondAdminToken, 'second admin archive antiforgery token');
    await Promise.all([
      admin.post(`/admin/users/${secondAdminId}/status`, { form: { operation: 'Archive',
        version: secondAdminVersion, confirmed: 'true', confirmationEmail: secondAdminEmail,
        __RequestVerificationToken: adminToken }, maxRedirects: 0 }),
      secondAdmin.post(`/admin/users/${adminId}/status`, { form: { operation: 'Archive',
        version: adminVersion, confirmed: 'true', confirmationEmail: adminEmail,
        __RequestVerificationToken: secondAdminToken }, maxRedirects: 0 })
    ]);
    assert.equal(sql(`SELECT COUNT(DISTINCT u.Id) FROM dbo.AspNetUsers u JOIN dbo.AspNetUserRoles ur ON ur.UserId=u.Id
      JOIN dbo.AspNetRoles r ON r.Id=ur.RoleId WHERE u.AccountStatus='Active' AND r.NormalizedName='ADMIN';`),
      '1', 'concurrent mutual archives preserve one active admin');
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.AdminAccountAudits WHERE Action='Archive'
      AND TargetId IN ('${adminId}','${secondAdminId}');`), '1', 'only one mutual archive committed');
    console.log('PASS: isolated registration (4 roles + Admin), school year/enrollment, manual Pro activation/expiration/downgrade and Free quota, planner draft/template/share/revocation/private export/resource, worksheet assignment draft/concurrent publication/one quota event/submission/evaluation and school permission, two weighted exams, semester/annual cards and corrections, channel lesson publication/usage, Exchange listing/request/acceptance, recruitment draft/publish/application, duplicate request denial, dashboard, concurrent quiz/XP, admin profile edit/archive, role routes, desktop/mobile RTL and console. Fixture tag ' + tag);
  } finally {
    if (browser) await browser.close();
    for (const ctx of contexts) await ctx.dispose();
    host.kill();
  }
}
main().catch(error => { console.error(error); process.exitCode = 1; });
