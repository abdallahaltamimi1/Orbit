// The page companion of the public website (wwwroot/public-site/companion.js) in a real browser.
// Run against an isolated host, never ORBIT_Development: it registers invented students.
//   ORBIT_UI_URL=https://localhost:5583  ORBIT_PW=<playwright folder>  node tests/page-companion.cjs [arabic|english|behaviour|account]
// Optional: ORBIT_SHOTS=<folder> keeps a picture of every page. ORBIT_VACANCY=/jobs?id=<one published vacancy>.
const assert = require('node:assert/strict');
const { randomBytes } = require('node:crypto');
const path = require('node:path');
const { chromium } = require(process.env.ORBIT_PW || 'playwright');
const baseURL = process.env.ORBIT_UI_URL || 'https://localhost:5583';
const shots = process.env.ORBIT_SHOTS;
const pages = ['/', '/features', '/about', '/contact', '/pricing', '/jobs', '/lessons', '/lab', '/lab/simulations',
  '/account/login', '/account/school-login', '/account/register', '/account/school-register',
  ...(process.env.ORBIT_VACANCY ? [process.env.ORBIT_VACANCY] : [])];
const desktop = { width: 1440, height: 900 }, phone = { width: 390, height: 844 };
// ORBIT_SIZES=820x1180,1280x640 checks other window sizes.
const sizes = process.env.ORBIT_SIZES?.split(',').map(size => size.split('x').map(Number)).map(([width, height]) => ({ width, height })) ?? [desktop, phone];
let failures = 0;
const check = (name, ok, detail = '') => { if (!ok) { failures++; console.log('FAIL', name, detail); } else console.log('PASS', name); };

/** Runs jobs side by side, a few at a time, so the computer stays usable. */
async function pool(jobs, size) {
  const queue = [...jobs];
  await Promise.all(Array.from({ length: size }, async () => { while (queue.length) await queue.shift()(); }));
}
async function open(browser, { lang = 'en', viewport = desktop, dark = false, still = false, touch = false } = {}) {
  const context = await browser.newContext({ baseURL, ignoreHTTPSErrors: true, viewport, hasTouch: touch, reducedMotion: still ? 'reduce' : 'no-preference' });
  // Visitors always get the light theme. For the dark check the page guard is replaced by one that keeps dark.
  if (dark) await context.route('**/shared/light-only.js*', route => route.fulfill({ contentType: 'text/javascript',
    body: 'const d=()=>{for(const e of [document.documentElement,document.body])if(e&&e.dataset.theme!=="dark")e.dataset.theme="dark"};d();new MutationObserver(d).observe(document,{subtree:true,attributes:true,attributeFilter:["data-theme"]});addEventListener("DOMContentLoaded",d)' }));
  // The robot in 3D needs a graphics card. Without one it would only slow the check down, so pictures are used here.
  if (!process.env.ORBIT_HEADED) await context.route('**/orbit-ai-guide-3d.js*', route => route.abort());
  await context.request.get('/culture?culture=' + lang + '&returnUrl=/about');
  return context;
}
const card = page => page.locator('.pc-card');
/** Really finished, not only stepped aside for a moment. */
const gone = (page, timeout = 3000) => page.waitForFunction(() => !document.querySelector('.pc').dataset.mode, null, { timeout });
/** On the homepage the companion waits until the opening scene has been passed. */
async function passHero(page) {
  if (new URL(page.url()).pathname !== '/') return;
  await page.evaluate(() => scrollTo({ top: document.getElementById('hero').getBoundingClientRect().bottom - innerHeight * .4, behavior: 'instant' }));
}
/** Scrolls on, like a reader, until the message has found room. Returns the distance, or null. */
async function appear(page) {
  await passHero(page);
  for (let i = 0; i < 14; i++) {
    if (await card(page).waitFor({ state: 'visible', timeout: i ? 900 : 3000 }).then(() => true, () => false)) return page.evaluate(() => Math.round(scrollY));
    const end = await page.evaluate(() => { const y = scrollY; scrollBy({ top: 150, behavior: 'instant' }); return scrollY === y; });
    if (end) return null;
  }
  return null;
}
/** What lies under the robot or the bubble. Written again here on purpose, so the page's own rule is not trusted. */
const covered = page => page.evaluate(() => {
  const own = document.querySelector('.pc'), strip = own.dataset.mode === 'strip', found = [];
  // A strip that is still unfolding shows only the part inside its own edge.
  const inner = document.querySelector('.pc-card').getBoundingClientRect(), edge = own.getBoundingClientRect();
  const box = strip ? new DOMRect(inner.x, inner.y, inner.width, Math.max(0, Math.min(inner.bottom, edge.bottom) - inner.y)) : inner;
  if (!box.width) return found;
  const hit = (r, name) => { if (r.width > 2 && r.height > 2 && r.left < box.right - 1 && r.right > box.left + 1 && r.top < box.bottom - 1 && r.bottom > box.top + 1) found.push(name); };
  const range = document.createRange(), walk = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  for (let n = walk.nextNode(); n; n = walk.nextNode()) {
    const p = n.parentElement;
    if (!n.data.trim() || own.contains(p) || (strip && p.closest('.pub-nav')) || p.offsetWidth === 1 || p.closest('script,style,noscript,template') || !p.checkVisibility({ visibilityProperty: true, opacityProperty: true })) continue;
    range.selectNodeContents(n); for (const r of range.getClientRects()) hit(r, 'text "' + n.data.trim().slice(0, 30) + '"');
  }
  for (const e of document.querySelectorAll('a,button,input,select,textarea,video,iframe,header.pub-nav'))
    // A strip scrolls away below the navbar like the rest of the page.
    if (!own.contains(e) && !(strip && e.closest('.pub-nav')) && e.checkVisibility({ visibilityProperty: true, opacityProperty: true })) hit(e.getBoundingClientRect(), e.tagName + '.' + e.className);
  if (box.left < 0 || box.right > innerWidth + 1) found.push('outside the window');
  if (document.documentElement.scrollWidth > innerWidth + 1) found.push('page wider than the window');
  return [...new Set(found)];
});

async function matrix(browser, languages) {
  const jobs = [], seen = new Map();
  for (const lang of languages) for (const viewport of sizes) for (const dark of [false, true]) {
    const context = await open(browser, { lang, viewport, dark, still: dark, touch: viewport === phone });
    for (const url of pages) jobs.push(async () => {
      const label = [lang, viewport.width, dark ? 'dark' : 'light', url.replace(/[0-9a-f-]{36}/g, '…')].join(' ');
      const page = await context.newPage(), errors = [];
      // Only errors of the companion and the guide count here, not those of other scripts of the page.
      page.on('pageerror', error => { if (/public-site|orbit-ai-guide/.test(error.stack)) errors.push(error.message); });
      const response = await page.goto(url, { waitUntil: 'load' });
      assert.equal(response.status(), 200, label);
      const at = await appear(page);
      const mode = await page.locator('.pc').getAttribute('data-mode');
      await page.waitForTimeout(900);
      const under = at === null ? [] : await covered(page);
      const text = await page.locator('.pc-spoken').textContent();
      if (at !== null) seen.set(lang + viewport.width + dark + url, text);
      if (shots && at !== null) { await page.waitForTimeout(dark ? 0 : 2600); await page.screenshot({ path: path.join(shots, label.replace(/[^\w]+/g, '-') + '.png') }); }
      check(label, at !== null && !under.length && !errors.length && text.length > 20, JSON.stringify({ at, mode, under, errors }));
      if (at !== null) console.log('   ', mode, 'after', at, 'px |', text);
      await page.close();
    });
  }
  await pool(jobs, 5);
  for (const lang of languages) {
    const all = pages.filter(p => p !== '/account/school-login').map(p => seen.get(lang + sizes[0].width + 'false' + p));
    check(lang + ' every page has its own message', new Set(all).size === all.length);
  }
}

async function behaviour(browser) {
  await pool([
    async () => {   // once in a session, for a guest
      const page = await (await open(browser)).newPage();
      await page.goto('/about'); await card(page).waitFor();
      check('guest greeting has no name and asks for none', /^Hello and welcome!/.test(await page.locator('.pc-lead').textContent()) && !await page.locator('.pa-entry').count());
      const typed = await page.evaluate(() => document.querySelector('.pc-untyped').textContent.length);
      check('the text is being typed', typed > 0, typed);
      check('focus is not taken', await page.evaluate(() => document.activeElement === document.body));
      await page.reload(); await page.waitForTimeout(2500);
      check('no repeat after refresh', !await card(page).isVisible());
      await page.goto('/contact'); await card(page).waitFor();
      check('the second page does not greet again', await page.locator('.pc-lead').isHidden());
      await page.goto('/about'); await page.waitForTimeout(2500);
      check('no repeat on a second visit', !await card(page).isVisible());
      await page.goto('/culture?culture=ar&returnUrl=/about'); await page.waitForTimeout(2500);
      check('no repeat after changing the language', !await card(page).isVisible());
    },
    async () => {   // leaves by itself, but not under the pointer
      const page = await (await open(browser)).newPage();
      await page.goto('/pricing'); await card(page).waitFor();
      const start = Date.now();
      await gone(page, 25000);
      const seconds = (Date.now() - start) / 1000;
      check('leaves by itself after a reading time', seconds > 8 && seconds < 20, seconds);
      check('the round button is back', await page.locator('.pa-launcher').isVisible());
      await page.goto('/about'); await card(page).waitFor(); await page.waitForTimeout(800);
      await page.locator('.pc-bubble').hover(); await page.waitForTimeout(17000);
      check('stays while the pointer is on it', await card(page).isVisible());
    },
    async () => {   // by hand, by keyboard, and into the guide
      const page = await (await open(browser)).newPage();
      await page.goto('/about'); await card(page).waitFor(); await page.waitForTimeout(700);
      await page.locator('.pc-close').click(); await gone(page);
      check('close button', await page.evaluate(() => document.activeElement.matches('.pa-launcher')));
      await page.goto('/contact'); await card(page).waitFor(); await page.waitForTimeout(700);
      await page.locator('.pc-more').focus(); await page.keyboard.press('Escape'); await gone(page);
      check('Escape', true);
      await page.goto('/pricing'); await card(page).waitFor(); await page.waitForTimeout(700);
      await page.locator('.pc-more').click();
      check('"Show me more" opens the guide', await page.locator('.pa-panel').isVisible());
      await page.locator('.pa-panel .pa-text').last().click(); // the name can still be skipped
      check('the guide menu works', await page.locator('[data-discover]').isVisible());
      await page.locator('.pa-where').click(); await page.locator('.pa-entry input').fill('Take me to contact'); await page.locator('.pa-entry button').click();
      await page.waitForURL('**/contact', { timeout: 8000 });
      check('typed directions still open a page', true);
      await page.locator('.pa-launcher').click(); await page.locator('[data-tour]').click();
      await page.locator('.pa-actions .pa-primary').click(); await page.waitForURL('**/#features');
      await page.locator('.pa-progress').waitFor();
      check('the tour still works and the companion is silent', !await card(page).isVisible());
      await page.locator('[data-close]').click(); await page.goto('/jobs'); await page.waitForTimeout(2500);
      check('a dismissed guide also silences the pages', !await card(page).isVisible());
    },
    async () => {   // reduced motion
      const page = await (await open(browser, { still: true })).newPage();
      await page.goto('/about'); await card(page).waitFor();
      const state = await page.evaluate(() => ({ rest: document.querySelector('.pc-untyped').textContent.length,
        moving: document.querySelector('.pc').getAnimations({ subtree: true }).length, canvas: document.querySelectorAll('.pc canvas').length }));
      check('reduced motion: whole text at once, nothing moves, no 3D', !state.rest && !state.moving && !state.canvas, JSON.stringify(state));
    },
    ...[['en', desktop], ['ar', desktop], ['en', phone], ['ar', phone]].map(([lang, viewport]) => async () => {   // scrolling under it
      const page = await (await open(browser, { lang, viewport, touch: viewport === phone })).newPage();
      const problems = [];
      for (const url of ['/about', '/pricing']) {
        await page.goto(url); await appear(page);
        for (let i = 0; i < 22; i++) {
          await page.mouse.wheel(0, 110); await page.waitForTimeout(260);
          for (const item of await covered(page)) problems.push(url + ' ' + item);
        }
      }
      check('nothing is covered while scrolling, ' + lang + ' ' + viewport.width, !problems.length, JSON.stringify([...new Set(problems)].slice(0, 6)));
    })
  ], 8);
}

async function account(browser) {
  const password = randomBytes(12).toString('base64url') + 'aA1!';
  await pool([['en', 'Dr. Sara Ahmad', 'Sara'], ['ar', 'عبد الله خالد', 'عبد الله']].map(([lang, full, first]) => async () => {
    const context = await open(browser, { lang });
    const page = await context.newPage(), email = 'companion-' + randomBytes(5).toString('hex') + '@example.test';
    await page.goto('/account/register?role=Student');
    const token = await page.locator('#registration-form input[name=__RequestVerificationToken]').getAttribute('value');
    const send = (url, form) => context.request.post(url, { form: { __RequestVerificationToken: token, ...form } });
    await send('/account/register', { Role: 'Student', Name: full, Email: email, Password: password, ConfirmPassword: password });
    await page.goto('/account/login');
    await page.locator('input[name=Email]').fill(email); await page.locator('input[type=password]').first().fill(password);
    await page.locator('#loginButton').click(); await page.waitForURL(url => !url.pathname.includes('/account/login'), { timeout: 15000 });
    await page.evaluate(() => sessionStorage.clear());
    for (const [index, url] of ['/about', '/features', '/contact'].entries()) {
      await page.goto(url); const at = await appear(page); await page.waitForTimeout(600);
      const lead = (await page.locator('.pc-lead').textContent()).replace(/[\u2068\u2069]/g, '');
      check(lang + ' account name on ' + url, at !== null && lead.includes(first) && !lead.includes('Dr') && !lead.includes(full), lead);
      check(lang + ' nothing covered on ' + url, !(await covered(page)).length, JSON.stringify(await covered(page)));
      if (shots) { await page.waitForTimeout(2500); await page.screenshot({ path: path.join(shots, 'account-' + lang + '-' + index + '.png') }); }
    }
    check(lang + ' the account name is not kept in browser storage', await page.evaluate(name => !JSON.stringify({ ...sessionStorage }).includes(name), first));
    for (const url of ['/pricing', '/jobs']) {
      await page.goto(url);
      check(lang + ' ' + url + ' has one assistant at most for an account', await page.locator('.pa-launcher, #oc-launcher').count() <= 1 && !await page.locator('.pc').count());
    }
  }), 2);
}

(async () => {
  const browser = await chromium.launch({ channel: process.env.ORBIT_BROWSER || 'msedge', headless: !process.env.ORBIT_HEADED });
  try {
    const part = process.argv[2];
    // Each part can run by itself, so several can run at the same time.
    const parts = { arabic: b => matrix(b, ['ar']), english: b => matrix(b, ['en']), behaviour, account };
    for (const run of part ? [parts[part]] : Object.values(parts)) await run(browser);
  } finally { await browser.close(); }
  console.log(failures ? failures + ' failure(s)' : 'All companion checks passed.');
  assert.equal(failures, 0);
})().catch(error => { console.error(error.message); process.exitCode = 1; });
