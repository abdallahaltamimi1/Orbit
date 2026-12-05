// Phase 5.2.4 browser verification of the School AI Workspace: drives the REAL pages (modals, upload, approval) as a school
// manager in a real browser, in Arabic/English, light/dark, desktop/mobile, and saves screenshots.
//   node tests/school-ai-ui-phase524.cjs <fixture.json> <screenshot-folder>     environment: ORBIT_UI_PASSWORD, ORBIT_PW
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require(process.env.ORBIT_PW || 'playwright');

const fixture = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
const shots = process.argv[3];
fs.mkdirSync(shots, { recursive: true });
const baseURL = process.env.ORBIT_UI_URL || 'https://localhost:5524';
const A = fixture.schoolA;
const root = `/schools/${A}/ai/knowledge`;
let passed = 0;
const check = (condition, text) => { assert.ok(condition, 'FAILED: ' + text); passed++; console.log('  PASS  ' + text); };
const material = 'الدرس الأول: النظام الدولي للوحدات. الكميات الأساسية في النظام الدولي هي الطول ووحدته المتر والكتلة ووحدتها الكيلوغرام والزمن ووحدته الثانية.';
const policy = 'سياسة الحضور: على الطالب الحضور قبل بداية الحصة الأولى بعشر دقائق ويجب تقديم عذر مكتوب عند الغياب.';

async function open(browser, { locale, theme, width, height }) {
  const context = await browser.newContext({ baseURL, ignoreHTTPSErrors: true, viewport: { width, height }, isMobile: width < 600, deviceScaleFactor: 1 });
  await context.addInitScript((value) => { try { localStorage.setItem('orbitTheme', value); } catch {} }, theme);
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', (error) => errors.push(error.message));
  page.on('console', (message) => { if (message.type() === 'error' && !/favicon|Failed to load resource/.test(message.text())) errors.push(message.text()); });
  await page.goto(`/culture?culture=${locale}&returnUrl=/login`);
  await page.fill('input[name="Email"]', fixture.managerA);
  await page.fill('input[name="Password"]', process.env.ORBIT_UI_PASSWORD);
  await Promise.all([page.waitForURL((url) => !url.pathname.startsWith('/login')), page.click('button[type="submit"]')]);
  return { context, page, errors };
}
const noSideScroll = (page) => page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1);
const shot = (page, name) => page.screenshot({ path: path.join(shots, name + '.png'), fullPage: true });

(async () => {
  const browser = await chromium.launch({ channel: 'msedge' });
  try {
    console.log('\n== Desktop, English, dark: add sources through the real modals ==');
    let { context, page, errors } = await open(browser, { locale: 'en', theme: 'dark', width: 1440, height: 900 });
    await page.goto(root);
    check(await page.locator('h1').innerText() === 'School knowledge base', 'the page title is shown');
    check(await page.locator('html').getAttribute('dir') === 'ltr' && (await page.locator('html').getAttribute('data-theme')) === 'dark', 'English LTR in the Deep Space dark theme');
    check(await page.locator(`a[href="${root}"]`).count() > 0, 'the school sidebar shows the knowledge base link');
    check(await noSideScroll(page), 'no horizontal scrolling on desktop');
    await shot(page, '01-en-dark-desktop-empty');

    await page.click('[data-o-open="#source-add"]');
    await page.waitForSelector('#source-add[open]');
    check(await page.locator('#source-add [data-school-ai-curriculum-field]').isHidden(), 'the curriculum field is hidden until learning material is chosen');
    await page.selectOption('#source-add-kind', 'EducationalMaterial');
    check(await page.locator('#source-add [data-school-ai-curriculum-field]').isVisible(), 'choosing learning material shows the curriculum field');
    check((await page.locator('#source-add-node option').allInnerTexts()).some((text) => text.includes('Edition 2026') && text.includes('Unit 1')), 'the curriculum list shows the full hierarchy path');
    await page.selectOption('#source-add-kind', 'Policy');
    check(await page.locator('#source-add [data-school-ai-curriculum-field]').isHidden() && await page.locator('#source-add-node').isDisabled(), 'switching back to a policy hides and disables it again');
    await page.selectOption('#source-add-kind', 'EducationalMaterial');
    await page.fill('#source-add-title', 'Grade 9 physics: measurement');
    await page.selectOption('#source-add-node', { index: 1 });
    await page.setInputFiles('#source-add-file', { name: 'measurement.txt', mimeType: 'text/plain', buffer: Buffer.from(material, 'utf8') });
    await shot(page, '02-en-dark-desktop-add-modal');
    await page.click('#source-add button[type="submit"]');
    await page.waitForURL(/\/ai\/knowledge\/[0-9a-f]{32}$/);
    const detailsUrl = page.url();
    check(await page.locator('h1').innerText() === 'Grade 9 physics: measurement', 'the browser lands on the new source\'s page');
    check((await page.locator('.o-badge').allInnerTexts()).some((text) => /Not approved/i.test(text)), 'a new source starts as "Not approved"');

    await page.waitForSelector('text=Awaiting review', { timeout: 30000 });
    await page.goto(detailsUrl);
    check(await page.locator('tbody tr', { hasText: 'v1' }).count() > 0, 'processing finished and version 1 is waiting for review');
    check(await page.locator('a:has-text("Download original")').count() === 1, 'the retained original can be downloaded');
    await shot(page, '03-en-dark-desktop-details-pending');

    await page.click('button:has-text("Approve")');
    await page.waitForSelector('#version-approve[open]');
    await page.fill('#version-approve-note', '  ');
    await page.click('#version-approve button[type="submit"]');
    await page.waitForSelector('#version-approve .o-modal-error.on');
    check(true, 'approving without a note shows the error inside the modal');
    await shot(page, '04-en-dark-desktop-approve-modal-error');
    await page.fill('#version-approve-note', 'Written by our physics department; the school may share it.');
    // The page reloads itself after a successful approval and then shows a confirmation toast: wait for that toast.
    await page.click('#version-approve button[type="submit"]');
    await page.waitForSelector('text=The version was approved', { timeout: 15000 });
    await page.goto(detailsUrl);
    check((await page.locator('.o-badge').allInnerTexts()).some((text) => /^Approved$/i.test(text.trim())), 'after approval the source shows as Approved');
    check(await page.locator('tbody tr', { hasText: 'Active' }).count() > 0, 'version 1 is the active version');
    await shot(page, '05-en-dark-desktop-details-approved');

    // A policy (no curriculum) next, uploaded and left pending for the list view.
    await page.goto(root);
    await page.click('[data-o-open="#source-add"]');
    await page.selectOption('#source-add-kind', 'Policy');
    await page.fill('#source-add-title', 'Attendance policy');
    await page.setInputFiles('#source-add-file', { name: 'policy.txt', mimeType: 'text/plain', buffer: Buffer.from(policy, 'utf8') });
    await page.click('#source-add button[type="submit"]');
    await page.waitForURL(/\/ai\/knowledge\/[0-9a-f]{32}$/);
    await page.waitForSelector('text=Awaiting review', { timeout: 30000 });
    await page.goto(root);
    check(await page.locator('table.school-ai-sources tbody tr').count() === 2, 'the list shows both sources');
    await shot(page, '06-en-dark-desktop-list');
    await page.goto(`${root}?kind=Policy`);
    check(await page.locator('table.school-ai-sources tbody tr').count() === 1, 'the classification filter narrows the list');
    check(errors.length === 0, 'no script errors in the browser console' + (errors.length ? ': ' + errors.join(' | ') : ''));
    await context.close();

    console.log('\n== Mobile, Arabic, light ==');
    ({ context, page, errors } = await open(browser, { locale: 'ar', theme: 'light', width: 390, height: 844 }));
    await page.goto(root);
    check(await page.locator('html').getAttribute('dir') === 'rtl' && await page.locator('h1').innerText() === 'قاعدة معرفة المدرسة', 'Arabic RTL page title');
    check(await noSideScroll(page), 'no horizontal scrolling on a 390px phone (list)');
    await shot(page, '07-ar-light-mobile-list');
    await page.click('[data-o-open="#source-add"]');
    await page.waitForSelector('#source-add[open]');
    await shot(page, '08-ar-light-mobile-add-modal');
    const modalBox = await page.locator('#source-add').boundingBox();
    check(modalBox.width <= 392 && modalBox.x >= -1, 'the upload modal fits the phone screen');
    await page.keyboard.press('Escape');
    check(await page.locator('#source-add[open]').count() === 0, 'Escape closes the modal');
    await page.locator('table.school-ai-sources tbody tr a.o-link').first().click();
    await page.waitForURL(/\/ai\/knowledge\/[0-9a-f]{32}$/);
    check(await noSideScroll(page), 'no horizontal scrolling on a phone (details)');
    await shot(page, '09-ar-light-mobile-details');
    check(errors.length === 0, 'no script errors on mobile' + (errors.length ? ': ' + errors.join(' | ') : ''));
    await context.close();

    console.log('\n== Desktop, Arabic, dark and English, light ==');
    ({ context, page, errors } = await open(browser, { locale: 'ar', theme: 'dark', width: 1440, height: 900 }));
    await page.goto(root);
    check(await noSideScroll(page), 'Arabic dark desktop list has no horizontal scrolling');
    await shot(page, '10-ar-dark-desktop-list');
    await page.locator('table.school-ai-sources tbody tr a.o-link').first().click();
    await page.waitForURL(/\/ai\/knowledge\/[0-9a-f]{32}$/);
    await shot(page, '11-ar-dark-desktop-details');
    await context.close();
    ({ context, page, errors } = await open(browser, { locale: 'en', theme: 'light', width: 1440, height: 900 }));
    await page.goto(root);
    await shot(page, '12-en-light-desktop-list');
    await context.close();
    console.log(`\n${passed} browser checks passed. Screenshots: ${shots}`);
  } finally {
    await browser.close();
  }
})().catch((error) => { console.error(error.message || error); process.exit(1); });
