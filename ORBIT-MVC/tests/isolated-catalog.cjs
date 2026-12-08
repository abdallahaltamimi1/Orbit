// The one isolated catalog the legacy verification scripts use, and the code that creates it on demand.
// Why: the application's own guard (Data/OrbitAuthentication.cs) accepts the catalog "ORBIT_FinalVerification_20261202" only on the
// LocalDB instance "ORBIT_FunctionalVerification_20261202". Creating both here means no script depends on a database somebody deleted,
// and no script can ever touch ORBIT_Development: the app refuses any other name, and every sql() call checks DB_NAME() first.
const { execFileSync } = require('node:child_process');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');

const database = 'ORBIT_FinalVerification_20261202';
const instance = '(localdb)\\ORBIT_FunctionalVerification_20261202';
const repository = path.resolve(__dirname, '..');

/** The Playwright package: ORBIT_PW (or ORBIT_PLAYWRIGHT_PATH) when set, otherwise the normal module lookup (npm install playwright). */
const playwrightPath = process.env.ORBIT_PW || process.env.ORBIT_PLAYWRIGHT_PATH || process.env.ORBIT_PLAYWRIGHT || 'playwright';

/** Environment that points a host or fixture at the isolated catalog (never at Development). */
function hostEnvironment(extra = {}) {
  const env = { ...process.env, ASPNETCORE_ENVIRONMENT: 'AreaMigrationTest', DOTNET_ENVIRONMENT: 'AreaMigrationTest',
    Orbit__AreaMigrationTest__Database: database, Orbit__AreaMigrationTest__SqlInstance: instance,
    Orbit__SecurityMail__EnableSmtp: 'false', ...extra };
  delete env.Orbit__DevelopmentDatabase;
  return env;
}

/** Creates the LocalDB instance and the catalog when missing, then brings the catalog to the current model (idempotent). */
function provision() {
  const name = instance.replace('(localdb)\\', '');
  const existing = execFileSync('sqllocaldb', ['i'], { encoding: 'utf8' }).split(/\r?\n/).map(line => line.trim());
  if (!existing.includes(name)) execFileSync('sqllocaldb', ['create', name]);
  execFileSync('sqllocaldb', ['start', name]);
  // The files live in a folder owned by this test; leftovers of an older, deleted catalog elsewhere would block creation.
  const dataFolder = path.join(process.env.LOCALAPPDATA || os.tmpdir(), 'ORBIT-verification');
  fs.mkdirSync(dataFolder, { recursive: true });
  execFileSync('sqlcmd', ['-S', instance, '-d', 'master', '-E', '-C', '-I', '-b', '-Q',
    `IF DB_ID(N'${database}') IS NULL CREATE DATABASE [${database}] ON (NAME=N'${database}', FILENAME=N'${path.join(dataFolder, database + '.mdf')}') ` +
    `LOG ON (NAME=N'${database}_log', FILENAME=N'${path.join(dataFolder, database + '_log.ldf')}')`], { encoding: 'utf8' });
  execFileSync('dotnet', ['run', '--project', 'tests/FinalVerificationAdmin/FinalVerificationAdmin.csproj', '-c', 'Release'],
    { cwd: repository, env: hostEnvironment({ ORBIT_FINAL_PROVISION_ONLY: '1' }), encoding: 'utf8' });
  ensureTestSubjects();
}

/** The migrations seed twelve catalog subjects; the legacy school scripts also need Physics (Development gets it from Seed-DevelopmentSubjectCatalog.sql). */
function ensureTestSubjects() {
  const arabic = [...'فيزياء'].map(letter => `NCHAR(${letter.codePointAt(0)})`).join('+');
  execFileSync('sqlcmd', ['-S', instance, '-d', database, '-E', '-C', '-I', '-b', '-Q',
    `IF DB_NAME() <> N'${database}' THROW 51000, 'Wrong database', 1; ` +
    `IF NOT EXISTS (SELECT 1 FROM dbo.SubjectCatalog WHERE NormalizedCode = N'PHYSICS') ` +
    `INSERT dbo.SubjectCatalog (Code, NormalizedCode, NameEn, NameAr) VALUES (N'physics', N'PHYSICS', N'Physics', ${arabic});`], { encoding: 'utf8' });
}

module.exports = { database, instance, repository, playwrightPath, hostEnvironment, provision };
