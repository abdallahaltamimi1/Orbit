// Phase 5.2.5 browser verification of the floating chatbot, driving the real widget in all four workspaces.
//   node tests/chatbot-ui-phase525.cjs <fixture.json> <screenshot-folder>
// Needs the host started with the scripted verification model and the knowledge seeded by tests/chatbot-phase525.cjs ("seed").
// Environment: ORBIT_UI_PASSWORD, ORBIT_PW (path to playwright), ORBIT_UI_URL (default https://localhost:5525).
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require(process.env.ORBIT_PW || 'playwright');

const fixture = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
const shots = process.argv[3];
fs.mkdirSync(shots, { recursive: true });
const baseURL = process.env.ORBIT_UI_URL || 'https://localhost:5525';
const A = fixture.schoolA;
const PAGES = { student: '/student-dashboard/student-dashboard.html', teacher: '/teacher-dashboard/teacher-dashboard.html', manager: `/schools/${A}/subjects`, admin: '/admin' };
const EMAIL = { student: fixture.studentA, teacher: fixture.teacherA, manager: fixture.managerA, admin: fixture.admin };
const Q = { global: 'ما هي السرعة المتجهة؟', material: 'ما هو الضغط؟', policy: 'ماذا تقول سياسة الحضور عن الحضور قبل الحصة؟' };

let passed = 0;
const check = (condition, text) => { assert.ok(condition, 'FAILED: ' + text); passed++; console.log('  PASS  ' + text); };
// A short pause first: the panel fades in, and a screenshot taken mid-fade would look washed out.
const shot = async (page, name) => { await page.waitForTimeout(400); await page.screenshot({ path: path.join(shots, name + '.png') }); };

async function open(browser, { role, locale, theme, width, height }) {
  const context = await browser.newContext({ baseURL, ignoreHTTPSErrors: true, viewport: { width, height }, isMobile: width < 600, deviceScaleFactor: 1 });
  await context.addInitScript((value) => { try { localStorage.setItem('orbitTheme', value); } catch {} }, theme);
  const page = await context.newPage();
  const problems = [];
  page.on('pageerror', (error) => problems.push(error.message));
  page.on('console', (message) => { if (message.type() === 'error' && !/favicon|Failed to load resource/.test(message.text())) problems.push(message.text()); });
  page.on('dialog', async (dialog) => { problems.push('UNEXPECTED DIALOG: ' + dialog.message()); await dialog.dismiss(); });
  await signIn(page, role, locale);
  await page.goto(PAGES[role]);
  await page.waitForSelector('#oc-launcher');
  return { context, page, problems };
}
async function signIn(page, role, locale) {
  await page.goto(`/culture?culture=${locale}&returnUrl=/login`);
  await page.fill('input[name="Email"]', EMAIL[role]);
  await page.fill('input[name="Password"]', process.env.ORBIT_UI_PASSWORD);
  await Promise.all([page.waitForURL((url) => !url.pathname.startsWith('/login')), page.click('button[type="submit"]')]);
}
const aiCount = (page) => page.locator('#oc-messages .oc-msg.ai:not([data-typing])').count();
const noSideScroll = (page) => page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1);
async function openPanel(page) { await page.click('#oc-launcher'); await page.waitForSelector('#oc-panel:not([hidden])'); }
/** Types a message, presses Enter and waits until the answer (not the typing indicator) is on screen. */
async function ask(page, text) {
  const before = await aiCount(page);
  await page.fill('#oc-input', text);
  await page.press('#oc-input', 'Enter');
  await page.waitForFunction((count) => document.querySelectorAll('#oc-messages .oc-msg.ai:not([data-typing])').length > count && !document.querySelector('#oc-messages [data-typing]'), before, { timeout: 30000 });
  return page.locator('#oc-messages .oc-msg.ai:not([data-typing])').last();
}

(async () => {
  const browser = await chromium.launch({ channel: 'msedge' });
  try {
    console.log('\n== Student, English, dark, desktop: the whole widget life cycle ==');
    let { context, page, problems } = await open(browser, { role: 'student', locale: 'en', theme: 'dark', width: 1440, height: 900 });
    const launcher = await page.locator('#oc-launcher').boundingBox();
    check(launcher.x + launcher.width > 1440 - 40 && launcher.y + launcher.height > 900 - 40, 'the launcher floats in the bottom-right corner (LTR)');
    check(await page.locator('#oc-panel').isHidden(), 'the panel is closed until the launcher is used');
    await shot(page, '01-student-en-dark-desktop-launcher');

    await openPanel(page);
    check(await page.evaluate(() => document.activeElement?.id) === 'oc-input', 'opening moves focus into the message box');
    const panel = await page.locator('#oc-panel').boundingBox();
    check(panel.width <= 381 && panel.height <= 581 && panel.x + panel.width <= 1440, 'the panel is compact (about 380 x 580)');
    check((await page.locator('#oc-messages .oc-bubble').first().innerText()) === 'Welcome to ORBIT! How can I help you today?', 'the greeting is exactly "Welcome to ORBIT! How can I help you today?"');
    const chips = await page.locator('.oc-chip').allInnerTexts();
    check(chips.length === 3 && chips.includes('Where can I find my timetable?'), 'three role-appropriate suggestions are shown');
    check(await page.locator('[data-oc="new"]').count() === 1 && await page.locator('#oc-send').isDisabled(), 'New conversation is available and Send is disabled while the box is empty');
    await shot(page, '02-student-en-dark-desktop-open');

    await page.click('.oc-chip:has-text("Where can I find my timetable?")');
    await page.waitForSelector('#oc-messages .oc-linkrow a');
    const link = page.locator('#oc-messages .oc-linkrow a').first();
    check((await link.getAttribute('href')) === '/student-dashboard/timetable', 'a navigation question offers the verified page link');
    check(await page.locator('.oc-chip').count() === 0 || await page.locator('#oc-suggestions').isHidden(), 'suggestions go away after the first message');

    const material = await ask(page, Q.material);
    check((await material.locator('.oc-bubble').innerText()).includes('الضغط'), 'a question about school material is answered from it');
    check(await material.locator('.oc-marker').count() === 1 && await material.locator('details.oc-cites').count() === 1, 'the answer shows a citation marker and a sources list');
    await material.locator('.oc-marker').click();
    check(await material.locator('details.oc-cites').evaluate((d) => d.open) && (await material.locator('.oc-cite-title').innerText()).includes('School A notes'), 'clicking the marker opens the verified source (title)');
    check((await material.locator('.oc-cite-meta').innerText()).includes('version 1'), 'with its version and pages');
    await shot(page, '03-student-en-dark-desktop-answer-citation');

    const policy = await ask(page, Q.policy);
    check((await policy.locator('.oc-bubble').innerText()).includes('could not find'), 'staff-only policy: a student is told nothing was found');

    // Safe rendering: raw HTML in the model's reply must appear as text, never as elements, and must not run.
    const html = await ask(page, Q.global + ' H.T.M.L.W.O.R.D');
    check((await html.locator('.oc-bubble').innerText()).includes('<img src=x onerror=alert(1)>') && await page.locator('#oc-messages img, #oc-messages b').count() === 0, 'HTML in an answer is shown as plain text (no element is created)');

    // Duplicate submission and Stop.
    let posts = 0;
    page.on('request', (request) => { if (request.method() === 'POST' && request.url().endsWith('/ai/chat/messages')) posts++; });
    await page.fill('#oc-input', Q.global + ' S.L.O.W.W.O.R.D');
    await page.press('#oc-input', 'Enter');
    await page.waitForSelector('#oc-stop:not([hidden])');
    await page.fill('#oc-input', 'second message');
    await page.press('#oc-input', 'Enter');
    check(await page.locator('#oc-send').isHidden() && posts === 1, 'while an answer is pending the Send button is replaced by Stop and a second submission sends nothing');
    await shot(page, '04-student-en-dark-desktop-pending-stop');
    await page.click('#oc-stop');
    await page.waitForSelector('.oc-note');
    check((await page.locator('.oc-note').last().innerText()).includes('stopped') && await page.locator('#oc-stop').isHidden(), 'Stop cancels the request and the widget is ready again');

    const down = await ask(page, Q.global + ' F.A.I.L.D.O.W.N');
    check((await down.innerText()).includes('not available') && await down.locator('.oc-retry').count() === 1, 'a provider failure shows a friendly message with a Try again button');
    await shot(page, '05-student-en-dark-desktop-error');

    // Minimize, close, reopen, navigate: the conversation is kept.
    const userCount = await page.locator('#oc-messages .oc-msg.user').count();
    await page.click('[data-oc="minimize"]');
    check(await page.locator('#oc-root, #orbit-chat').first().getAttribute('data-state') === 'minimized' && await page.locator('#oc-messages').isHidden(), 'minimize shrinks the widget to its header bar');
    await shot(page, '06-student-en-dark-desktop-minimized');
    const minimized = await page.locator('#oc-panel').boundingBox();
    check(minimized.height < 80, 'the minimized bar is small, so the workspace stays usable (height ' + Math.round(minimized.height) + 'px)');
    await shot(page, '06-student-en-dark-desktop-minimized');
    await page.click('[data-oc="minimize"]');
    check(await page.locator('#orbit-chat').getAttribute('data-state') === 'open' && await page.locator('#oc-messages .oc-msg.user').count() === userCount, 'restoring brings back the whole conversation');
    await page.click('[data-oc="close"]');
    check(await page.locator('#oc-panel').isHidden() && await page.locator('#oc-launcher').isVisible() && await page.evaluate(() => document.activeElement?.id) === 'oc-launcher', 'close returns to the launcher and gives it focus');
    await page.click('#oc-launcher');
    check(await page.locator('#oc-messages .oc-msg.user').count() === userCount, 'reopening shows the same conversation');
    await page.goto(PAGES.student);
    await page.waitForSelector('#oc-messages .oc-msg.user');
    // The message that was stopped (cancelled) leaves no trace on the server, so it is the one bubble that does not come back.
    check(await page.locator('#orbit-chat').getAttribute('data-state') === 'open' && await page.locator('#oc-messages .oc-msg.user').count() === userCount - 1, 'after navigating to another page the widget is still open and the server returns the conversation (except the stopped message)');
    await page.focus('#oc-input');
    await page.keyboard.press('Escape');
    check(await page.locator('#oc-panel').isHidden(), 'Escape (with the focus inside the widget) closes the panel');
    await page.click('#oc-launcher');
    await page.click('[data-oc="new"]');
    check(await page.locator('#oc-messages .oc-msg.user').count() === 0 && await page.locator('.oc-chip').count() === 3, 'New conversation clears the screen and shows the greeting and suggestions again');
    check(problems.length === 0, 'no console errors, script errors or unexpected dialogs' + (problems.length ? ': ' + problems.join(' | ') : ''));

    // Ownership across accounts in the SAME browser tab: the next person must not see the previous conversation.
    await ask(page, Q.material);
    await page.click('[data-oc="close"]');
    await page.click('#orbit-logout');
    await page.waitForURL(/login|\/$/);
    await signIn(page, 'teacher', 'en');
    await page.goto(PAGES.teacher);
    await page.waitForSelector('#oc-launcher');
    await openPanel(page);
    await page.waitForTimeout(800);
    check(await page.locator('#oc-messages .oc-msg.user').count() === 0 && (await page.locator('#oc-messages .oc-bubble').first().innerText()).startsWith('Welcome'), 'signing in as someone else in the same tab shows none of the previous person\'s conversation');
    await context.close();

    console.log('\n== Student, Arabic, light, mobile 390x844 ==');
    ({ context, page, problems } = await open(browser, { role: 'student', locale: 'ar', theme: 'light', width: 390, height: 844 }));
    const l = await page.locator('#oc-launcher').boundingBox();
    check(l.x < 80 && l.y + l.height > 844 - 40, 'in Arabic (RTL) the launcher floats in the bottom-LEFT corner');
    await shot(page, '07-student-ar-light-mobile-launcher');
    await openPanel(page);
    check(await page.locator('html').getAttribute('dir') === 'rtl' && (await page.locator('#oc-messages .oc-bubble').first().innerText()).includes('مرحبًا بك في أوربت'), 'the Arabic greeting is shown right-to-left');
    const sheet = await page.locator('#oc-panel').boundingBox();
    check(sheet.x >= 0 && sheet.x + sheet.width <= 390 && sheet.height <= 844 && sheet.height > 400, 'on a phone the panel is a sheet that fits the screen');
    check(await noSideScroll(page), 'no horizontal scrolling on the phone');
    await shot(page, '08-student-ar-light-mobile-open');
    const answer = await ask(page, Q.material);
    check((await answer.locator('.oc-bubble').innerText()).includes('الضغط') && await noSideScroll(page), 'an Arabic answer with a citation renders and still fits');
    await answer.locator('.oc-marker').click();
    await shot(page, '09-student-ar-light-mobile-answer');
    check(problems.length === 0, 'no console errors on mobile' + (problems.length ? ': ' + problems.join(' | ') : ''));
    await context.close();

    console.log('\n== Teacher, English, light, desktop ==');
    ({ context, page, problems } = await open(browser, { role: 'teacher', locale: 'en', theme: 'light', width: 1440, height: 900 }));
    await openPanel(page);
    check((await page.locator('.oc-chip').allInnerTexts()).includes('Where do I find the lesson planner?'), 'the teacher sees teacher suggestions');
    const teacherAnswer = await ask(page, Q.policy);
    check((await teacherAnswer.locator('.oc-cite-title').textContent()).includes('School A attendance policy'), 'a teacher gets the school policy with its citation');
    await shot(page, '10-teacher-en-light-desktop');
    check(problems.length === 0, 'no console errors (teacher)');
    await context.close();

    console.log('\n== School admin, Arabic, dark, desktop ==');
    ({ context, page, problems } = await open(browser, { role: 'manager', locale: 'ar', theme: 'dark', width: 1440, height: 900 }));
    await openPanel(page);
    const managerAnswer = await ask(page, Q.policy);
    check((await managerAnswer.locator('.oc-cite-title').textContent()).includes('School A attendance policy'), 'the school admin gets the school policy');
    const nav = await ask(page, 'أين أدير السنوات الدراسية؟');
    check((await nav.locator('.oc-linkrow a').first().getAttribute('href')) === `/schools/${A}/academic-years`, 'and a link to THEIR school\'s academic years');
    await shot(page, '11-school-admin-ar-dark-desktop');
    check(problems.length === 0, 'no console errors (school admin)');
    await context.close();

    console.log('\n== ORBIT admin, English, dark, desktop ==');
    ({ context, page, problems } = await open(browser, { role: 'admin', locale: 'en', theme: 'dark', width: 1440, height: 900 }));
    await openPanel(page);
    check((await page.locator('.oc-chip').allInnerTexts()).includes('Where do I find AI management?'), 'the ORBIT admin sees administration suggestions');
    const adminSchool = await ask(page, Q.material);
    check((await adminSchool.locator('.oc-bubble').innerText()).includes('could not find') && await adminSchool.locator('.oc-cites').count() === 0, 'the ORBIT admin cannot read a school\'s private material');
    const adminGlobal = await ask(page, Q.global);
    check((await adminGlobal.locator('.oc-cite-title').textContent()).includes('National physics book'), 'but does get global knowledge');
    const adminNav = await ask(page, 'Where do I find AI management?');
    check((await adminNav.locator('.oc-linkrow a').first().getAttribute('href')) === '/admin/ai', 'and a link to AI management');
    await shot(page, '12-orbit-admin-en-dark-desktop');
    check(problems.length === 0, 'no console errors (ORBIT admin)');
    await context.close();

    console.log(`\n${passed} chatbot browser checks passed. Screenshots: ${shots}`);
  } finally {
    await browser.close();
  }
})().catch((error) => { console.error(error.message || error); process.exit(1); });
