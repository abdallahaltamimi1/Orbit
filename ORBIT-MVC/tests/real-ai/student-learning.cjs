// Phase 5.2.9: completes real Student AI Learning sessions (Discover > Learn > Practice > Understand > Experiment > Master) with
// the REAL model, through the live pages, for the four learning modes, as a school student and as an independent student.
//   node tests/real-ai/student-learning.cjs <label> [scenarioIdRegex]
// For every scenario it records the page results, the timings and (read from the isolated catalog) the generated explanation,
// practice questions with their expected answers, and the summary, so a reviewer can judge the content afterwards.
const { assert, fs, path, evidence, fixture, sqlLong, login, tokenFrom, tokenOf, save } = require('./common.cjs');

// Four modes x two kinds of student, plus English variants. Topics come from the pilot book's lessons.
const scenarios = [
  { id: 'S01', who: 'studentA', kind: 'school', mode: 'Smart', lang: 'ar', node: 'newton', topic: 'القانون الثاني لنيوتن' },
  { id: 'S02', who: 'studentIndependent', kind: 'independent', mode: 'FromScratch', lang: 'ar', node: 'sigFigs', topic: 'الأرقام المعنوية' },
  { id: 'S03', who: 'studentA', kind: 'school', mode: 'QuickReview', lang: 'ar', node: 'work', topic: 'الشغل والقدرة' },
  { id: 'S04', who: 'studentIndependent', kind: 'independent', mode: 'Examples', lang: 'ar', node: 'machines', topic: 'الرافعة والفائدة الآلية' },
  { id: 'S05', who: 'studentA', kind: 'school', mode: 'Smart', lang: 'en', node: 'forces', topic: 'Air resistance and falling objects' },
  { id: 'S06', who: 'studentIndependent', kind: 'independent', mode: 'Examples', lang: 'en', node: 'newton', topic: "Newton's third law" }
];

const pageText = (html) => html.replace(/<script[\s\S]*?<\/script>/g, ' ').replace(/<style[\s\S]*?<\/style>/g, ' ').replace(/<[^>]+>/g, ' ').replace(/&[a-z#0-9]+;/g, ' ').replace(/\s+/g, ' ').trim();

(async () => {
  const label = process.argv[2];
  assert.ok(label, 'pass a label for the run');
  const filter = new RegExp(process.argv[3] || '.');
  const results = [];
  for (const scenario of scenarios.filter((s) => filter.test(s.id))) {
    const ctx = await login(fixture[scenario.who], scenario.lang);
    const log = { scenario, steps: [], failures: [] };
    const timed = async (name, action) => {
      const started = Date.now();
      const response = await action();
      const step = { name, http: response.status(), ms: Date.now() - started, location: response.headers().location };
      log.steps.push(step);
      console.log(`  ${scenario.id} ${name} ${step.http} ${(step.ms / 1000).toFixed(1)}s ${step.location ?? ''}`);
      return response;
    };
    const { token } = await tokenFrom(ctx, '/student/ai-learning');
    const start = await timed('start', () => ctx.post('/student/ai-learning/start', { maxRedirects: 0, form: { nodeId: fixture.lessons[scenario.node], topic: scenario.topic, mode: scenario.mode, __RequestVerificationToken: token } }));
    const sessionPath = new URL(start.headers().location, 'https://localhost').pathname;
    const sessionId = sessionPath.split('/').pop();
    if (!/^\/student\/ai-learning\/[0-9a-f-]{36}$/.test(sessionPath)) { log.failures.push('start did not create a session: ' + start.headers().location); results.push(log); continue; }
    const post = async (action, form = {}) => {
      const html = await (await ctx.get(sessionPath)).text();
      return timed(action, () => ctx.post(`${sessionPath}/${action}`, { maxRedirects: 0, form: { ...form, __RequestVerificationToken: tokenOf(html) } }));
    };
    const stage = () => sqlLong(`SELECT Stage FROM ai.LearningSessions WHERE Id='${sessionId}'`);

    await post('explain'); log.afterExplain = stage();
    if (log.afterExplain !== 'Learn') { log.failures.push('explain did not reach Learn: ' + log.afterExplain); }
    await post('follow-up', { question: scenario.lang === 'ar' ? 'هل يمكنك إعطائي مثالا بسيطا؟' : 'Can you give me a simple example?' });
    // The model must produce the strict practice format. A malformed answer is a recorded failure; one retry is allowed (what a student would do).
    let practiceAttempts = 0;
    do { practiceAttempts++; await post('practice'); log.afterPractice = stage(); } while (log.afterPractice !== 'Practice' && practiceAttempts < 2);
    log.practiceAttempts = practiceAttempts;
    if (log.afterPractice !== 'Practice') { log.failures.push(`practice generation failed after ${practiceAttempts} attempt(s) (stage ${log.afterPractice})`); }
    else {
      const state = JSON.parse(sqlLong(`SELECT StateJson FROM ai.LearningSessions WHERE Id='${sessionId}'`));
      const first = state.Questions?.[0] ?? state.questions?.[0];
      const second = state.Questions?.[1] ?? state.questions?.[1];
      // A wrong answer first (moves to Understand and asks for a simpler explanation), then the right answers.
      const wrong = first.Kind === 'MC' ? String(first.CorrectAnswer === '1' ? 2 : 1) : 'x';
      await post('answer', { number: first.Number, answer: wrong }); log.afterWrong = stage();
      if (log.afterWrong === 'Understand') await post('simpler');
      await post('answer', { number: first.Number, answer: first.CorrectAnswer });
      // The short-answer question is answered with the model's own expected answer, to see whether the strict comparison accepts it.
      await post('answer', { number: second.Number, answer: second.CorrectAnswer });
      log.afterAnswers = stage();
      await post('experiment'); log.afterExperiment = stage();
      await post('complete'); log.afterComplete = stage();
      if (log.afterComplete !== 'Master') log.failures.push('complete did not reach Master: ' + log.afterComplete);
    }
    const final = await (await ctx.get(sessionPath)).text();
    log.finalPageText = pageText(final).slice(0, 6000);
    log.state = JSON.parse(sqlLong(`SELECT StateJson FROM ai.LearningSessions WHERE Id='${sessionId}'`));
    log.session = sqlLong(`SELECT Stage, Mode, Language, AttemptCount, CorrectCount FROM ai.LearningSessions WHERE Id='${sessionId}'`);
    log.totalSeconds = Math.round(log.steps.reduce((sum, s) => sum + s.ms, 0) / 1000);
    // Persistence: the session is listed on the entry page afterwards (history).
    log.listedInHistory = (await (await ctx.get('/student/ai-learning')).text()).includes(sessionId);
    results.push(log);
    save(`student-${label}-${scenario.id}.json`, log);
    await ctx.dispose();
  }
  save(`student-${label}-summary.json`, results.map((r) => ({ id: r.scenario.id, mode: r.scenario.mode, lang: r.scenario.lang, kind: r.scenario.kind, session: r.session,
    failures: r.failures, practiceAttempts: r.practiceAttempts, totalSeconds: r.totalSeconds, listedInHistory: r.listedInHistory })));
  console.log('done');
})().catch((error) => { console.error(error.message || error); process.exit(1); });
