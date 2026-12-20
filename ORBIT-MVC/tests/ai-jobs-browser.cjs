// Against an already migrated, scripted Phase527 host only. No catalog reset or account reuse.
// Set ORBIT_JOBS_FIXTURE, ORBIT_JOBS_URL, ORBIT_JOBS_SUBJECT, ORBIT_JOBS_LESSON and ORBIT_AXE_PATH.
const { chromium } = require('playwright');
const { randomUUID } = require('node:crypto');
const assert = require('node:assert/strict');
const env = process.env;
const origin = new URL(env.ORBIT_JOBS_URL);
assert.equal(origin.hostname, 'localhost');
assert.equal(origin.protocol, 'https:');
assert.equal(env.ORBIT_JOBS_FIXTURE, 'ORBIT_Phase527_TeacherAi_20261205');
assert.ok(env.ORBIT_JOBS_SUBJECT && env.ORBIT_JOBS_LESSON && env.ORBIT_AXE_PATH);
const lesson = env.ORBIT_JOBS_LESSON;
const problems = [], posts = [];

async function switchView(page, language, theme, width) {
  await page.context().addCookies([{ name: '.AspNetCore.Culture', value: encodeURIComponent('c=' + language + '|uic=' + language), url: origin.href }]);
  if (page.url() === 'about:blank') {
    await page.context().addInitScript(theme => {
      if (!localStorage.getItem('orbit.settings.appearance')) localStorage.setItem('orbit.settings.appearance', JSON.stringify(theme));
    }, theme);
  } else {
    await page.evaluate(theme => localStorage.setItem('orbit.settings.appearance', JSON.stringify(theme)), theme);
  }
  await page.setViewportSize({ width, height: 900 });
}

async function login(browser, role, language, theme, width) {
  const ctx = await browser.newContext({ baseURL: origin.href, ignoreHTTPSErrors: true });

  async function post(path, values) {
    const response = await ctx.request.get(path);
    assert.equal(response.status(), 200);
    const token = (await response.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)?.[1];
    assert.ok(token);
    const result = await ctx.request.post(path, { form: { ...values, __RequestVerificationToken: token }, maxRedirects: 0 });
    assert.equal(result.status(), 302, path + ' ' + role);
  }
  const account = { Email: 'job-' + randomUUID() + '@example.test', Password: 'Verify!8' + randomUUID() };
  const profile = { ...account, ConfirmPassword: account.Password, Name: 'Verification ' + role, Role: role };
  if (role === 'Teacher') Object.assign(profile, { SubjectId: env.ORBIT_JOBS_SUBJECT, Qualification: 'Test degree', ExperienceYears: '3', TeacherLocation: 'Amman' });
  await post('/register', profile);
  await post('/login', account);
  const page = await ctx.newPage();
  await switchView(page, language, theme, width);
  page.setDefaultTimeout(12000);
  page.on('pageerror', err => problems.push(err.message));
  page.on('request', req => {
    if (req.method() !== 'POST') return;
    const path = new URL(req.url()).pathname;
    posts.push(path);
    if (path === '/ai/jobs' && !req.headers()['idempotency-key']) problems.push('Missing idempotency key');
  });
  page.on('response', resp => {
    if (resp.status() >= 400) problems.push(new URL(resp.url()).pathname + ' ' + resp.status());
  });
  return page;
}

async function check(page, name, lang, theme) {
  const layout = await page.evaluate(() => {
    const root = document.documentElement;
    return [root.lang, root.dir, root.dataset.theme, Math.max(0, root.scrollWidth - root.clientWidth)];
  });
  assert.deepEqual(layout, [lang, lang === 'ar' ? 'rtl' : 'ltr', theme, 0], name);
  await page.addScriptTag({ path: env.ORBIT_AXE_PATH });
  const violations = await page.evaluate(async () => {
    const result = await axe.run({ runOnly: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'] });
    return result.violations.map(v => [v.id, v.nodes.slice(0, 3).map(n => n.target)]);
  });
  console.log(name, layout, JSON.stringify(violations));
  if (violations.length) problems.push(name + ' accessibility');
  if (env.ORBIT_JOBS_SHOTS) await page.screenshot({ path: env.ORBIT_JOBS_SHOTS + '/' + name + '.png', fullPage: true });
}

async function go(page, path) {
  const resp = await page.goto(path);
  assert.equal(resp.status(), 200, path);
  await page.waitForSelector('#ai-jobs', { state: 'attached' });
  for (const note of await page.locator('.aj-price').all()) assert.ok((await note.innerText()).length);
}

async function chooseLesson(page) {
  for (const field of ['subject', 'grade', 'unit', 'lesson']) {
    const selector = '#tl-' + field + '-native';
    const options = await page.locator(selector).evaluate(el => Array.from(el.options, o => o.value));
    await page.selectOption(selector, field === 'lesson' ? lesson : options.find(Boolean), { force: true });
  }
}

async function queue(page, action) {
  const response = page.waitForResponse(r => new URL(r.url()).pathname === '/ai/jobs' && r.request().method() === 'POST');
  await action();
  const result = await response;
  assert.equal(result.status(), 202);
  return (await result.json()).id;
}

const row = (page, id) => page.locator('.aj-row[data-id="' + id + '"]');
async function finished(page, id) {
  const item = row(page, id);
  await item.locator('a, [data-action="retry"]').waitFor({ timeout: 30000 });
  assert.equal(await item.getAttribute('data-status'), 'Completed', await item.innerText());
  const href = await item.locator('a').getAttribute('href');
  await item.locator('a').click();
  await page.waitForURL(url => url.pathname === href);
  return href;
}

// The video suite uses the same guarded Phase527 sign-in, job and accessibility helpers.
module.exports = { switchView, login, check, go, chooseLesson, queue, row, finished, lesson, problems, posts };

if (require.main === module) (async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const teacher = await login(browser, 'Teacher', 'en', 'light', 1440);
    await go(teacher, '/teacher/lessons/prepare');
    await chooseLesson(teacher);
    await check(teacher, 'prepare', 'en', 'light');
    const plan = await queue(teacher, () => teacher.click('#tl-submit'));
    await finished(teacher, plan);
    await check(teacher, 'preparation-draft', 'en', 'light');

    await go(teacher, '/teacher/lessons/create');
    await chooseLesson(teacher);
    await teacher.click('[data-tl-chips="format"] [data-value="pptx"]');
    await check(teacher, 'create', 'en', 'light');
    const created = await queue(teacher, () => teacher.click('#tl-submit'));
    await finished(teacher, created);
    await check(teacher, 'created', 'en', 'light');
    const prepareDraft = teacher.locator('form[data-preparation] button');
    const converted = await queue(teacher, () => prepareDraft.click());
    await finished(teacher, converted);
    await check(teacher, 'converted', 'en', 'light');

    await go(teacher, '/teacher/ai-studio');
    await teacher.click('[data-explorer-open]');
    await teacher.click('[data-node="' + lesson + '"]');
    await teacher.fill('#tai-topic', 'force mass acceleration SLOWWORD');
    await teacher.check('input[name="Workflow"][value="Prepare"]');
    const slow = await queue(teacher, () => teacher.locator('form[data-job] button[type=submit]').evaluate(button => { button.click(); button.click(); }));
    await teacher.locator('[data-status=Running] progress').waitFor();
    await teacher.locator('form[data-job] button[type=submit]').click();
    assert.equal(await row(teacher, slow).count(), 1);
    await check(teacher, 'studio-running', 'en', 'light');
    await go(teacher, '/teacher/lessons');
    await teacher.reload();
    await row(teacher, slow).locator('[data-action=cancel]').click();
    await row(teacher, slow).locator('[data-action=retry]').waitFor();
    assert.equal(await row(teacher, slow).getAttribute('data-status'), 'Cancelled');
    await check(teacher, 'cancelled', 'en', 'light');
    await row(teacher, slow).locator('[data-action=retry]').click();
    await row(teacher, slow).locator('progress').waitFor();
    await go(teacher, '/jobs/jobs.html');
    await row(teacher, slow).locator('progress').waitFor();
    for (const href of ['/teacher-profile/teacher-profile.html', '/jobs/jobs.html', '/applications/applications.html', '/meetings', '/account/teacher-invitations']) {
      assert.equal(await teacher.locator('#orbit-rail a[href="' + href + '"]').count(), 1, href);
      const response = await teacher.request.get(href, { maxRedirects: 0 });
      assert.equal(response.status(), 200, href);
    }
    await check(teacher, 'background', 'en', 'light');
    await finished(teacher, slow);
    await check(teacher, 'studio-result', 'en', 'light');

    await switchView(teacher, 'ar', 'dark', 320);
    await go(teacher, '/teacher/lessons/prepare');
    await chooseLesson(teacher);
    await check(teacher, 'prepare-ar', 'ar', 'dark');
    await go(teacher, '/teacher/ai-studio');
    await check(teacher, 'studio-ar', 'ar', 'dark');

    const student = await login(browser, 'Student', 'ar', 'dark', 390);
    await go(student, '/student/ai-learning');
    if (await student.locator('[data-sa-open]').count()) {
      await student.click('[data-sa-open]');
      await student.click('[data-sa-node="' + lesson + '"]');
    }
    await student.fill('#sa-topic', 'force mass acceleration');
    await check(student, 'student-mobile', 'ar', 'dark');
    await student.click('[data-sa-setup]');
    await student.locator('input[name=lessonLanguage][value=en]').check();
    await check(student, 'student-options', 'ar', 'dark');
    const personal = await queue(student, () => student.click('[data-sa-generate]'));
    await row(student, personal).locator('a').waitFor({ timeout: 20000 });
    await check(student, 'student-ready', 'ar', 'dark');
    await finished(student, personal);
    await check(student, 'student-player', 'ar', 'dark');
    await student.click('[data-sa-focus]');
    assert.equal(await student.locator('#orbit-rail').isVisible(), false);
    await student.setViewportSize({ width: 820, height: 1024 });
    await check(student, 'student-focus', 'ar', 'dark');

    await student.keyboard.press('Escape');
    await student.click('[data-sa-next]');
    await student.locator('[data-sa-scene="1"]:visible').waitFor();
    await student.locator('.sa-citations summary').first().click();
    assert.ok(await student.locator('.sa-citations[open] li').count());
    await switchView(student, 'en', 'light', 1440);
    await student.reload();
    await check(student, 'player-en', 'en', 'light');
    await go(student, '/student/ai-learning');
    if (await student.locator('[data-sa-open]').count()) {
      await student.click('[data-sa-open]');
      await student.click('[data-sa-node="' + lesson + '"]');
    }
    await student.fill('#sa-topic', 'force mass acceleration LESSONFAIL');
    await student.click('[data-sa-setup]');
    const fallback = await queue(student, () => student.click('[data-sa-generate]'));
    await finished(student, fallback);
    await check(student, 'fallback', 'en', 'light');
    const retryFull = await queue(student, () => student.click('form[data-session-id] button'));
    await student.locator('[data-id="' + retryFull + '"][data-status=Failed]').waitFor();
    assert.ok(await row(student, retryFull).locator('[data-action=retry]').isVisible());
    await check(student, 'failed', 'en', 'light');

    assert.equal((await student.request.get('/ai/jobs/' + plan)).status(), 404);
    assert.equal((await teacher.request.get('/ai/jobs/' + personal)).status(), 404);
    const teacherJobs = await (await teacher.request.get('/ai/jobs')).json();
    const studentJobs = await (await student.request.get('/ai/jobs')).json();
    assert.equal(teacherJobs.length, 4);
    assert.equal(studentJobs.length, 3);
    assert.equal(teacherJobs.find(job => job.id === slow).attempt, 2);
    assert.equal(studentJobs.find(job => job.id === personal).outcome, 'LessonReady');
    assert.equal(studentJobs.find(job => job.id === fallback).outcome, 'LessonFallback');
    assert.equal(posts.filter(path => path === '/ai/jobs').length, 7);
    assert.ok(!posts.some(path => /\/(generate|prepare|create|start|lesson)$/.test(path)));
    console.log('Verified duplicate prevention, result ownership and background API usage.');
  } finally {
    console.log('POST', posts, 'Problems', problems);
    await browser.close();
  }
  assert.deepEqual(problems, []);
})().catch(error => { console.error(error); process.exitCode = 1; });
