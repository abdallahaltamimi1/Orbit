const assert = require('node:assert/strict');
const { spawn } = require('node:child_process');
const path = require('node:path');
const catalog = require('./isolated-catalog.cjs');
catalog.provision(); // creates the isolated instance and catalog when missing (idempotent)

const root = path.resolve(__dirname, '..');
const port = 5347;
const origin = `http://127.0.0.1:${port}`;
const env = { ...process.env, ASPNETCORE_ENVIRONMENT: 'AreaMigrationTest', DOTNET_ENVIRONMENT: 'AreaMigrationTest',
  Orbit__AreaMigrationTest__Database: 'ORBIT_FinalVerification_20261202',
  Orbit__AreaMigrationTest__SqlInstance: catalog.instance, ASPNETCORE_URLS: origin,
  LOCALAPPDATA: require('node:path').join(require('node:os').tmpdir(), 'orbit-subscription-endpoint-localappdata') };
delete env.Orbit__DevelopmentDatabase;
const host = spawn('dotnet', [path.join('bin', 'Debug', 'net10.0', 'Orbit.Web.dll')], {
  cwd: path.join(root, 'Orbit.Web'), env, stdio: ['ignore', 'pipe', 'pipe']
});
let hostOutput = '';
host.stdout.on('data', chunk => { hostOutput += chunk; });
host.stderr.on('data', chunk => { hostOutput += chunk; });

(async () => {
  try {
    let page;
    for (let attempt = 0; attempt < 40; attempt++) {
      try { page = await fetch(`${origin}/lab/simulations.html`); break; }
      catch { await new Promise(resolve => setTimeout(resolve, 250)); }
    }
    assert.ok(page, `MVC host started: ${hostOutput.slice(0, 3500)}`);
    assert.equal(page.status, 200);
    const html = await page.text();
    const token = html.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)?.[1];
    assert.ok(token, 'simulations page supplies antiforgery token');
    assert.match(html, /mvc-lab-session\.js/, 'simulations page loads server bridge');
    const cookie = page.headers.get('set-cookie')?.split(';')[0];
    assert.ok(cookie, 'antiforgery cookie supplied');

    const missing = await fetch(`${origin}/api/subscriptions/lab-session`, {
      method: 'POST', headers: { Cookie: cookie }, body: new URLSearchParams()
    });
    assert.equal(missing.status, 400, 'missing antiforgery token rejected');

    const free = await fetch(`${origin}/api/subscriptions/lab-session`, {
      method: 'POST', headers: { Cookie: cookie },
      body: new URLSearchParams({ __RequestVerificationToken: token })
    });
    assert.equal(free.status, 200, 'visitor lab remains free');
    assert.deepEqual(await free.json(), { allowed: true, free: true });
    console.log('3 public subscription endpoint checks passed.');
  } finally {
    host.kill();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
