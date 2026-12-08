const { execFileSync, spawnSync } = require('node:child_process');
const { randomUUID } = require('node:crypto');
const path = require('node:path');
const catalog = require('./isolated-catalog.cjs');
const root = path.resolve(__dirname, '..');
const database = 'ORBIT_FinalVerification_20261202';
const instance = catalog.instance;
catalog.provision(); // creates the isolated instance and catalog when missing (idempotent)
const email = `final-insights-${randomUUID()}@example.test`;
const password = `FinalAdmin!1${randomUUID()}`;
const env = { ...process.env, ASPNETCORE_ENVIRONMENT: 'AreaMigrationTest', DOTNET_ENVIRONMENT: 'AreaMigrationTest',
  Orbit__DevelopmentDatabase: undefined, Orbit__AreaMigrationTest__Database: database,
  Orbit__AreaMigrationTest__SqlInstance: instance, ORBIT_FINAL_ADMIN_EMAIL: email,
  ORBIT_FINAL_ADMIN_PASSWORD: password, ORBIT_INSIGHTS_ADMIN_EMAIL: email,
  ORBIT_INSIGHTS_ADMIN_PASSWORD: password };
execFileSync('sqlcmd', ['-S', instance, '-d', database, '-E', '-b', '-Q',
  `IF DB_NAME()<>N'${database}' THROW 51000,'Wrong database',1;`], { stdio: 'pipe' });
execFileSync('dotnet', ['run', '--project', 'tests/FinalVerificationAdmin/FinalVerificationAdmin.csproj', '-c', 'Release'],
  { cwd: root, env, stdio: 'pipe' });
const result = spawnSync('node', ['tests/admin-insights-readonly.cjs'],
  { cwd: root, env, stdio: 'inherit', windowsHide: true });
if (result.error) throw result.error;
process.exitCode = result.status ?? 1;
