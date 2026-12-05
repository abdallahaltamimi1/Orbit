// Uploads the pilot book through the real ORBIT Admin workflow, waits for extraction, chunking and embedding, and approves it.
//   node tests/real-ai/seed-book.cjs "<book.pdf>"
// The book stays outside Git: its authorization is unconfirmed, so it exists only inside the isolated verification catalog.
const { assert, fs, fixture, sql, sleep, tokenFrom, login, save } = require('./common.cjs');

(async () => {
  const pdf = process.argv[2];
  assert.ok(pdf && fs.existsSync(pdf), 'pass the path of the pilot book PDF');
  const admin = await login(fixture.admin);
  const { token } = await tokenFrom(admin, '/admin/ai/sources');
  const started = Date.now();
  const response = await admin.post('/admin/ai/sources', {
    maxRedirects: 0,
    multipart: {
      title: 'Grade 9 Physics, student book, semester 1 (verification copy)', scope: 'Curriculum', curriculumNodeId: fixture.physics1, language: 'ar',
      __RequestVerificationToken: token, file: { name: 'physics9-s1.pdf', mimeType: 'application/pdf', buffer: fs.readFileSync(pdf) }
    }
  });
  assert.equal(response.status(), 302, 'upload -> ' + response.status());
  const sourceId = decodeURIComponent(response.headers().location.split('/').pop());
  console.log('uploaded as source', sourceId);
  for (let i = 0; i < 720; i++) {
    const open = sql(`SELECT COUNT(*) FROM ai.IngestionJobs WHERE Status IN ('Queued','Running')`);
    if (open === '0') break;
    await sleep(2500);
  }
  const seconds = Math.round((Date.now() - started) / 1000);
  const job = sql(`SELECT TOP 1 Status, ISNULL(ErrorMessage,''), ISNULL(Warnings,'') FROM ai.IngestionJobs ORDER BY CreatedAt DESC`);
  const counts = sql(`SELECT COUNT(*), SUM(CASE WHEN Embedding IS NULL THEN 0 ELSE 1 END) FROM ai.KnowledgeChunks WHERE SourceId=N'${sourceId}'`);
  console.log('ingestion job:', job, '| chunks|embedded:', counts, '| seconds:', seconds);
  const approvePage = `/admin/ai/sources/${sourceId}`;
  const { token: approveToken } = await tokenFrom(admin, approvePage);
  const approve = await admin.post(`${approvePage}/versions/1/approve`, { maxRedirects: 0, form: {
    licenseNote: 'Isolated verification copy only; distribution authorization is not confirmed.', __RequestVerificationToken: approveToken } });
  assert.equal(approve.status(), 302, 'approve -> ' + approve.status());
  console.log('approved:', sql(`SELECT ApprovalStatus, IsActive FROM ai.SourceVersions WHERE SourceId=N'${sourceId}'`));
  save('seed-book.json', { sourceId, seconds, job, counts });
  await admin.dispose();
})().catch((error) => { console.error(error.message || error); process.exit(1); });
