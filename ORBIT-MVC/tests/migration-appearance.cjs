const assert = require("node:assert/strict");
const { chromium } = require(process.env.ORBIT_PW || "playwright");

async function main() {
  const browser = await chromium.launch({ channel: "msedge" });
  try {
    for (const width of [1440, 768, 390]) {
      for (const theme of ["light", "dark"]) {
        const context = await browser.newContext({ viewport: { width, height: 900 }, reducedMotion: "reduce" });
        await context.addInitScript(theme => {
          localStorage.setItem("orbit.settings.appearance", JSON.stringify(theme));
        }, theme);

        for (const route of process.argv.slice(2)) {
          const results = [];
          const captures = [];
          for (const [label, port] of [["source", 5187], ["mvc", process.env.ORBIT_MVC_PORT]]) {
            const page = await context.newPage();
            const failures = [];
            page.on("pageerror", error => failures.push(error.message));
            page.on("response", response => {
              if (response.url().startsWith("http://127.0.0.1") && response.status() >= 400) {
                failures.push(response.status() + " " + response.url());
              }
            });

            const response = await page.goto("http://127.0.0.1:" + port + route);
            assert.equal(response.status(), 200);
            if (route.startsWith("/palette-preview/")) {
              if (theme === "dark") await page.locator("#mode").click();
              assert.equal(await page.locator("#palette-preview").getAttribute("data-mode"), theme);
              await page.locator("#language").click();
              assert.equal(await page.locator("html").getAttribute("lang"), "en");
              await page.locator("#language").click();
              await page.locator("#sample-form button").click();
              assert.ok(await page.locator("#search-status").textContent());
            }
            if (route.startsWith("/class-details/")) await page.waitForURL("**/lessons/lessons.html");
            if (route.startsWith("/school-login/")) {
              const toggle = page.locator("#passwordToggle");
              await toggle.focus();
              await page.keyboard.press("Enter");
              assert.equal(await page.locator("#password").getAttribute("type"), "text");
              await page.keyboard.press("Enter");
              assert.equal(await page.locator("#password").getAttribute("type"), "password");
              if (label === "mvc") {
                const token = await page.locator("[name=__RequestVerificationToken]").inputValue();
                const url = "http://127.0.0.1:" + port + route;
                assert.equal((await page.request.post(url)).status(), 400);
                assert.equal((await page.request.post(url, { form: { __RequestVerificationToken: token } })).status(), 503);
              }
            }
            if (route.startsWith("/registration/")) {
              const teacher = page.locator('.orbit-role-picker [data-role="teacher"]');
              await teacher.focus();
              await page.keyboard.press("Enter");
              assert.equal(await teacher.getAttribute("aria-pressed"), "true");
              assert.ok(await page.locator("#teacher-fields").isVisible());
              await page.locator('.orbit-role-picker [data-role="school"]').click();
              assert.ok(await page.locator("#school-fields").isVisible());
              assert.ok(await page.locator("#teacher-fields").isHidden());
              await page.locator('.orbit-role-picker [data-role="student"]').click();
              assert.ok(await page.locator("#school-fields").isHidden());
            }
            if (label === "mvc" && /^\/(school-)?registration\//.test(route)) {
              const token = await page.locator("[name=__RequestVerificationToken]").inputValue();
              const url = "http://127.0.0.1:" + port + route;
              assert.equal((await page.request.post(url)).status(), 400);
              assert.equal((await page.request.post(url, { form: { __RequestVerificationToken: token } })).status(), 503);
            }
            const snapshot = await page.evaluate(() => ({
              direction: document.dir || getComputedStyle(document.body).direction,
              title: document.title,
              width: document.documentElement.scrollWidth,
              path: location.pathname,
              background: getComputedStyle(document.body).backgroundColor,
            }));
            assert.deepEqual(failures, []);
            results.push(snapshot);
            captures.push((await page.screenshot({
              animations: "disabled",
              path: process.env.ORBIT_AUDIT_ROOT + "/audit-screenshots/migration-" +
                route.replaceAll("/", "-").slice(1) + "-" + label + "-" + width + "-" + theme + ".png",
            })).toString("base64"));
            await page.close();
          }
          const comparison = await context.newPage();
          const changedPercent = await comparison.evaluate(async captures => {
            const pixels = await Promise.all(captures.map(async capture => {
              const image = new Image();
              image.src = "data:image/png;base64," + capture;
              await image.decode();
              const canvas = document.createElement("canvas");
              canvas.width = image.width;
              canvas.height = image.height;
              const ctx = canvas.getContext("2d");
              ctx.drawImage(image, 0, 0);
              return ctx.getImageData(0, 0, image.width, image.height).data;
            }));
            let changed = 0;
            for (let i = 0; i < pixels[0].length; i += 4) {
              if ([0, 1, 2].some(channel => Math.abs(pixels[0][i + channel] - pixels[1][i + channel]) > 16)) changed++;
            }
            return +(changed * 400 / pixels[0].length).toFixed(2);
          }, captures);
          await comparison.close();
          console.log(width, theme, route, JSON.stringify({ results, changedPercent }));
        }
        await context.close();
      }
    }
  } finally {
    await browser.close();
  }
}

main().catch(error => { console.error(error); process.exitCode = 1; });
