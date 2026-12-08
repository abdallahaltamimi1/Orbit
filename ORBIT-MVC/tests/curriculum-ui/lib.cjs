// Shared helpers for the curriculum extraction / custom lesson browser checks (isolated catalog on https://localhost:5541).
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require(process.env.ORBIT_PW || process.env.ORBIT_PLAYWRIGHT_PATH || 'playwright');
const { execFileSync } = require('node:child_process');
const os = require('node:os');
const base = process.env.ORBIT_UI_URL || 'https://localhost:5541';
const shots = process.env.ORBIT_SHOTS || path.join(os.tmpdir(), 'orbit-curriculum-ui-shots');
fs.mkdirSync(shots, { recursive: true });
const fixture = JSON.parse(fs.readFileSync(process.env.ORBIT_FIXTURE, 'utf8'));
const password = process.env.ORBIT_UI_PASSWORD;
// The dedicated catalog of the curriculum fixture (tests/CurriculumExtractionFixture). Every sql() call checks DB_NAME() first.
const database = 'ORBIT_Phase527_TeacherAi_20261205';
const instance = '(localdb)\\ORBIT_Phase527_TeacherAi_20261205';
const sql = (statement) => execFileSync('sqlcmd', ['-S', instance, '-E', '-C', '-I', '-b', '-h', '-1', '-W', '-f', '65001', '-d', database, '-Q',
  `SET NOCOUNT ON; IF DB_NAME()<>N'${database}' THROW 51000,'Wrong database',1; ` + statement], { encoding: 'utf8' }).trim();
// The moment this script started (database clock): checks about drafts look only at rows created after it, so leftovers never matter.
const runStart = sql("SELECT CONVERT(varchar(33), SYSDATETIMEOFFSET(), 126)");
let passed = 0; const failures = [];
const check = (condition, text) => { if (condition) { passed++; console.log('  PASS  ' + text); } else { failures.push(text); console.log('  FAIL  ' + text); } };
const section = (title) => console.log(`\n== ${title} ==`);

async function open({ browser, email, lang = 'ar', dark = false, width = 1366, height = 900, mobile = false }) {
  const context = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width, height }, locale: lang === 'ar' ? 'ar-JO' : 'en-US', isMobile: mobile, hasTouch: mobile, colorScheme: dark ? 'dark' : 'light' });
  await context.addCookies([{ name: '.AspNetCore.Culture', value: encodeURIComponent(`c=${lang}|uic=${lang}`), domain: 'localhost', path: '/' }]);
  const page = await context.newPage();
  page.setDefaultTimeout(30000);
  const errors = [];
  page.on('pageerror', (error) => errors.push('pageerror: ' + error.message));
  page.on('console', (message) => { if (message.type() === 'error' && !/favicon|Failed to load resource/.test(message.text())) errors.push('console: ' + message.text()); });
  await page.goto(base + '/login');
  await page.fill('input[name=Email]', email);
  await page.fill('input[name=Password]', password);
  await Promise.all([page.waitForNavigation(), page.click('button[type=submit]')]);
  if (dark) await page.evaluate(() => { document.documentElement.setAttribute('data-theme', 'dark'); try { localStorage.setItem('orbit-theme', 'dark'); } catch {} });
  return { context, page, errors };
}

/** Chooses an option in a searchable select (the shared combo): opens it, then clicks the option that contains the text. */
async function pick(page, id, text) {
  const input = page.locator('#' + id);
  await input.click();
  const listId = await input.getAttribute('aria-controls');
  await page.locator(`#${listId} [role=option]`).filter({ hasText: text }).first().click();
}
async function optionTexts(page, id) {
  const input = page.locator('#' + id);
  await input.click();
  const listId = await input.getAttribute('aria-controls');
  const texts = await page.locator(`#${listId} [role=option]`).allInnerTexts();
  await page.keyboard.press('Escape');
  return texts.map((text) => text.trim()).filter((text) => !text.startsWith('لا توجد') && !text.startsWith('No '));
}
const shot = (page, name, full = true) => page.screenshot({ path: path.join(shots, name), fullPage: full });

async function axe(page, label) {
  const source = fs.readFileSync(process.env.ORBIT_AXE_PATH || require.resolve('axe-core/axe.min.js'), 'utf8');
  await page.evaluate(source);
  const result = await page.evaluate(async () => (await axe.run(document, { runOnly: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'best-practice'] })).violations
    .map((violation) => ({ id: violation.id, impact: violation.impact, nodes: violation.nodes.length, sample: violation.nodes[0]?.target?.join(' ') })));
  check(result.length === 0, `axe: no violations on ${label}` + (result.length ? ' -> ' + JSON.stringify(result) : ''));
  return result;
}

function finish() {
  console.log(`\n${passed} passed, ${failures.length} failed.`);
  for (const failure of failures) console.log('  FAILED: ' + failure);
  process.exit(failures.length ? 1 : 0);
}
module.exports = { sql, runStart, chromium, base, shots, fixture, check, section, open, pick, optionTexts, shot, axe, finish, fs, path };
