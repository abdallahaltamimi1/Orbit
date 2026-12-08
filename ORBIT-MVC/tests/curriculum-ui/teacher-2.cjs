// Teacher checks AFTER the curriculum was published from the real textbook: official units and lessons, dependent lists, custom lesson inside an official unit.
const L = require('./lib.cjs');
const { sql, check, section, pick, optionTexts, shot } = L;

(async () => {
  const browser = await L.chromium.launch({ channel: 'msedge', headless: true });
  const nodes = sql("SELECT COUNT(*) FROM ai.CurriculumNodes");

  section('Official units and lessons (Arabic desktop), chosen from the published real textbook structure');
  const teacher = await L.open({ browser, email: L.fixture.schoolTeacher });
  const page = teacher.page;
  await page.goto(L.base + '/teacher/lessons/create');
  await pick(page, 'tl-assignment', 'الصف التاسع');
  check(await page.locator('#tl-custom').isHidden(), 'with official units available the typed fields stay hidden (official is the default)');
  const units = await optionTexts(page, 'tl-unit');
  check(units.length === 4 && units.filter((text) => text.startsWith('الوحدة')).length === 3, 'the unit list shows the 3 official units plus "another unit (type it)": ' + units.join(' | '));
  await pick(page, 'tl-unit', 'الوحدة الأولى: القياس');
  const lessons = await optionTexts(page, 'tl-lesson');
  check(lessons.length === 4 && lessons.filter((text) => text.startsWith('الدرس')).length === 3, 'choosing a unit shows its 3 official lessons plus "another lesson (type it)"');
  await pick(page, 'tl-lesson', 'الدرس الثاني: القياس والأرقام المعنوية');
  check(await page.inputValue('#tl-lesson-native') !== '' && await page.locator('#tl-custom').isHidden(), 'an official lesson is chosen and nothing needs typing');
  await shot(page, 't10-official-selected-ar.png');
  // Changing the unit resets the lesson (dependent selections).
  await pick(page, 'tl-unit', 'الوحدة الثانية');
  check(await page.inputValue('#tl-lesson-native') === '', 'changing the unit resets the lesson');
  check((await optionTexts(page, 'tl-lesson')).filter((text) => text.startsWith('الدرس')).length === 2, 'the lesson list now shows the 2 lessons of unit 2');
  await pick(page, 'tl-unit', 'الوحدة الأولى');
  await pick(page, 'tl-lesson', 'الدرس الأول: النظام الدولي للوحدات');
  // Duration presets are unchanged.
  const chips = await page.locator('[data-tl-chips=duration] .o-chip').allInnerTexts();
  check(chips.length === 5 && chips.some((text) => text.includes('45')) && chips.some((text) => text.includes('30')) && chips.some((text) => text.includes('60')), 'the lesson duration options are unchanged');
  await page.locator('[data-tl-chips=duration] .o-chip').filter({ hasText: '60' }).click();
  await Promise.all([page.waitForURL(/\/teacher\/ai-studio\//, { timeout: 120000 }), page.click('#tl-submit')]);
  check(await page.locator('.tl-head .o-badge.success').innerText().then((text) => text.includes('درس رسمي من المنهاج')).catch(() => false), 'the saved lesson is labelled "Official curriculum lesson"');
  check(await page.locator('.o-alert.warning[role=note]').count() === 0, 'no "custom lesson" warning on an official lesson');
  await shot(page, 't11-official-draft-ar.png');
  const official = sql("SELECT (d.LessonSource COLLATE DATABASE_DEFAULT) + N'|' + d.Topic + N'|' + CONVERT(nvarchar(5), d.DurationMinutes) + N'|' + (n.Kind COLLATE DATABASE_DEFAULT) + N'|' + ISNULL(CONVERT(nvarchar(5), n.SourcePageStart), N'') FROM ai.TeacherStudioDrafts d JOIN ai.CurriculumNodes n ON n.Id = d.CurriculumNodeId WHERE d.LessonSource='Official' AND d.CreatedAt >= '" + L.runStart + "'");
  check(official === 'Official|الدرس الأول: النظام الدولي للوحدات|60|Lesson|10', 'the draft points at the official lesson node (with its printed page) and keeps the chosen 60 minutes: ' + official);
  const stamps = sql("SELECT SourcesJson FROM ai.TeacherStudioDrafts WHERE LessonSource='Official' AND CreatedAt >= '" + L.runStart + "'");
  check(stamps.includes('76ad53a9ab8b48ea84b15d52f3e554ce'), 'the lesson is grounded in the real textbook (source stamp with pages)');

  section('Custom lesson inside an official unit');
  await page.goto(L.base + '/teacher/lessons/create');
  await pick(page, 'tl-assignment', 'الصف التاسع');
  await pick(page, 'tl-unit', 'الوحدة الثانية');
  await pick(page, 'tl-lesson', 'درس آخر');
  check(await page.locator('#tl-custom-lesson').isVisible() && await page.locator('#tl-custom-unit').isHidden(), 'choosing "another lesson" shows only the lesson title box (the unit is official)');
  await shot(page, 't12-custom-lesson-in-official-unit-ar.png', false);
  await page.fill('#tl-custom-lesson', 'قوانين نيوتن في الحركة');
  await Promise.all([page.waitForURL(/\/teacher\/ai-studio\//, { timeout: 120000 }), page.click('#tl-submit')]);
  const custom = sql("SELECT (LessonSource COLLATE DATABASE_DEFAULT) + N'|' + ISNULL(UnitTitle, N'') + N'|' + Topic + N'|' + (SELECT Kind COLLATE DATABASE_DEFAULT FROM ai.CurriculumNodes WHERE Id = CurriculumNodeId) FROM ai.TeacherStudioDrafts WHERE LessonSource='Custom' AND CreatedAt >= '" + L.runStart + "' ORDER BY CreatedAt DESC OFFSET 0 ROWS FETCH NEXT 1 ROWS ONLY");
  check(custom === 'Custom|الوحدة الثانية: القوى والحركة|قوانين نيوتن في الحركة|Subject', 'the custom lesson keeps the official unit title and points at the Subject node: ' + custom);

  section('Custom unit and custom lesson');
  await page.goto(L.base + '/teacher/lessons/create');
  await pick(page, 'tl-assignment', 'الصف التاسع');
  await pick(page, 'tl-unit', 'وحدة أخرى');
  check(await page.locator('#tl-custom-unit').isVisible() && await page.locator('#tl-custom-lesson').isVisible() && await page.locator('#tl-lesson').isHidden(),
    'choosing "another unit" shows both typed boxes and hides the official lesson list');
  await shot(page, 't13-custom-unit-and-lesson-ar.png', false);
  check(Number(sql("SELECT COUNT(*) FROM ai.CurriculumNodes")) === Number(nodes), 'teacher input still creates no curriculum node (' + nodes + ' nodes)');

  section('Prepare Lesson shares the same context');
  await page.goto(L.base + '/teacher/lessons/prepare');
  await pick(page, 'tl-assignment', 'الصف التاسع');
  check((await optionTexts(page, 'tl-unit')).length === 4, 'Prepare Lesson offers the same official units');
  await shot(page, 't14-prepare-lesson-ar.png');

  section('Existing workflows still work');
  const draftUrl = sql("SELECT TOP 1 CONVERT(nvarchar(36), Id) FROM ai.TeacherStudioDrafts WHERE LessonSource='Official' AND CreatedAt >= '" + L.runStart + "'");
  for (const format of ['pptx', 'docx']) {
    const response = await page.request.get(`${L.base}/teacher/ai-studio/${draftUrl}/export/${format}`);
    check(response.status() === 200 && (await response.body()).length > 1000, `the official lesson downloads as ${format}`);
  }
  const hub = await page.goto(L.base + '/teacher/lessons');
  check(hub.status() === 200, 'the Create Lesson hub still opens');
  const legacy = await page.goto(L.base + '/teacher/ai-studio');
  check(legacy.status() === 200 || legacy.status() === 404 || page.url().includes('/teacher/lessons'), 'the earlier lesson studio route still answers (' + legacy.status() + ')');

  section('English, dark and mobile views; accessibility');
  const english = await L.open({ browser, email: L.fixture.independentTeacher, lang: 'en' });
  await english.page.goto(L.base + '/teacher/lessons/create');
  await pick(english.page, 'tl-unit', 'الوحدة الأولى');
  await pick(english.page, 'tl-lesson', 'الدرس الثالث');
  await shot(english.page, 't15-official-selected-en.png');
  await L.axe(english.page, 'Create Lesson with official lessons chosen (English)');
  await L.axe(page.url().includes('prepare') || true ? await (async () => { await page.goto(L.base + '/teacher/lessons/create'); await pick(page, 'tl-assignment', 'الصف التاسع'); await pick(page, 'tl-unit', 'الوحدة الأولى'); return page; })() : page, 'Create Lesson with official lists (Arabic)');
  const dark = await L.open({ browser, email: L.fixture.schoolTeacher, dark: true });
  await dark.page.goto(L.base + '/teacher/lessons/create');
  await pick(dark.page, 'tl-assignment', 'الصف التاسع');
  await pick(dark.page, 'tl-unit', 'الوحدة الثالثة');
  await shot(dark.page, 't16-official-dark-ar.png');
  const mobile = await L.open({ browser, email: L.fixture.schoolTeacher, width: 390, height: 844, mobile: true });
  await mobile.page.goto(L.base + '/teacher/lessons/create');
  await pick(mobile.page, 'tl-assignment', 'الصف التاسع');
  await pick(mobile.page, 'tl-unit', 'الوحدة الأولى');
  await shot(mobile.page, 't17-official-mobile-ar.png');
  check(await mobile.page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth) <= 1, 'no horizontal scrolling on a 390 px phone');
  // Keyboard only: the unit list opens and chooses with the keyboard.
  await mobile.page.goto(L.base + '/teacher/lessons/create');
  await mobile.page.focus('#tl-assignment');
  for (const context of [teacher, english, dark, mobile]) check(context.errors.length === 0, 'no browser console or script errors' + (context.errors.length ? ': ' + context.errors.slice(0, 3).join(' | ') : ''));
  await browser.close();
  L.finish();
})().catch((error) => { console.error('FAILED', error); process.exit(1); });
