// Repeatable browser verification of curriculum extraction, publishing, Create Lesson and My Channels.
//
//   node tests/run-curriculum-ui.cjs [--skip-build] [--only teacher-1,teacher-2]
//
// Every run starts from a NEW isolated catalog: tests/CurriculumExtractionFixture drops and recreates ONLY its own LocalDB catalog
// (ORBIT_Phase527_TeacherAi_20261205), applies the real migrations and copies the real Grade 9 Physics textbook out of ORBIT_Development
// with SELECT statements (Development is never written). Because the catalog is rebuilt, nothing a previous (even aborted) run left behind
// can influence the result, and the checks only look at rows created after they started.
//
// Needs: Microsoft Edge, SQL Server LocalDB, the Playwright package (ORBIT_PW or `npm install playwright`), axe-core (ORBIT_AXE_PATH or
// `npm install axe-core`), and Ollama with the models of appsettings.Development.json for the real extraction step.
const { spawn, spawnSync, execFileSync } = require('node:child_process');
const { randomUUID } = require('node:crypto');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');

const repository = path.resolve(__dirname, '..');
const database = 'ORBIT_Phase527_TeacherAi_20261205';
const instance = ['(localdb)', database].join(String.fromCharCode(92));
const port = process.env.ORBIT_UI_PORT || '5541';
const baseUrl = `https://localhost:${port}`;
const arguments_ = process.argv.slice(2);
const only = (arguments_.find(a => a.startsWith('--only=')) || '').slice(7).split(',').filter(Boolean);
const scripts = ['admin-real', 'teacher-1', 'admin-publish', 'teacher-2', 'channels'].filter(name => !only.length || only.includes(name));

const password = 'Cx!1' + randomUUID();
const work = fs.mkdtempSync(path.join(os.tmpdir(), 'orbit-curriculum-ui-'));
const fixtureFile = path.join(work, 'fixture.json');
const isolated = {
  ASPNETCORE_ENVIRONMENT: 'AreaMigrationTest', DOTNET_ENVIRONMENT: 'AreaMigrationTest',
  Orbit__AreaMigrationTest__Database: database, Orbit__AreaMigrationTest__SqlInstance: instance,
  Orbit__SecurityMail__EnableSmtp: 'false'
};
const baseEnvironment = () => { const env = { ...process.env, ...isolated }; delete env.Orbit__DevelopmentDatabase; return env; };

function run(label, command, args, env, extra = {}) {
  console.log(`\n### ${label}`);
  const result = spawnSync(command, args, { cwd: repository, env, stdio: 'inherit', ...extra });
  if (result.status !== 0) throw new Error(`${label} failed (exit ${result.status}).`);
}

// The host uses a development certificate, so the readiness probe accepts it (this probe only reads the public login page).
const isUp = () => new Promise(resolve => {
  const request = require('node:https').get(`${baseUrl}/login`, { rejectUnauthorized: false, timeout: 1000 }, response => { response.resume(); resolve(response.statusCode === 200); });
  request.on('error', () => resolve(false)); request.on('timeout', () => { request.destroy(); resolve(false); });
});

async function main() {
  if (!arguments_.includes('--skip-build'))
    run('Build (Release)', 'dotnet', ['build', 'Orbit.Web/Orbit.Web.csproj', '-c', 'Release', '--nologo', '-v', 'q'], process.env);
  execFileSync('sqllocaldb', ['start', database]);
  run('Fixture: recreate the isolated catalog and copy the real textbook', 'dotnet',
    ['run', '--project', 'tests/CurriculumExtractionFixture/CurriculumExtractionFixture.csproj', '-c', 'Release'],
    { ...baseEnvironment(), ORBIT_UI_PASSWORD: password, ORBIT_UI_FIXTURE_OUT: fixtureFile, ORBIT_COPY_REAL_BOOK: '1' });

  // The host: scripted verification model for lessons, the local Ollama settings of Development for the extraction step.
  const host = spawn('dotnet', ['bin/Release/net10.0/Orbit.Web.dll'], {
    cwd: path.join(repository, 'Orbit.Web'), windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'],
    env: { ...baseEnvironment(), ASPNETCORE_URLS: baseUrl, Logging__LogLevel__Default: 'Warning',
      Orbit__Ai__Enabled: 'true', Orbit__Ai__Verification__Enabled: 'true', Orbit__Ai__Chat__MessagesPerMinute: '120',
      Orbit__Ai__Ollama__BaseUrl: 'http://localhost:11434', Orbit__Ai__Ollama__ChatModel: 'gemma3:4b', Orbit__Ai__Ollama__EmbeddingModel: 'bge-m3',
      Orbit__Ai__Ollama__NumGpu: '0', Orbit__Ai__Ollama__MaxConcurrentRequests: '1', Orbit__Ai__Ollama__Think: 'false',
      Orbit__Ai__Ollama__ContextTokens: '8192' }
  });
  let logs = ''; for (const stream of [host.stdout, host.stderr]) stream.on('data', chunk => { logs += chunk; });
  let failed = [];
  try {
    for (let n = 0; ; n++) {
      if (await isUp()) break;
      if (n > 150 || host.exitCode !== null) throw new Error('The host did not start: ' + logs.slice(0, 2000));
      await new Promise(resolve => setTimeout(resolve, 200));
    }
    for (const name of scripts) {
      console.log(`\n### ${name}`);
      const result = spawnSync('node', [path.join('tests', 'curriculum-ui', name + '.cjs')], { cwd: repository, stdio: 'inherit',
        env: { ...process.env, ORBIT_UI_URL: baseUrl, ORBIT_UI_PASSWORD: password, ORBIT_FIXTURE: fixtureFile,
          ORBIT_SHOTS: process.env.ORBIT_SHOTS || path.join(work, 'screenshots') } });
      if (result.status !== 0) failed.push(name);
    }
  } finally {
    host.kill();
  }
  console.log(failed.length ? `\nFAILED: ${failed.join(', ')}` : `\nAll ${scripts.length} browser scripts passed.`);
  process.exit(failed.length ? 1 : 0);
}
main().catch(error => { console.error(error); process.exit(1); });
