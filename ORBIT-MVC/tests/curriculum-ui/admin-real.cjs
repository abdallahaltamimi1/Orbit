// Real extraction through the admin UI against the isolated catalog, using the real Ollama model.
const fs = require('node:fs');
const path = require('node:path');
const L = require('./lib.cjs');
const { chromium, base, shots: out, fixture } = L;

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const context = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1366, height: 900 }, locale: 'ar-JO' });
  await context.addCookies([{ name: '.AspNetCore.Culture', value: encodeURIComponent('c=ar|uic=ar'), domain: 'localhost', path: '/' }]);
  const page = await context.newPage();
  page.setDefaultTimeout(30000);
  await page.goto(base + '/login');
  await page.fill('input[name=Email]', fixture.admin);
  await page.fill('input[name=Password]', process.env.ORBIT_UI_PASSWORD);
  await Promise.all([page.waitForNavigation(), page.click('button[type=submit]')]);
  console.log('logged in at', page.url());

  await page.goto(`${base}/admin/ai/sources/${fixture.sourceId}`);
  await page.screenshot({ path: path.join(out, 'a01-source-before-ar.png'), fullPage: true });
  const started = Date.now();
  const again = page.locator('[data-o-open="#extract-again"]');
  if (await again.count()) {
    // An earlier draft exists: run again (replaces the draft) through the confirmation dialog, as an admin would.
    await again.click();
    await page.screenshot({ path: path.join(out, 'a01b-run-again-dialog-ar.png') });
    await page.locator('#extract-again button[type=submit]').click();
  } else {
    await page.locator('form[action="/admin/ai/curriculum/extractions"] button[type=submit]').first().click();
  }
  await page.waitForURL(/\/admin\/ai\/curriculum\/extractions\//, { timeout: 12 * 60 * 1000 });
  console.log('extraction finished in', Math.round((Date.now() - started) / 1000), 's ->', page.url());
  await page.waitForSelector('.cx-unit');
  await page.screenshot({ path: path.join(out, 'a02-review-ar.png'), fullPage: true });
  const data = await page.evaluate(() => document.getElementById('cx-data').textContent);
  fs.writeFileSync(path.join(out, 'real-extraction.json'), data);
  const summary = await page.evaluate(() => document.querySelector('.cx-summary')?.innerText);
  console.log(summary);
  console.log(JSON.stringify(JSON.parse(data), null, 1).slice(0, 6000));
  await browser.close();
})().catch((error) => { console.error('FAILED', error); process.exit(1); });
