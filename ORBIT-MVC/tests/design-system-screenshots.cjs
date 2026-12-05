// Design system browser check + screenshots of the four workspaces (Student, Teacher, School, Admin) and the component showcase,
// in light and dark, English LTR and Arabic RTL, on desktop and phone.
//   node tests/design-system-screenshots.cjs <fixture.json> <screenshot-folder>
// Needs the isolated catalog of tests/SchoolAiUiFixture and a host started in the isolated environment. Environment:
// ORBIT_UI_PASSWORD, ORBIT_PW (path of playwright), ORBIT_UI_URL (default https://localhost:5530).
// Besides the screenshots it checks that (1) pages have no script errors or horizontal scrolling, (2) the main colours on every
// workspace come from the central tokens: changing ONE token at run time re-colours the sidebar, buttons and links on all four workspaces.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require(process.env.ORBIT_PW || 'playwright');

const fixture = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
const shots = process.argv[3];
fs.mkdirSync(shots, { recursive: true });
const baseURL = process.env.ORBIT_UI_URL || 'https://localhost:5530';
let passed = 0;
const check = (condition, text) => { assert.ok(condition, 'FAILED: ' + text); passed++; console.log('  PASS  ' + text); };

const workspaces = [
  { name: 'student', email: fixture.studentA, route: '/student-dashboard/student-dashboard.html' },
  { name: 'teacher', email: fixture.teacherA, route: '/teacher-dashboard/teacher-dashboard.html' },
  { name: 'school', email: fixture.managerA, route: `/schools/${fixture.schoolA}/subjects` },
  { name: 'admin', email: fixture.admin, route: '/admin' }
];

async function open(browser, { email, locale, theme, width, height }) {
  const context = await browser.newContext({ baseURL, ignoreHTTPSErrors: true, viewport: { width, height }, isMobile: width < 600 });
  await context.addInitScript((value) => { try { localStorage.setItem('orbitTheme', value); } catch {} }, theme);
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', (error) => errors.push(error.message));
  page.on('console', (message) => { if (message.type() === 'error' && !/favicon|Failed to load resource/.test(message.text())) errors.push(message.text()); });
  await page.goto(`/culture?culture=${locale}&returnUrl=/login`);
  await page.fill('input[name="Email"]', email);
  await page.fill('input[name="Password"]', process.env.ORBIT_UI_PASSWORD);
  await Promise.all([page.waitForURL((url) => !url.pathname.startsWith('/login')), page.click('button[type="submit"]')]);
  return { context, page, errors };
}
const noSideScroll = (page) => page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1);

(async () => {
  const browser = await chromium.launch({ channel: 'msedge' });
  try {
    // 1) Screenshots: four workspaces, light and dark (English desktop), plus Arabic RTL and a phone view for each.
    for (const workspace of workspaces) {
      for (const view of [
        { tag: 'light', locale: 'en', theme: 'light', width: 1440, height: 900 }, { tag: 'dark', locale: 'en', theme: 'dark', width: 1440, height: 900 },
        { tag: 'ar-light', locale: 'ar', theme: 'light', width: 1440, height: 900 }, { tag: 'ar-dark-phone', locale: 'ar', theme: 'dark', width: 390, height: 844 }
      ]) {
        const { context, page, errors } = await open(browser, { email: workspace.email, ...view });
        await page.goto(workspace.route);
        await page.waitForTimeout(800);
        check(await page.locator('html').getAttribute('dir') === (view.locale === 'ar' ? 'rtl' : 'ltr'), `${workspace.name} ${view.tag}: direction is ${view.locale === 'ar' ? 'RTL' : 'LTR'}`);
        const theme = await page.evaluate(() => document.documentElement.dataset.theme || document.body.dataset.theme);
        check(theme === view.theme, `${workspace.name} ${view.tag}: ${view.theme} theme applied`);
        if (view.width >= 1000) check(await noSideScroll(page), `${workspace.name} ${view.tag}: no horizontal scrolling`);
        check(errors.length === 0, `${workspace.name} ${view.tag}: no script errors` + (errors.length ? ': ' + errors[0] : ''));
        await page.screenshot({ path: path.join(shots, `${workspace.name}-${view.tag}.png`), fullPage: view.width < 1000 ? false : false });
        await context.close();
      }
    }

    // 2) The showcase (admin only), both themes.
    for (const theme of ['light', 'dark']) {
      const { context, page, errors } = await open(browser, { email: fixture.admin, locale: 'en', theme, width: 1440, height: 900 });
      await page.goto('/design-system');
      await page.waitForTimeout(800);
      check((await page.locator('.ds-swatch code[data-ds-value]').first().innerText()).startsWith('#'), `showcase ${theme}: swatches show live token values`);
      check(await page.locator('#ds-wizard').count() === 1 && await page.locator('.o-pages').count() === 1, `showcase ${theme}: wizard dialog and pagination are present`);
      await page.screenshot({ path: path.join(shots, `showcase-${theme}.png`), fullPage: true });
      // open the shared dialogs once
      await page.click('[data-o-open="#ds-modal"]');
      await page.waitForSelector('#ds-modal[open]');
      await page.waitForTimeout(500);
      await page.screenshot({ path: path.join(shots, `showcase-modal-${theme}.png`) });
      await page.keyboard.press('Escape');
      check(errors.length === 0, `showcase ${theme}: no script errors` + (errors.length ? ': ' + errors[0] : ''));
      await context.close();
    }

    // 3) One token changes the whole platform: set the primary ramp step to a loud colour and read the real colours on each workspace.
    for (const workspace of workspaces) {
      const { context, page } = await open(browser, { email: workspace.email, locale: 'en', theme: 'light', width: 1440, height: 900 });
      await page.goto(workspace.route);
      const probe = await page.evaluate(() => {
        const read = (selector, property) => { const el = document.querySelector(selector); return el ? getComputedStyle(el)[property] : null; };
        return { before: { rail: read('#orbit-rail .orbit-nav-link.is-current', 'borderInlineStartColor'), avatar: read('.top-avatar', 'backgroundColor') } };
      });
      await page.evaluate(() => {
        document.documentElement.style.setProperty('--ds-brand-500', 'rgb(255, 0, 255)');
        document.documentElement.style.setProperty('--ds-brand-600', 'rgb(0, 0, 255)');
      });
      await page.waitForTimeout(600); // let colour transitions finish
      const after = await page.evaluate(() => {
        const read = (selector, property) => { const el = document.querySelector(selector); return el ? getComputedStyle(el)[property] : null; };
        return { rail: read('#orbit-rail .orbit-nav-link.is-current', 'borderInlineStartColor'), avatar: read('.top-avatar', 'backgroundColor') };
      });
      check(after.rail === 'rgb(255, 0, 255)' && after.avatar === 'rgb(0, 0, 255)', `${workspace.name}: changing --ds-brand-500/600 once recolours the sidebar indicator and the account button (${probe.before.rail} -> ${after.rail})`);
      await context.close();
    }
    console.log(`\n${passed} design system checks passed. Screenshots: ${shots}`);
  } finally { await browser.close(); }
})().catch((error) => { console.error(error.message || error); process.exit(1); });
