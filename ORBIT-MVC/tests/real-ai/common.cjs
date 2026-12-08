// Shared helpers for the Phase 5.2.9 real-model verification scripts (tests/real-ai/*.cjs).
// They talk to the live host over HTTPS exactly like a browser does (cookie login, anti-forgery token, JSON chat endpoint),
// against the isolated catalog created by tests/RealAiFixture. Environment: ORBIT_UI_PASSWORD, ORBIT_PW (path of the
// playwright package), ORBIT_UI_URL (default https://localhost:5529), ORBIT_EVIDENCE (folder for raw outputs, outside Git).
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const { request } = require(process.env.ORBIT_PW || 'playwright');

const baseURL = process.env.ORBIT_UI_URL || 'https://localhost:5529';
const evidence = process.env.ORBIT_EVIDENCE || path.join(require('node:os').tmpdir(), 'orbit-real-ai-evidence');
const database = 'ORBIT_Phase529_RealAi_20261205';
const instance = '(localdb)\\ORBIT_Phase529_RealAi_20261205';
const fixture = JSON.parse(fs.readFileSync(path.join(evidence, 'fixture.json'), 'utf8'));

/** Runs one T-SQL statement against the isolated catalog only (it stops if the connection is anywhere else). */
const sql = (statement) => execFileSync('sqlcmd', ['-S', instance, '-E', '-C', '-I', '-b', '-h', '-1', '-W', '-s', '|', '-d', database, '-Q',
  `SET NOCOUNT ON; IF DB_NAME()<>N'${database}' THROW 51000,'Wrong database',1; ` + statement], { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 }).trim();
/** Same as sql() but for long text columns and Arabic: unlimited column width and UTF-8 output. */
const sqlLong = (statement) => execFileSync('sqlcmd', ['-S', instance, '-E', '-C', '-I', '-b', '-h', '-1', '-y', '0', '-f', '65001', '-d', database, '-Q',
  `SET NOCOUNT ON; IF DB_NAME()<>N'${database}' THROW 51000,'Wrong database',1; ` + statement], { encoding: 'utf8', maxBuffer: 256 * 1024 * 1024 }).trim();
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const tokenOf = (html) => html.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)?.[1];

async function tokenFrom(ctx, route) {
  const response = await ctx.get(route);
  assert.equal(response.status(), 200, `page ${route} -> ${response.status()}`);
  const html = await response.text();
  const token = tokenOf(html);
  assert.ok(token, 'no anti-forgery token on ' + route);
  return { token, html };
}

/** Signs in as one fictional account. lang 'ar' (default) or 'en' sets the culture cookie the site uses to choose the interface language. */
async function login(email, lang = 'ar') {
  const cookies = [{ name: '.AspNetCore.Culture', value: encodeURIComponent(`c=${lang}|uic=${lang}`), domain: 'localhost', path: '/', expires: -1, httpOnly: false, secure: false, sameSite: 'Lax' }];
  const ctx = await request.newContext({ baseURL, ignoreHTTPSErrors: true, timeout: 15 * 60 * 1000, storageState: { cookies, origins: [] } });
  const { token } = await tokenFrom(ctx, '/login');
  const response = await ctx.post('/login', { maxRedirects: 0, form: { Email: email, Password: process.env.ORBIT_UI_PASSWORD, __RequestVerificationToken: token } });
  assert.equal(response.status(), 302, 'login ' + email);
  return ctx;
}

// Home page of each role: the floating chatbot widget (and its anti-forgery token) is mounted on every signed-in page.
const homes = {
  Student: '/student-dashboard/student-dashboard.html', Teacher: '/teacher-dashboard/teacher-dashboard.html',
  SchoolAdmin: (schoolId) => `/schools/${schoolId}/subjects`, PlatformAdmin: '/admin'
};

/** One chatbot message as the browser sends it. Returns the HTTP status, the JSON body and the wall-clock milliseconds. */
async function chat(ctx, token, conversationId, message) {
  const started = Date.now();
  const response = await ctx.post('/ai/chat/messages', {
    headers: { 'Content-Type': 'application/json', RequestVerificationToken: token, 'X-Requested-With': 'XMLHttpRequest' },
    data: { conversationId, message }, maxRedirects: 0
  });
  let body = null;
  try { body = await response.json(); } catch { /* not JSON */ }
  return { status: response.status(), body, ms: Date.now() - started };
}

/** Model/process facts from Ollama (loaded models, size, whether they sit in RAM or VRAM). */
function ollamaPs() {
  try { return execFileSync('ollama', ['ps'], { encoding: 'utf8' }).trim(); } catch { return ''; }
}

/** Memory (MB) and cumulative CPU seconds of every Ollama process at this moment. */
function ollamaProcesses() {
  const script = "$p = Get-Process | Where-Object { $_.ProcessName -match 'ollama|llama-server' }; " +
    "($p | Measure-Object WorkingSet64 -Sum).Sum / 1MB; ($p | Measure-Object CPU -Sum).Sum";
  const [memory, cpu] = execFileSync('powershell', ['-NoProfile', '-Command', script], { encoding: 'utf8' }).trim().split(/\s+/).map(Number);
  return { memoryMb: Math.round(memory), cpuSeconds: Math.round(cpu * 10) / 10 };
}

const save = (name, data) => fs.writeFileSync(path.join(evidence, 'raw', name), typeof data === 'string' ? data : JSON.stringify(data, null, 2));

module.exports = { assert, fs, path, request, baseURL, evidence, database, fixture, sql, sqlLong, sleep, tokenOf, tokenFrom, login, homes, chat, ollamaPs, ollamaProcesses, save };
