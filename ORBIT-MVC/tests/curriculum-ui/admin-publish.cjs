// Admin review, edit, publish and duplicate prevention through the real UI (isolated catalog, real extraction draft).
const L = require('./lib.cjs');
const { sql, check, section, shot } = L;

(async () => {
  const browser = await L.chromium.launch({ channel: 'msedge', headless: true });
  const admin = await L.open({ browser, email: L.fixture.admin });
  const page = admin.page;
  const draftId = sql("SELECT TOP 1 Id FROM ai.CurriculumExtractions WHERE Status='Draft'");
  check(sql('SELECT COUNT(*) FROM ai.CurriculumNodes WHERE Kind IN (\'Unit\',\'Lesson\')') === '0', 'before publishing the curriculum tree has no units or lessons (the draft did not touch it)');

  section('Review page: edit, add, remove, reorder (Arabic desktop)');
  await page.goto(`${L.base}/admin/ai/curriculum/extractions/${draftId}`);
  await page.waitForSelector('.cx-unit');
  check(await page.locator('.cx-unit').count() === 3 && await page.locator('.cx-lessons > li').count() === 7, 'the review page shows 3 units and 7 lessons');
  const firstLesson = page.locator('.cx-unit').first().locator('.cx-lessons > li').first();
  const englishInput = firstLesson.locator('.cx-titles input').nth(1);
  check(await englishInput.getAttribute('dir') === 'ltr', 'the English title field is left-to-right inside the right-to-left page');
  await englishInput.fill('Lesson 1: The International System of Units');
  // Add a lesson to unit 3, type a title, then remove it again (add and remove).
  const thirdUnit = page.locator('.cx-unit').nth(2);
  await thirdUnit.getByRole('button', { name: 'إضافة درس' }).click();
  const added = thirdUnit.locator('.cx-lessons > li').last();
  await added.locator('.cx-titles input').first().fill('درس مؤقت للحذف');
  check(await thirdUnit.locator('.cx-lessons > li').count() === 3, 'a lesson can be added to a unit');
  await added.getByRole('button', { name: 'حذف من المسودة' }).click();
  check(await thirdUnit.locator('.cx-lessons > li').count() === 2, 'a lesson can be removed from the draft');
  // Reorder: move lesson 3 of unit 1 up one place, then back down.
  const firstUnit = page.locator('.cx-unit').first();
  const titleOf = async (index) => firstUnit.locator('.cx-lessons > li').nth(index).locator('.cx-titles input').first().inputValue();
  const third = await titleOf(2);
  await firstUnit.locator('.cx-lessons > li').nth(2).getByRole('button', { name: 'نقل إلى الأعلى' }).click();
  check(await titleOf(1) === third, 'a lesson can be moved up');
  await firstUnit.locator('.cx-lessons > li').nth(1).getByRole('button', { name: 'نقل إلى الأسفل' }).click();
  check(await titleOf(2) === third, 'and moved back down (order is kept as printed)');
  // Remove and re-add a whole unit would change the book's order; test that an empty title is refused instead.
  await firstUnit.locator('.cx-titles input').first().fill('');
  await firstUnit.locator('.cx-titles input').nth(1).fill('');
  await page.getByRole('button', { name: 'حفظ المسودة' }).click();
  check(await page.locator('.cx-titles input[aria-invalid=true]').count() >= 1, 'an empty unit title is refused in the page before anything is sent');
  await shot(page, 'a03-review-validation-ar.png', false);
  await page.reload();
  await page.waitForSelector('.cx-unit');
  const english = page.locator('.cx-unit').first().locator('.cx-lessons > li').first().locator('.cx-titles input').nth(1);
  await english.fill('Lesson 1: The International System of Units');
  await Promise.all([page.waitForURL(/extractions\//), page.getByRole('button', { name: 'حفظ المسودة' }).click()]);
  await page.waitForSelector('.cx-unit');
  const saved = await page.locator('.cx-unit').first().locator('.cx-lessons > li').first().locator('.cx-titles input').nth(1).inputValue();
  check(saved === 'Lesson 1: The International System of Units', 'the edited English title is saved in the draft');
  check(sql("SELECT Status FROM ai.CurriculumExtractions WHERE Id='" + draftId + "'") === 'Draft' && sql("SELECT COUNT(*) FROM ai.CurriculumNodes WHERE Kind IN ('Unit','Lesson')") === '0',
    'saving a draft still does not touch the curriculum tree');
  await shot(page, 'a04-review-edited-ar.png');
  await L.axe(page, 'the review page (Arabic, light)');

  section('Publish (confirmation dialog), then the curriculum structure page');
  await page.getByRole('button', { name: 'اعتماد ونشر' }).click();
  await page.waitForSelector('dialog[open]');
  await shot(page, 'a05-publish-confirm-ar.png', false);
  await Promise.all([page.waitForURL(/\/admin\/ai\/curriculum$/), page.locator('dialog[open] button.o-btn:not(.secondary)').last().click()]);
  check(sql("SELECT COUNT(*) FROM ai.CurriculumNodes WHERE Kind='Unit'") === '3' && sql("SELECT COUNT(*) FROM ai.CurriculumNodes WHERE Kind='Lesson'") === '7', 'publishing created exactly 3 units and 7 lessons');
  check(sql("SELECT Status FROM ai.CurriculumExtractions WHERE Id='" + draftId + "'") === 'Published', 'the draft is marked as published');
  check(sql("SELECT COUNT(*) FROM ai.CurriculumNodes WHERE Kind IN ('Unit','Lesson') AND ExtractionId='" + draftId + "' AND SourcePageStart IS NOT NULL") === '10', 'every new node keeps its extraction and printed page range');
  check(sql("SELECT STRING_AGG(Code, ',') WITHIN GROUP (ORDER BY SortOrder) FROM ai.CurriculumNodes WHERE Kind='Unit'") === 'u1,u2,u3', 'units get the short codes u1, u2, u3 in book order');
  check(sql("SELECT NameEn FROM ai.CurriculumNodes WHERE NameEn LIKE 'Lesson 1: The International%'") === 'Lesson 1: The International System of Units', 'the edited title was published');
  await page.waitForSelector('.tx-tree-row');
  await shot(page, 'a06-structure-after-publish-ar.png');

  section('Run the extraction again on the same stored book: nothing is duplicated');
  await page.goto(`${L.base}/admin/ai/sources/${L.fixture.sourceId}`);
  await Promise.all([page.waitForURL(/extractions\//, { timeout: 12 * 60 * 1000 }), page.locator('form[action="/admin/ai/curriculum/extractions"] button[type=submit]').first().click()]);
  await page.waitForSelector('.cx-unit');
  const secondId = page.url().split('/').pop();
  check(secondId !== draftId, 'a new draft is made for the repeated run (the published one is history)');
  check(await page.locator('.cx-counts').innerText().then((text) => text.includes('0 وحدة جديدة') && text.includes('0 درس جديد') && text.includes('10')).catch(() => false),
    'the review page says 0 new units, 0 new lessons, 10 already in the curriculum');
  check(await page.locator('.cx-fixed').count() === 10 && await page.locator('.cx-titles').count() === 0, 'every entry is shown read-only as already in the curriculum');
  await shot(page, 'a07-review-all-existing-ar.png');
  await Promise.all([page.waitForURL(/\/admin\/ai\/curriculum$/), (async () => { await page.getByRole('button', { name: 'اعتماد ونشر' }).click(); await page.waitForSelector('dialog[open]'); await page.locator('dialog[open] button.o-btn:not(.secondary)').last().click(); })()]);
  check(sql("SELECT COUNT(*) FROM ai.CurriculumNodes WHERE Kind IN ('Unit','Lesson')") === '10', 'publishing the repeated extraction added no duplicate node (still 10)');
  check(sql("SELECT STRING_AGG(Code, ',') WITHIN GROUP (ORDER BY SortOrder) FROM ai.CurriculumNodes WHERE Kind='Unit'") === 'u1,u2,u3', 'existing nodes kept their codes and order');

  section('English, dark and mobile views of the review page');
  const third2 = await L.open({ browser, email: L.fixture.admin, lang: 'en' });
  await third2.page.goto(`${L.base}/admin/ai/sources/${L.fixture.sourceId}`);
  await shot(third2.page, 'a08-source-extraction-card-en.png');
  await L.axe(third2.page, 'the textbook page with the curriculum structure card (English)');
  const dark = await L.open({ browser, email: L.fixture.admin, lang: 'ar', dark: true });
  await dark.page.goto(`${L.base}/admin/ai/curriculum/extractions/${secondId}`);
  await dark.page.waitForSelector('.cx-unit');
  await shot(dark.page, 'a09-review-dark-ar.png');
  const mobile = await L.open({ browser, email: L.fixture.admin, lang: 'ar', width: 390, height: 844, mobile: true });
  await mobile.page.goto(`${L.base}/admin/ai/curriculum/extractions/${secondId}`);
  await mobile.page.waitForSelector('.cx-unit');
  await shot(mobile.page, 'a10-review-mobile-ar.png');
  check(await mobile.page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth) <= 1, 'no horizontal scrolling on a 390 px phone');
  await L.axe(mobile.page, 'the review page (mobile)');
  await mobile.page.goto(L.base + '/admin/ai/curriculum');
  await shot(mobile.page, 'a11-structure-mobile-ar.png', false);
  const enStructure = await L.open({ browser, email: L.fixture.admin, lang: 'en' });
  await enStructure.page.goto(L.base + '/admin/ai/curriculum');
  await shot(enStructure.page, 'a12-structure-en.png');
  await L.axe(enStructure.page, 'the curriculum structure page (English)');
  for (const context of [admin, third2, dark, mobile, enStructure]) check(context.errors.length === 0, 'no browser console or script errors' + (context.errors.length ? ': ' + context.errors.slice(0, 3).join(' | ') : ''));
  await browser.close();
  L.finish();
})().catch((error) => { console.error('FAILED', error); process.exit(1); });
