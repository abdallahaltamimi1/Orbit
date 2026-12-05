// Phase 5.2.9: runs the labelled evaluation questions through the LIVE chatbot endpoint with the real model, as a school student.
//   node tests/real-ai/eval-chat.cjs <label> [idFilterRegex]      e.g. node tests/real-ai/eval-chat.cjs gemma3-4b
// Writes one JSON line per question to <evidence>/raw/eval-<label>.jsonl (so an interrupted run resumes where it stopped).
// Every question starts a NEW conversation so earlier answers cannot help later ones.
const { fs, path, evidence, fixture, login, tokenFrom, homes, chat, ollamaProcesses, sleep } = require('./common.cjs');

(async () => {
  const label = process.argv[2];
  if (!label) throw new Error('pass a label for the run (for example gemma3-4b)');
  const filter = new RegExp(process.argv[3] || '.');
  const dataset = JSON.parse(fs.readFileSync(path.join(__dirname, 'eval-dataset.json'), 'utf8')).items.filter((item) => filter.test(item.id));
  const file = path.join(evidence, 'raw', `eval-${label}.jsonl`);
  const done = new Set(fs.existsSync(file) ? fs.readFileSync(file, 'utf8').split('\n').filter(Boolean).map((line) => JSON.parse(line).id) : []);
  const student = await login(fixture.studentA);
  const { token } = await tokenFrom(student, homes.Student);
  for (const item of dataset) {
    if (done.has(item.id)) continue;
    const before = ollamaProcesses();
    const started = new Date().toISOString();
    const result = await chat(student, token, null, item.q);
    const after = ollamaProcesses();
    const row = { id: item.id, started, ms: result.ms, http: result.status, status: result.body?.status, text: result.body?.text,
      citations: result.body?.citations ?? [], links: result.body?.links ?? [], ollamaMbBefore: before.memoryMb, ollamaMbAfter: after.memoryMb,
      ollamaCpuSeconds: Math.round((after.cpuSeconds - before.cpuSeconds) * 10) / 10 };
    fs.appendFileSync(file, JSON.stringify(row) + '\n');
    console.log(`${item.id} ${row.status} ${(row.ms / 1000).toFixed(1)}s  ${(row.text ?? '').replace(/\s+/g, ' ').slice(0, 90)}`);
    if (result.status === 429) { console.log('rate limited, waiting 30 s'); await sleep(30000); }
  }
  await student.dispose();
})().catch((error) => { console.error(error.message || error); process.exit(1); });
