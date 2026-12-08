const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');

// axe-core comes from ORBIT_AXE_PATH when set, otherwise from the normal module lookup (npm install axe-core).
const axePath = process.env.ORBIT_AXE_PATH || require.resolve('axe-core/axe.min.js');
// The report is a scratch result, so it goes to the temp folder unless ORBIT_A11Y_REPORT names another file.
const reportPath = process.env.ORBIT_A11Y_REPORT || path.join(require('node:os').tmpdir(), 'orbit-accessibility-results.json');

async function auditAccessibility(browser, baseURL, sessions, schoolId) {
  assert.ok(fs.existsSync(axePath), 'axe-core verification dependency');
  const results = { catalog: 'ORBIT_FinalVerification_20261202', pages: [], failures: [] };
  const seeds = {
    student: ['/student-dashboard/student-dashboard.html', '/lessons/lessons.html', '/channels/channels.html',
      '/notifications/notifications.html', '/student/exam-results', '/account'],
    teacher: ['/teacher-dashboard/teacher-dashboard.html', '/teacher-studio/teacher-studio.html',
      '/lesson-planner', '/lesson-planner/new', '/lesson-planner/templates', '/channel-workspace', '/account'],
    school: ['/school-dashboard/school-dashboard.html', `/schools/${schoolId}/academic-years`,
      `/schools/${schoolId}/exam-grades`, `/schools/${schoolId}/subscription`, '/account'],
    admin: ['/admin', '/admin/users', '/admin/school-reviews', '/admin/subscriptions',
      '/admin/moderation', '/admin/insights/reports', '/admin/audit-logs', '/account']
  };
  for (const [role, api] of Object.entries(sessions)) {
    const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, ignoreHTTPSErrors: true });
    await context.addCookies((await api.storageState()).cookies);
    const queue = seeds[role].map(url => ({ url, depth: 0 }));
    const visited = new Set();
    while (queue.length && visited.size < 65) {
      const { url, depth } = queue.shift();
      const normalized = new URL(url, baseURL);
      if (normalized.origin !== baseURL || visited.has(normalized.pathname + normalized.search) ||
          /\.(?:pdf|csv|json|png|jpe?g|webp|svg|css|js|ttf|woff2?|mp4)$/i.test(normalized.pathname) ||
          /\/resources\/[0-9a-f-]{36}(?:\/|$)/i.test(normalized.pathname) ||
          /\/(?:logout|download)(?:\/|$)/i.test(normalized.pathname)) continue;
      visited.add(normalized.pathname + normalized.search);
      const page = await context.newPage();
      const errors = [];
      page.on('pageerror', error => errors.push(error.message));
      let response;
      try { response = await page.goto(normalized.href, { waitUntil: 'domcontentloaded', timeout: 15000 }); }
      catch (error) { results.failures.push({ role, url, issue: `navigation: ${error.message}` }); await page.close(); continue; }
      const status = response?.status() ?? 0;
      const finalPath = new URL(page.url()).pathname;
      if (status >= 400 || finalPath === '/login' || finalPath === '/access-denied') {
        results.failures.push({ role, url, issue: `HTTP ${status}, redirected to ${finalPath}` });
        await page.close(); continue;
      }
      const record = { role, url: normalized.pathname + normalized.search, status, errors,
        violations: [], focus: [], overflow: [] };
      try {
        await page.addScriptTag({ path: axePath });
        const scan = await page.evaluate(async () => axe.run(document, {
          runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'] }
        }));
        record.violations = scan.violations.map(v => ({ id: v.id, impact: v.impact,
          nodes: v.nodes.map(n => ({ target: n.target, summary: n.failureSummary })).slice(0, 5) }));
        await page.keyboard.press('Tab');
        for (let i = 0; i < 12; i++) {
          record.focus.push(await page.evaluate(() => {
            const element = document.activeElement;
            if (!element || element === document.body) return null;
            const box = element.getBoundingClientRect();
            return { tag: element.tagName, id: element.id, text: (element.getAttribute('aria-label') ||
              element.getAttribute('aria-labelledby') || [...(element.labels || [])].map(x => x.innerText).join(' ') ||
              element.innerText || element.getAttribute('title') || element.value || '').trim().slice(0, 100),
              visible: box.width > 0 && box.height > 0 };
          }));
          await page.keyboard.press('Tab');
        }
        if (record.focus.some(item => item && (!item.visible || !item.text)))
          results.failures.push({ role, url, issue: 'keyboard focus includes hidden or unnamed control' });
        for (const width of [1440, 768, 390]) {
          await page.setViewportSize({ width, height: 850 });
          const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
          record.overflow.push({ width, pixels: overflow });
          if (overflow > 2) results.failures.push({ role, url, issue: `horizontal overflow ${overflow}px at ${width}px` });
        }
        if (depth < 2) {
          const links = await page.locator('nav a[href], main a[href]').evaluateAll(anchors =>
            anchors.map(a => a.getAttribute('href')).filter(Boolean));
          for (const href of links) {
            try {
              const target = new URL(href, page.url());
              if (target.origin === baseURL && !target.hash && !/\.(?:pdf|csv|json|png|jpe?g|webp|svg|mp4)$/i.test(target.pathname) &&
                  !/\/resources\/[0-9a-f-]{36}(?:\/|$)/i.test(target.pathname))
                queue.push({ url: target.pathname + target.search, depth: depth + 1 });
            } catch {}
          }
        }
      } catch (error) { results.failures.push({ role, url, issue: `audit: ${error.message}` }); }
      results.pages.push(record);
      await page.close();
    }
    await context.close();
  }
  fs.writeFileSync(reportPath, JSON.stringify(results, null, 2));
  const violations = results.pages.flatMap(page => page.violations.map(v => ({ role: page.role, url: page.url, ...v })));
  console.log(`ACCESSIBILITY: ${results.pages.length} authenticated pages; ${violations.length} axe violations; ${results.failures.length} navigation/focus/overflow failures. Evidence: ${path.basename(reportPath)}`);
  return results;
}

module.exports = { auditAccessibility };
