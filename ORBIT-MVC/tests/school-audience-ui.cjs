// Audience-based knowledge access: the real browser (Edge) drives the school manager's modals against the isolated catalog.
//   node tests/school-audience-ui.cjs <fixture.json> <screenshot-folder>      environment: ORBIT_UI_PASSWORD, ORBIT_PW, ORBIT_UI_URL (default https://localhost:5524)
// Needs at least one source in the catalog (run tests/school-ai-ui-phase524.cjs first). Checks the suggested defaults, "at least one",
// the dialog on the details page, English LTR / Arabic RTL, light / dark, desktop / phone, and saves screenshots.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require(process.env.ORBIT_PW || 'playwright');

const fixture = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
const shots = process.argv[3];
fs.mkdirSync(shots, { recursive: true });
const baseURL = process.env.ORBIT_UI_URL || 'https://localhost:5524';
const root = `/schools/${fixture.schoolA}/ai/knowledge`;
let passed = 0;
const check = (condition, text) => { assert.ok(condition, 'FAILED: ' + text); passed++; console.log('  PASS  ' + text); };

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
const noSideScroll = (page) => page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1);
// A full-page screenshot resizes the viewport, which moves an open dialog: dialogs are captured as the visible screen only.
const shot = async (page, name) => {
  if (/modal/.test(name)) await page.waitForTimeout(700);   // let the dialog finish its opening animation
  return page.screenshot({ path: path.join(shots, name + '.png'), fullPage: !/modal/.test(name) });
};
const boxes = (page, scope) => page.evaluate((selector) => Object.fromEntries([...document.querySelectorAll(`${selector} [data-school-ai-audience-box]`)].map((box) => [box.dataset.schoolAiAudienceBox, box.checked])), scope);

async function addModalChecks(page, tag) {
  await page.goto(root);
  await page.click('[data-o-open="#source-add"]');
  await page.waitForSelector('#source-add[open]');
  check(await page.locator('#source-add [data-school-ai-audience] legend').count() === 1 && await page.locator('#source-add [data-school-ai-audience-box]').count() === 3,
    `${tag}: the add form has the "Who can access this knowledge?" section with three boxes`);
  await page.selectOption('#source-add-kind', 'Policy');
  let state = await boxes(page, '#source-add');
  check(state.Management && state.Teachers && !state.Students, `${tag}: a policy suggests management and teachers`);
  check(await page.locator('#source-add [data-school-ai-audience-suggest]').isVisible(), `${tag}: the suggestion text is shown`);
  await page.selectOption('#source-add-kind', 'EducationalMaterial');
  state = await boxes(page, '#source-add');
  check(state.Management && state.Teachers && state.Students, `${tag}: learning material suggests management, teachers and students`);
  await page.uncheck('#source-add [data-school-ai-audience-box="Teachers"]');
  await page.selectOption('#source-add-kind', 'Policy');
  state = await boxes(page, '#source-add');
  check(!state.Teachers && state.Management, `${tag}: once the manager changed a box, a new classification no longer overwrites the choice`);
  for (const name of ['Management', 'Teachers', 'Students']) await page.uncheck(`#source-add [data-school-ai-audience-box="${name}"]`);
  await page.fill('#source-add-title', 'Audience check');
  await page.setInputFiles('#source-add-file', { name: 'a.txt', mimeType: 'text/plain', buffer: Buffer.from('نص تجريبي قصير للتحقق من الواجهة') });
  const before = page.url();
  let posts = 0;
  page.on('request', (request) => { if (request.method() === 'POST' && request.url().endsWith('/ai/knowledge')) posts++; });
  await page.click('#source-add button[type="submit"]');
  await page.waitForTimeout(400);
  check(await page.locator('#source-add [data-school-ai-audience-error]').isVisible() && posts === 0 && page.url() === before,
    `${tag}: with no group chosen the form shows the message and sends nothing`);
  await shot(page, `${tag}-add-modal-none-selected`);
  await page.check('#source-add [data-school-ai-audience-box="Students"]');
  check(await page.locator('#source-add [data-school-ai-audience-error]').isHidden(), `${tag}: choosing a group clears the message`);
  await page.keyboard.press('Escape');
}

async function detailsChecks(page, tag, sourceHref) {
  await page.goto(sourceHref);
  check(await page.locator('.school-ai-audience-badges .o-badge').count() >= 1, `${tag}: the details page shows the audience badges`);
  const original = await boxes(page, '#source-audience');
  await shot(page, `${tag}-details`);
  await page.click('[data-o-open="#source-audience"]');
  await page.waitForSelector('#source-audience[open]');
  check(JSON.stringify(await boxes(page, '#source-audience')) === JSON.stringify(original), `${tag}: the dialog starts with the source's current audience`);
  await shot(page, `${tag}-audience-modal`);
  for (const name of ['Management', 'Teachers', 'Students']) await page.uncheck(`#source-audience [data-school-ai-audience-box="${name}"]`);
  await page.click('#source-audience button[type="submit"]');
  await page.waitForTimeout(300);
  check(await page.locator('#source-audience [data-school-ai-audience-error]').isVisible(), `${tag}: saving with no group chosen shows the message`);
  await shot(page, `${tag}-audience-modal-error`);
  await page.check('#source-audience [data-school-ai-audience-box="Students"]');
  await page.click('#source-audience button[type="submit"]');
  await page.waitForSelector('#source-audience:not([open])', { timeout: 8000 }).catch(() => {});
  await page.goto(sourceHref);
  const saved = await boxes(page, '#source-audience');
  check(!saved.Management && !saved.Teachers && saved.Students, `${tag}: the new audience (students only) is saved and shown after reloading`);
  // Restore what it was, through the same dialog.
  await page.click('[data-o-open="#source-audience"]');
  await page.waitForSelector('#source-audience[open]');
  for (const [name, value] of Object.entries(original)) await page.setChecked(`#source-audience [data-school-ai-audience-box="${name}"]`, value);
  await page.click('#source-audience button[type="submit"]');
  await page.waitForTimeout(800);
  await page.goto(sourceHref);
  check(JSON.stringify(await boxes(page, '#source-audience')) === JSON.stringify(original), `${tag}: restored to the original audience`);
}

(async () => {
  const browser = await chromium.launch({ channel: 'msedge' });
  try {
    for (const config of [
      { tag: 'en-ltr-light-desktop', locale: 'en', theme: 'light', width: 1440, height: 900, interact: true },
      { tag: 'ar-rtl-dark-desktop', locale: 'ar', theme: 'dark', width: 1440, height: 900, interact: false },
      { tag: 'ar-rtl-light-phone', locale: 'ar', theme: 'light', width: 390, height: 844, interact: true },
      { tag: 'en-ltr-dark-phone', locale: 'en', theme: 'dark', width: 390, height: 844, interact: false }
    ]) {
      console.log(`\n== ${config.tag} ==`);
      const { context, page, errors } = await open(browser, config);
      await page.goto(root);
      check(await page.locator('html').getAttribute('dir') === (config.locale === 'ar' ? 'rtl' : 'ltr') && await page.locator('html').getAttribute('data-theme') === config.theme, 'direction and theme are as expected');
      check(await page.locator('.school-ai-sources .school-ai-audience-badges').count() >= 1, 'the source list shows each source\'s audience');
      check(await noSideScroll(page), 'no horizontal scrolling on the list');
      await shot(page, `${config.tag}-list`);
      if (config.interact) await addModalChecks(page, config.tag);
      else {
        await page.click('[data-o-open="#source-add"]');
        await page.waitForSelector('#source-add[open]');
        check(await noSideScroll(page) && await page.locator('#source-add [data-school-ai-audience]').isVisible(), 'the add form with the audience section fits the screen');
        await shot(page, `${config.tag}-add-modal`);
        await page.keyboard.press('Escape');
      }
      const href = await page.locator('.school-ai-sources a.o-link').first().getAttribute('href');
      if (config.interact) await detailsChecks(page, config.tag, href);
      else {
        await page.goto(href);
        check(await noSideScroll(page), 'no horizontal scrolling on the details page');
        await page.click('[data-o-open="#source-audience"]');
        await page.waitForSelector('#source-audience[open]');
        check(await noSideScroll(page), 'the audience dialog fits the screen');
        await shot(page, `${config.tag}-audience-modal`);
      }
      check(errors.length === 0, 'no script errors in the browser console' + (errors.length ? ': ' + errors[0] : ''));
      await context.close();
    }
    console.log(`\n${passed} audience browser checks passed. Screenshots: ${shots}`);
  } finally { await browser.close(); }
})().catch((error) => { console.error(error.message || error); process.exit(1); });
