// Focused Playwright fixture: no application host, accounts, database or remote services.
// ORBIT_PW may point to an existing Playwright installation.
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const { chromium } = require(process.env.ORBIT_PW || "playwright");
const web = path.resolve(__dirname, "../Orbit.Web");
const read = file => fs.readFileSync(path.join(web, file), "utf8");

// Use the actual head tags in order. Simulate Razor's version query so an
// old cached copy at the bare URL cannot accidentally satisfy the test.
function workspaceAssets(file) {
  const tags = read(file).match(/<(?:link|script) [^>]*"\/shared\/(?:orbit-sunrise\.(?:js|css)|culture-sync\.js)"[^>]*>(?:<\/script>)?/g) || [];
  assert.equal(tags.length, 3, file + " needs independent theme assets and the culture script");
  for (const tag of tags) assert.match(tag, /asp-append-version="true"/);
  return tags.join("\n").replace(/\.(js|css)"/g, '.$1?v=test"');
}
const assets = workspaceAssets("Views/Shared/_OrbitLayout.cshtml");
assert.equal(workspaceAssets("Views/Account/_AccountLayout.cshtml"), assets);

async function check(browser, workspace) {
  const page = await browser.newPage({
    viewport: { width: workspace ? 360 : 1200, height: 600 },
    colorScheme: "dark"
  });
  const errors = [];
  page.setDefaultTimeout(3500);
  page.on("pageerror", error => errors.push(error.message));
  const actions = read("Views/Shared/Components/WorkspaceActions/Default.cshtml");
  const landing = read("Views/Public/Landing.cshtml");
  const button = actions.match(/<button type="button" data-orbit-theme-toggle[^]*?<\/button>/)[0]
    .replace(/@L\["([^"]+)"\]/g, "$1");
  // The public landing page now uses the community hero and is always light.
  const hero = read("Views/Shared/PublicSite/_CommunityHero.cshtml").match(/<h1 id="community-title"[^]*?<\/h1>/)[0];
  assert.match(landing, /light-only\.js/);
  const html = `<!doctype html><html lang="${workspace?"ar":"en"}" dir="${workspace?"rtl":"ltr"}">
    <head><base href="/fixture/"><meta name="orbit-culture" content="${workspace?"ar":"en"}">
    ${workspace ? assets : ""}
    <link rel="stylesheet" href="/shared/workspace-shell.css">
    <script>
      localStorage.setItem('orbit.settings.appearance','"auto"');
      window.writes=0;
      const save=Storage.prototype.setItem;
      Storage.prototype.setItem=function(k,v){if(k==='orbit.settings.appearance') writes++;save.call(this,k,v)};
    </script>
    ${workspace?'<script src="/shared/public-appearance.js"></script><script src="/shared/workspace-shell.js"></script>':'<script src="/shared/light-only.js"></script>'}</head>
    <body class="orbit-shell-mounted"><div id="orbit-page" data-orbit-page="${workspace?'role':'hompage'}">
    <header class="${workspace?'orbit-workspace-topbar':'m-nav'}">
    <div class="${workspace?'orbit-workspace-actions':'m-nav__inner'}">${workspace?button:hero}</div></header>
    </div></body></html>`;

  const files = ["shared/public-appearance.js","shared/workspace-shell.js","shared/workspace-shell.css",
    "shared/orbit-tokens.css","shared/culture-sync.js","shared/orbit-sunrise.css","shared/orbit-sunrise.js",
    "shared/light-only.js","shared/orbit-brand.css","shared/orbit-personality.css",
    "shared/orbit-personality.js","shared/orbit-personality-ui.js"];
  await page.route("**/*",route=>{
    const url = new URL(route.request().url());
    if (url.pathname === "/") return route.fulfill({contentType:"text/html",body:html});
    const file = url.pathname.slice(1);
    if (workspace && /\/(orbit-sunrise\.(css|js)|culture-sync\.js)$/.test(url.pathname) && !url.search) {
      errors.push("Unversioned asset " + file);
      return route.fulfill({status:200, body:""});
    }
    if (files.includes(file)) return route.fulfill({path:path.join(web,"wwwroot",file)});
    return route.abort();
  });
  await page.goto("http://localhost/");
  if (!workspace) {
    await page.addScriptTag({url:"/shared/culture-sync.js"});
    await page.waitForSelector("#community-title .op-line[data-event=welcome]");
    await page.waitForFunction(()=>window.OrbitSunriseMounted);
    assert.equal(await page.locator(".orbit-sunrise").count(),0);
    assert.equal(await page.locator("html").getAttribute("data-theme"),"light");
    assert.equal(await page.evaluate(()=>writes),0);
    assert.deepEqual(errors,[]);
    console.log("PASS public LTR, light-only, saved preference preserved");
    await page.close();
    return;
  }
  const target = page.locator("header button").first();
  const original = await target.boundingBox();
  await page.waitForSelector(".orbit-sunrise .dial");
  assert.equal(await page.locator("script[data-orbit-sunrise]").count(),1);
  assert.equal(await page.locator("button[data-orbit-theme-toggle] > svg").isVisible(),false);
  assert.equal(await page.locator("#sun").evaluate(el=>el.getAnimations()[0].effect.getTiming().duration),640);
  assert.equal(await page.locator(".orbit-sunrise").count(),1);
  assert.deepEqual(await target.boundingBox(),original);
  const phase = () => page.locator("#sun").evaluate(el=>el.getAnimations()[0].currentTime);
  assert.equal(await phase(),640);
  assert.equal(await page.evaluate(()=>writes),0);
  await target.click();
  await page.waitForTimeout(240);
  const during = await phase();
  assert(during > 0 && during < 640);
  await page.waitForFunction(()=>document.querySelector(".orbit-sunrise").shadowRoot.querySelector("#sun").getAnimations()[0].currentTime===0);
  assert.equal(await page.evaluate(()=>writes),1);
  await target.press("Space");
  await page.waitForTimeout(240);
  const sunset = await phase();
  assert(sunset > 0 && sunset < 640);
  await page.waitForFunction(()=>document.querySelector(".orbit-sunrise").shadowRoot.querySelector("#sun").getAnimations()[0].currentTime===640);
  assert.equal(await page.evaluate(()=>writes),2);
  assert.equal(await target.getAttribute("aria-pressed"),"true");
  await page.emulateMedia({reducedMotion:"reduce"});
  await target.click();
  assert.equal(await phase(),0);
  assert.equal(await page.evaluate(()=>JSON.parse(localStorage.getItem("orbit.settings.appearance"))),"light");
  assert.deepEqual(await target.boundingBox(),original);
  assert.deepEqual(errors,[]);
  console.log("PASS","workspace RTL",original.width,original.height);
  await page.close();
}
(async()=>{
  const browser=await chromium.launch({channel:process.env.ORBIT_BROWSER});
  try { await check(browser,true); await check(browser,false); }
  finally { await browser.close(); }
})().catch(error=>{console.error(error);process.exitCode=1;});
