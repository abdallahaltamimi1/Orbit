// Uses the same isolated host as ai-jobs-browser.cjs, with video enabled, FFmpeg and an English voice.
// Real video jobs can occupy the single local worker for several minutes.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const { switchView, login, check, go, chooseLesson, queue, row, finished, lesson, problems, posts } = require('./ai-jobs-browser.cjs');

async function verifyVideo(p, name, lang, theme) {
  await p.waitForFunction(() => {
    const player = document.querySelector('.vs-watch video');
    return player.readyState >= 1 && player.textTracks[0]?.cues?.length > 0;
  }, null, { timeout: 20000 });
  const meta = await p.evaluate(async () => {
    const v = document.querySelector('.vs-watch video');
    await v.play();
    v.currentTime = Math.min(2, v.duration / 2);
    return [v.duration, v.videoWidth, v.videoHeight, v.textTracks[0].cues.length];
  });
  console.log(name, meta);
  await p.waitForFunction(() => document.querySelector('.vs-watch video').currentTime > 2.1);
  await p.locator('.vs-watch video').evaluate(v => v.pause());
  await p.locator('[data-captions]').uncheck();
  assert.equal(await p.locator('.vs-watch video').evaluate(v => v.textTracks[0].mode), 'disabled');
  await p.locator('[data-captions]').check();
  await check(p, name + '-player', lang, theme);
  const url = await p.getAttribute('[data-mp4]', 'href');
  const range = await p.request.get(url, { headers: { Range: 'bytes=0-1023' } });
  assert.equal(range.status(), 206);
  assert.equal((await range.body()).length, 1024);
  assert.ok((await (await p.request.get(url + '/captions.vtt')).text()).includes('WEBVTT'));
  for (const selector of ['[data-vtt]', '[data-mp4]']) {
    const download = p.waitForEvent('download');
    await p.click(selector);
    assert.equal(await (await download).failure(), null);
  }
  await p.click('[data-vs-back]');
  await waitForPreview(p);
  await check(p, name + '-return', lang, theme);
}

async function waitForPreview(page) {
  await page.locator('.vs-item').first().scrollIntoViewIfNeeded();
  await page.waitForFunction(() => {
    const video = document.querySelector('.vs-thumb video');
    return video?.readyState >= 2 && !video.seeking;
  });
  await page.evaluate(() => window.scrollTo(0, 0));
}

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const teacher = await login(browser, 'Teacher', 'en', 'light', 1440);
    await go(teacher, '/teacher/lesson-workspace');
    await check(teacher, 'after-workspace', 'en', 'light');
    assert.equal(await teacher.locator('[href="/teacher/ai-studio?studio=video"]').count(), 0, 'video starts inside a saved lesson');
    await go(teacher, '/teacher/ai-studio?studio=video');
    await check(teacher, 'teacher-empty', 'en', 'light');
    await teacher.click('.vs-empty a');
    await chooseLesson(teacher);
    const created = await queue(teacher, () => teacher.click('#tl-submit'));
    await finished(teacher, created);
    await check(teacher, 'after-draft', 'en', 'light');
    await teacher.click('a[href*="studio=video"]');
    const slides = await teacher.request.get(await teacher.getAttribute('[data-slides]', 'href'));
    assert.equal(slides.status(), 200);
    assert.match(slides.headers()['content-type'], /presentationml/);
    await check(teacher, 'teacher-studio', 'en', 'light');
    const teacherURL = teacher.url();
    const video = await queue(teacher, () => teacher.click('[data-video-form] button'));
    await row(teacher, video).locator('progress').waitFor();
    await check(teacher, 'teacher-progress', 'en', 'light');
    await teacher.reload();
    await row(teacher, video).locator('[data-action=cancel]').click();
    await row(teacher, video).locator('[data-action=retry]').waitFor({timeout: 30000});
    await check(teacher, 'teacher-cancel', 'en', 'light');
    await row(teacher, video).locator('[data-action=retry]').click();
    await row(teacher, video).locator('progress').waitFor();
    await go(teacher, '/jobs/jobs.html');
    await row(teacher, video).locator('progress').waitFor();

    const student = await login(browser, 'Student', 'ar', 'dark', 390);
    await go(student, '/student/ai-learning');
    if (await student.locator('[data-sa-open]').count()) {
      await student.click('[data-sa-open]');
      await student.click('[data-sa-node="' + lesson + '"]');
    }
    await student.fill('#sa-topic', 'force mass acceleration');
    await check(student, 'after-student-mobile', 'ar', 'dark');
    await student.click('[data-sa-setup]');
    await student.locator('input[name=lessonLanguage][value=en]').check();
    await check(student, 'after-student-options', 'ar', 'dark');
    const personal = await queue(student, () => student.click('[data-sa-generate]'));
    await row(student, personal).locator('a').waitFor({ timeout: 300000 });
    await check(student, 'after-student-ready', 'ar', 'dark');
    await finished(student, personal);
    await check(student, 'after-student-player', 'ar', 'dark');
    await student.click('.sa-steps a[href*="studio=video"]');
    await check(student, 'student-studio', 'ar', 'dark');
    const studentURL = student.url();
    const sv = await queue(student, () => student.click('[data-video-form] button'));
    await row(student, sv).locator('progress').waitFor();
    await check(student, 'student-progress', 'ar', 'dark');

    await row(teacher, video).locator('a').waitFor({timeout: 240000});
    await row(teacher, video).locator('a').click();
    await teacher.waitForSelector('.vs-watch video:visible');
    await verifyVideo(teacher, 'teacher', 'en', 'light');
    await student.waitForSelector('.vs-item', {timeout: 240000});
    await waitForPreview(student);
    await check(student, 'student-library', 'ar', 'dark');
    await student.click('.vs-item');
    await verifyVideo(student, 'student', 'ar', 'dark');
    assert.equal(posts.filter(path => path === '/ai/jobs').length, 4);
    const studentVideo = await student.getAttribute('[data-mp4]', 'href');
    assert.equal((await teacher.request.get(studentVideo)).status(), 404);
    const mp4 = await teacher.getAttribute('[data-mp4]', 'href');
    assert.equal((await student.request.get(mp4)).status(), 404);
    assert.equal((await student.request.get(mp4 + '/captions.vtt')).status(), 404);
    const layouts = [
      [student, studentURL, 'student-tablet', 'en', 'light', 820],
      [teacher, teacherURL, 'teacher-mobile', 'ar', 'dark', 360],
      [teacher, teacherURL, 'teacher-tablet', 'ar', 'light', 920],
      [student, studentURL, 'student-desktop', 'ar', 'dark', 1440]
    ];
    for (const [p, url, name, lang, theme, width] of layouts) {
      await switchView(p, lang, theme, width);
      await go(p, url);
      await p.locator('.vs-item').first().waitFor();
      await waitForPreview(p);
      await check(p, name, lang, theme);
    }

  } finally {
    console.log('POST', posts, 'Problems', problems);
    await browser.close();
  }
  assert.deepEqual(problems, []);
})().catch(error => { console.error(error); process.exitCode = 1; });
