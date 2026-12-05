// Phase 5.2.9: bounded capacity checks with the REAL model on the development laptop. Never more than three fictional users.
//   node tests/real-ai/perf.cjs concurrency   - three people ask at the same moment (the single model slot makes them queue)
//   node tests/real-ai/perf.cjs cancel        - a person gives up while the model is working; the slot must free up quickly
//   node tests/real-ai/perf.cjs failure       - run against a host started with a wrong model address or a 5-second timeout (see report)
const { assert, fixture, login, tokenFrom, homes, chat, ollamaProcesses, save, sql } = require('./common.cjs');

const question = 'ما هي السرعة المتجهة وكيف تختلف عن السرعة القياسية؟';

async function concurrency() {
  const people = [fixture.studentA, fixture.studentA2, fixture.studentB];
  const sessions = await Promise.all(people.map(async (email) => { const ctx = await login(email); return { ctx, token: (await tokenFrom(ctx, homes.Student)).token, email }; }));
  const started = Date.now();
  const results = await Promise.all(sessions.map(async (s) => {
    const r = await chat(s.ctx, s.token, null, question);
    return { user: s.email.split('@')[0], status: r.body?.status, http: r.status, seconds: Math.round(r.ms / 100) / 10, finishedAtSeconds: Math.round((Date.now() - started) / 100) / 10 };
  }));
  const single = await (async () => { const s = sessions[0]; const t = Date.now(); const r = await chat(s.ctx, s.token, null, 'ما هو القانون الثاني لنيوتن؟'); return { status: r.body?.status, seconds: Math.round((Date.now() - t) / 100) / 10 }; })();
  const out = { simultaneous: results, totalSeconds: Math.round((Date.now() - started) / 100) / 10, singleAfterwards: single, memory: ollamaProcesses() };
  console.log(JSON.stringify(out, null, 1));
  save('perf-concurrency.json', out);
  for (const s of sessions) await s.ctx.dispose();
}

async function cancel() {
  const a = await login(fixture.studentA); const aToken = (await tokenFrom(a, homes.Student)).token;
  const b = await login(fixture.studentA2); const bToken = (await tokenFrom(b, homes.Student)).token;
  // 1) The first person asks and gives up after 6 seconds (the model needs far longer).
  const gaveUpAt = Date.now();
  let aborted = false;
  try { await a.post('/ai/chat/messages', { headers: { 'Content-Type': 'application/json', RequestVerificationToken: aToken, 'X-Requested-With': 'XMLHttpRequest' },
    data: { conversationId: null, message: question }, timeout: 6000 }); } catch { aborted = true; }
  // 2) Straight away the second person asks. If cancellation worked, the model slot is free and this does not wait for the first answer.
  const second = await chat(b, bToken, null, 'ما هو القانون الأول لنيوتن؟');
  const out = { clientGaveUp: aborted, secondStatus: second.body?.status, secondSecondsAfterAbort: Math.round((Date.now() - gaveUpAt - 6000) / 100) / 10,
    usage: sql(`SELECT TOP 6 Task, Status, ElapsedMilliseconds FROM ai.UsageLog ORDER BY At DESC`) };
  console.log(JSON.stringify(out, null, 1));
  save('perf-cancel.json', out);
  await a.dispose(); await b.dispose();
}

async function failure() {
  const ctx = await login(fixture.studentA); const { token } = await tokenFrom(ctx, homes.Student);
  const out = [];
  for (const text of ['ما هو القانون الثاني لنيوتن؟', 'Where is my timetable?']) {
    const r = await chat(ctx, token, null, text);
    out.push({ message: text, http: r.status, status: r.body?.status, text: r.body?.text, links: r.body?.links, seconds: Math.round(r.ms / 100) / 10 });
  }
  console.log(JSON.stringify(out, null, 1));
  save(`perf-failure-${process.env.ORBIT_UI_URL?.split(':').pop() ?? 'host'}.json`, out);
  await ctx.dispose();
}

({ concurrency, cancel, failure }[process.argv[2]] ?? (() => { throw new Error('use: concurrency | cancel | failure'); }))().catch((error) => { console.error(error.message || error); process.exit(1); });
