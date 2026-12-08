// Teacher checks BEFORE the curriculum is published: the typed fallback, assignment matching, authorization.
const L = require('./lib.cjs');
const { sql, check, section, pick, shot } = L;

(async () => {
  const browser = await L.chromium.launch({ channel: 'msedge', headless: true });
  const nodesBefore = Number(sql("SELECT COUNT(*) FROM ai.CurriculumNodes"));

  section('School teacher, Arabic desktop: assignment fills subject and grade; no official units -> typed fallback');
  const teacher = await L.open({ browser, email: L.fixture.schoolTeacher });
  const page = teacher.page;
  await page.goto(L.base + '/teacher/lessons/create');
  await shot(page, 't01-create-initial-ar.png');
  check(await page.locator('#tl-assignment').count() === 1, 'the teaching assignment list is shown (the teacher has assignments)');
  await pick(page, 'tl-assignment', 'الصف التاسع');
  check(await page.inputValue('#tl-subject-native') === 'physics', 'choosing the assignment fills the subject (catalog subject "physics" equals the corrected curriculum code "physics")');
  check(await page.inputValue('#tl-grade-native') === L.fixture.subjectNode, 'choosing the assignment fills the grade by its numeric level (9)');
  check(await page.locator('#tl-assignment-note').isHidden(), 'no warning when the assignment matches');
  check(await page.locator('#tl-custom').isVisible() && await page.locator('#tl-custom-lesson').isVisible() && await page.locator('#tl-custom-unit').isVisible(),
    'with no official units the unit and lesson boxes appear automatically');
  check(await page.locator('#tl-unit').isHidden() && await page.locator('#tl-lesson').isHidden(), 'the empty official unit and lesson lists are hidden');
  check((await page.locator('#tl-submit').isDisabled()) === false, 'creation is not blocked by an incomplete curriculum');
  await shot(page, 't02-custom-fallback-ar.png');

  section('Client validation (the same rules as the server)');
  await page.click('#tl-submit');
  check(await page.locator('#tl-custom-lesson-error').isVisible() && page.url().includes('/teacher/lessons/create'), 'an empty custom lesson title is explained next to the field and nothing is sent');
  await shot(page, 't03-custom-validation-ar.png', false);

  section('Custom lesson from approved textbook text (scripted writer, real retrieval over the real book)');
  await page.fill('#tl-custom-unit', 'الوحدة الأولى:   القياس');
  await page.fill('#tl-custom-lesson', 'النظام الدولي للوحدات');
  await Promise.all([page.waitForURL(/\/teacher\/ai-studio\//, { timeout: 120000 }), page.click('#tl-submit')]);
  const draftUrl = page.url();
  check(/\/teacher\/ai-studio\/[0-9a-f-]{36}/.test(draftUrl), 'the custom lesson is created and opens on the lesson page');
  const badge = await page.locator('.tl-head .o-badge.warning').innerText().catch(() => '');
  check(badge.includes('درس مخصص'), 'the page labels it "Custom lesson" (not an official curriculum lesson)');
  check(await page.locator('.o-alert.warning[role=note]').innerText().then((text) => text.includes('ليس درساً رسمياً') && text.includes('الوحدة الأولى: القياس')).catch(() => false),
    'the note says it is not official and shows the unit with extra spaces cleaned');
  await shot(page, 't04-custom-draft-ar.png');
  const row = sql("SELECT LessonSource + '|' + ISNULL(UnitTitle,'') + '|' + Topic + '|' + SubjectCode + '|' + GradeCode FROM ai.TeacherStudioDrafts WHERE Id='" + draftUrl.split('/').pop() + "'");
  check(row === 'Custom|الوحدة الأولى: القياس|النظام الدولي للوحدات|physics|9', 'the private draft stores the typed titles and the curriculum identity: ' + row);
  check(Number(sql("SELECT COUNT(*) FROM ai.CurriculumNodes")) === nodesBefore, 'no curriculum node was created or changed by the teacher input');
  const draftId = draftUrl.split('/').pop();

  // The "no approved book covers this title" case needs a model that can refuse; it is checked in cx-real-model.cjs with the real model.
  await page.goto(L.base + '/teacher/lessons/create');
  await pick(page, 'tl-assignment', 'الصف التاسع');

  section('Server-side validation does not trust the page');
  const token = await page.inputValue('input[name=__RequestVerificationToken]');
  const tamper = await page.request.post(L.base + '/teacher/lessons/create', { maxRedirects: 0, form: {
    __RequestVerificationToken: token, GradeId: '00000000-0000-0000-0000-00000000ffff', CustomLessonTitle: 'درس مخصص', DurationMinutes: '45', StrategyMode: 'recommend',
    Format: 'pptx', Language: 'ar', 'Components': 'base' } });
  check(tamper.status() === 302, 'a forged grade id is answered with a redirect back to the form, not a lesson');
  await page.goto(L.base + tamper.headers().location);
  check(await page.locator('#tl-grade-error').innerText().then((text) => text.includes('اختر الصف')).catch(() => false), 'the form shows the grade message');
  const noToken = await page.request.post(L.base + '/teacher/lessons/create', { maxRedirects: 0, form: { GradeId: L.fixture.subjectNode, CustomLessonTitle: 'x' } });
  check(noToken.status() === 400, 'a request without the anti-forgery token is refused (400)');
  const tooLong = await page.request.post(L.base + '/teacher/lessons/create', { maxRedirects: 0, form: {
    __RequestVerificationToken: token, GradeId: L.fixture.subjectNode, CustomLessonTitle: 'ب'.repeat(400), DurationMinutes: '45', StrategyMode: 'recommend', Format: 'pptx', Language: 'ar', Components: 'base' } });
  check(tooLong.status() === 302 && Number(sql("SELECT ISNULL(MAX(LEN(Topic)),0) FROM ai.TeacherStudioDrafts WHERE CreatedAt >= '" + L.runStart + "'")) <= 160, 'an over-long title is cut to 160 characters by the server and never stored raw');

  section('Assignment with no curriculum for its grade (grade 8)');
  await page.goto(L.base + '/teacher/lessons/create');
  await pick(page, 'tl-assignment', 'الصف الثامن');
  check(await page.locator('#tl-assignment-note').isVisible() && (await page.locator('#tl-assignment-note').innerText()).includes('لا يوجد كتاب معتمد لهذا الصف'),
    'the teacher is told the subject exists but the curriculum has no book for grade 8');
  check(await page.inputValue('#tl-subject-native') === 'physics' && await page.inputValue('#tl-grade-native') === '', 'subject is filled and the grade is left for the teacher');
  await shot(page, 't06-assignment-subject-only-ar.png', false);

  section('Independent teacher (no school): no assignment list, single subject and grade are chosen automatically');
  const independent = await L.open({ browser, email: L.fixture.independentTeacher });
  await independent.page.goto(L.base + '/teacher/lessons/create');
  check(await independent.page.locator('#tl-assignment').count() === 0, 'the optional assignment list is absent');
  check(await independent.page.inputValue('#tl-grade-native') === L.fixture.subjectNode && await independent.page.locator('#tl-custom-lesson').isVisible(),
    'subject and grade are selected automatically and the typed fields are offered');

  section('Authorization and school isolation');
  const other = await L.open({ browser, email: L.fixture.otherTeacher });
  const stolen = await other.page.goto(L.base + '/teacher/ai-studio/' + draftId);
  check(stolen.status() === 404, 'a teacher of another school cannot open the custom draft (404)');
  await other.page.goto(L.base + '/teacher/lessons/create');
  check(await other.page.locator('#tl-assignment').count() === 0, 'a teacher of another school sees none of school A\'s assignments');
  const extractionId = sql("SELECT TOP 1 Id FROM ai.CurriculumExtractions");
  const adminPage = await other.page.goto(L.base + '/admin/ai/curriculum/extractions/' + extractionId);
  check(adminPage.status() !== 200 || !(await other.page.content()).includes('cx-editor'), 'a teacher cannot open the admin extraction review page (status ' + adminPage.status() + ')');
  const adminPost = await other.page.request.post(L.base + '/admin/ai/curriculum/extractions/' + extractionId + '/discard', { maxRedirects: 0, form: {} });
  check([302, 400, 401, 403, 404].includes(adminPost.status()) && sql("SELECT Status FROM ai.CurriculumExtractions WHERE Id='" + extractionId + "'") === 'Draft',
    'a teacher cannot discard or change the draft (status ' + adminPost.status() + ')');

  section('English, mobile and accessibility of the typed fallback');
  const english = await L.open({ browser, email: L.fixture.schoolTeacher, lang: 'en' });
  await english.page.goto(L.base + '/teacher/lessons/create');
  await pick(english.page, 'tl-assignment', 'الصف التاسع');
  await shot(english.page, 't07-custom-fallback-en.png');
  await L.axe(english.page, 'Create Lesson (English, typed fallback)');
  await L.axe(page.url().includes('create') ? page : english.page, 'Create Lesson (Arabic)');
  const mobile = await L.open({ browser, email: L.fixture.schoolTeacher, lang: 'ar', width: 390, height: 844, mobile: true });
  await mobile.page.goto(L.base + '/teacher/lessons/create');
  await pick(mobile.page, 'tl-assignment', 'الصف التاسع');
  await shot(mobile.page, 't08-custom-fallback-mobile-ar.png');
  const overflow = await mobile.page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  check(overflow <= 1, 'no horizontal scrolling on a 390 px phone (overflow ' + overflow + 'px)');
  const dark = await L.open({ browser, email: L.fixture.schoolTeacher, lang: 'ar', dark: true });
  await dark.page.goto(L.base + '/teacher/lessons/create');
  await pick(dark.page, 'tl-assignment', 'الصف التاسع');
  await shot(dark.page, 't09-custom-fallback-dark-ar.png');
  for (const context of [teacher, independent, other, english, mobile, dark])
    check(context.errors.length === 0, 'no browser console or script errors' + (context.errors.length ? ': ' + context.errors.slice(0, 3).join(' | ') : ''));

  await browser.close();
  L.finish();
})().catch((error) => { console.error('FAILED', error); process.exit(1); });
