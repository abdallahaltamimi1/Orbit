// Hosts the legacy school review runner against the exact final-verification catalog.
const { spawn, execFileSync } = require('node:child_process');
const { randomUUID } = require('node:crypto');
const path = require('node:path');
const { request } = require('C:/Users/user/Desktop/MasterPiece/MASTER PIECE/node_modules/playwright');
const root = path.resolve(__dirname, '..');
const database = 'ORBIT_FinalVerification_20261202';
const instance = '(localdb)\\ORBIT_AreaMigration_Test';
const modes = {
  '--account-smoke': 5199,
  '--registration': 5225,
  '--academic-years': 5228, '--classes-sections': 5229, '--student-enrollment': 5230,
  '--teaching': 5231, '--teacher-links': 5232, '--timetables': 5233,
  '--published-timetables': 5234, '--school-channels': 5235,
  '--educational-assignments': 5236, '--phase11-timetables': 5236
};
const mode = process.argv[2];
if (!Object.hasOwn(modes, mode) || process.argv.length !== 3) throw Error('One known school review mode required');
const adminEmail = `final-school-${randomUUID()}@example.test`;
const adminPassword = `FinalAdmin!1${randomUUID()}`;
const env = { ...process.env, ASPNETCORE_ENVIRONMENT: 'AreaMigrationTest', DOTNET_ENVIRONMENT: 'AreaMigrationTest',
  Orbit__DevelopmentDatabase: undefined, Orbit__AreaMigrationTest__Database: database,
  Orbit__AreaMigrationTest__SqlInstance: instance, Orbit__SecurityMail__EnableSmtp: 'false',
  ORBIT_FINAL_ADMIN_EMAIL: adminEmail, ORBIT_FINAL_ADMIN_PASSWORD: adminPassword,
  ORBIT_SMOKE_ADMIN_EMAIL: adminEmail, ORBIT_SMOKE_ADMIN_PASSWORD: adminPassword,
  ORBIT_PLAYWRIGHT: 'C:/Users/user/Desktop/MasterPiece/MASTER PIECE/node_modules/playwright',
  ORBIT_PW: 'C:/Users/user/Desktop/MasterPiece/MASTER PIECE/node_modules/playwright',
  ASPNETCORE_URLS: `https://localhost:${modes[mode]}`, Logging__LogLevel__Default: 'Warning' };
execFileSync('sqlcmd', ['-S', instance, '-d', database, '-E', '-b', '-Q',
  `IF DB_NAME()<>N'${database}' THROW 51000,'Wrong database',1;`], { stdio: 'pipe' });
execFileSync('dotnet', ['run', '--project', 'tests/FinalVerificationAdmin/FinalVerificationAdmin.csproj'],
  { cwd: root, env, stdio: 'pipe' });
async function main() {
  const host = spawn('dotnet', ['bin/Release/net10.0/Orbit.Web.dll'],
    { cwd: path.join(root, 'Orbit.Web'), env, windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] });
  let logs = ''; for (const stream of [host.stdout, host.stderr]) stream.on('data', chunk => logs += chunk);
  try {
    const probe = await request.newContext({ ignoreHTTPSErrors: true });
    for (let i = 0; i < 80; i++) {
      try { if ((await probe.get(`https://localhost:${modes[mode]}/login`, { timeout: 500 })).status() === 200) break; } catch {}
      if (i === 79 || host.exitCode !== null) throw Error('Host failed: ' + logs);
      await new Promise(resolve => setTimeout(resolve, 250));
    }
    await probe.dispose();
    const child = spawn('node', mode === '--registration'
      ? ['tests/school-registration-phase3.cjs'] : mode === '--account-smoke'
        ? ['tests/account-smoke.cjs'] : ['tests/school-review-phase4.cjs', mode],
      { cwd: root, env, windowsHide: true, stdio: ['pipe', 'inherit', 'inherit'] });
    child.stdin.end(adminPassword + '\n');
    const code = await new Promise(resolve => child.on('exit', resolve));
    if (code !== 0) process.exitCode = code || 1;
  } finally { host.kill(); }
}
main().catch(error => { console.error(error); process.exitCode = 1; });
