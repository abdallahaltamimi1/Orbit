// The tabs of a channel (wwwroot/shared/channel-feed.js) in a real browser, with a small page of the same shape. No server and no database.
// Usage: node tests/channel-tabs.cjs   (ORBIT_PW names another copy of Playwright)
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require(process.env.ORBIT_PW || 'C:/Users/user/Desktop/MasterPiece/MASTER PIECE/node_modules/playwright');
const script = fs.readFileSync(path.join(__dirname, '../Orbit.Web/wwwroot/shared/channel-feed.js'), 'utf8');
const post = (id, kind) => `<article data-cf-post data-kind="${kind}" id="post-${id}">${kind}</article>`;
// Razor writes data-cf-filter="" on the links of Assignments and Members, exactly as here.
const page = (posts, files) => `<!doctype html><div data-cf-page data-channel-id="1"><nav>
  <a href="/room" aria-current="page" data-cf-filter="all">Posts</a><a href="/room?show=Lesson" data-cf-filter="Lesson">Lessons</a>
  <a href="/assignments" data-cf-filter="">Assignments</a><a href="/room?show=files" data-cf-filter="files">Files</a><a href="/members" data-cf-filter="">Members</a></nav>
  <button data-cf-composer>New post</button><div data-cf-feed><ul data-cf-file-list hidden>${files}</ul><div data-cf-posts>${posts}</div>
  <p data-cf-empty="all" hidden>No posts</p><p data-cf-empty="Lesson" hidden>No lessons</p><p data-cf-empty="files" hidden>No files</p><p data-cf-filter-empty hidden>Not in this unit</p></div></div>
  <script>${script}</script>`;

(async () => {
  const browser = await chromium.launch({ channel: 'msedge' });
  try {
    const tab = await browser.newPage();
    let content = '';
    await tab.route('**/*', (route) => route.fulfill({ contentType: 'text/html', body: new URL(route.request().url()).pathname === '/room' ? content : '<title>other page</title>' }));
    const state = () => tab.evaluate(() => {
      const shown = (selector) => [...document.querySelectorAll(selector)].filter((x) => !x.hidden).map((x) => x.textContent).join(',');
      return [shown('a[aria-current]'), shown('[data-cf-post]'), shown('li'), shown('[data-cf-composer]'), shown('[data-cf-empty], [data-cf-filter-empty]')]
        .map((part, i) => i === 2 && document.querySelector('[data-cf-file-list]').hidden ? '' : part).join(' | ');
    });
    const open = (address) => tab.goto('http://channel.test' + address);

    content = page(post(1, 'Post') + post(2, 'Lesson'), '<li>a.pdf</li>');
    await open('/room');
    assert.equal(await state(), 'Posts | Post |  | New post | ');
    await tab.click('text=Lessons');
    assert.equal(await state(), 'Lessons | Lesson |  |  | ');
    await tab.click('text=Files');
    assert.equal(await state(), 'Files |  | a.pdf |  | ');
    await open('/room?show=files');
    assert.equal(await state(), 'Files |  | a.pdf |  | ', 'an address opens its own tab');
    for (const name of ['Assignments', 'Members']) {
      await open('/room');
      await tab.click('text=' + name);
      await tab.waitForURL('**/' + name.toLowerCase());   // it is a page of its own, not a filter of the posts
    }

    content = page('', '');
    await open('/room');
    assert.equal(await state(), 'Posts |  |  | New post | No posts');
    await tab.click('text=Lessons');
    assert.equal(await state(), 'Lessons |  |  |  | No lessons');
    await tab.click('text=Files');
    assert.equal(await state(), 'Files |  |  |  | No files');
    console.log('Channel tabs checks passed');
  } finally { await browser.close(); }
})().catch((error) => { console.error(error); process.exit(1); });
