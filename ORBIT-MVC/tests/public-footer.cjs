// Read-only visitor check. Run against a local ORBIT host with ORBIT_UI_URL and ORBIT_PW.
const assert = require('node:assert/strict');
const { chromium } = require(process.env.ORBIT_PW || 'playwright');
const baseURL = process.env.ORBIT_UI_URL || 'https://localhost:7042';
const paths = ['/', '/contact', '/about', '/pricing', '/features', '/#faq', '/jobs',
  '/lessons', '/lab', '/lab/simulations', '/account/login', '/account/school-login',
  '/account/register', '/account/school-register'];

(async () => {
  const browser = await chromium.launch({ channel: process.env.ORBIT_BROWSER || 'msedge' });
  try {
    for (const lang of ['en', 'ar']) {
      const page = await browser.newPage({ baseURL, ignoreHTTPSErrors: true, reducedMotion: 'reduce' });
      await page.goto('/culture?culture=' + lang + '&returnUrl=/about');
      for (const path of paths) {
        const response = await page.goto(path, { waitUntil: 'domcontentloaded' });
        const label = lang + ' ' + path;
        assert.equal(response.status(), 200, label);
        const html = await response.text();
        assert.equal((html.match(/<footer\b/gi) || []).length, 1, label + ' HTML');
        assert.equal(await page.locator('footer').count(), 1, label + ' DOM');
        assert.doesNotMatch(html, /class="pub-footer/);
        assert.equal(await page.locator('html').getAttribute('dir'), lang === 'ar' ? 'rtl' : 'ltr', label);
        const footer = page.locator('footer#orbit-site-footer');
        await footer.waitFor({ state: 'visible', timeout: 3000 });
        assert.equal(await footer.locator('.orbit-logo.on-dark').count(), 1, label);
        assert.equal(await footer.locator('a[href^="mailto:"],a[href^="https://wa.me/"]').count(), 2, label);
        if (path === '/#faq') assert.equal(await page.locator('#faq').count(), 1, label);
        for (const [width, height] of [[1440, 900], [820, 1024], [375, 812]]) {
          await page.setViewportSize({ width, height });
          await page.evaluate(() => document.fonts.ready);
          await footer.evaluate(el => el.scrollIntoView({ block: 'end', behavior: 'instant' }));
          const issues = await footer.evaluate(async el => {
            await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
            const box = el.getBoundingClientRect();
            const guide = document.querySelector('[data-assistant]')?.getBoundingClientRect();
            const errors = [];
            if (box.left < -1 || box.right > innerWidth + 1 || el.scrollWidth > el.clientWidth + 1) errors.push('overflow');
            for (const item of el.querySelectorAll('a,button,p,h2,.orbit-footer-bottom span')) {
              const rect = item.getBoundingClientRect();
              if (guide?.width && rect.right > guide.left && rect.left < guide.right &&
                  rect.top < guide.bottom && rect.bottom > guide.top) errors.push('covered ' + item.tagName);
            }
            return errors;
          });
          assert.deepEqual(issues, [], label + ' at ' + width);
        }
        console.log('PASS', label);
      }
      await page.close();
    }
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
