// Freeze verification evidence without copying private source documents into Git.
// Usage: node tests/real-ai/freeze-evidence.cjs <isolated-evidence-directory>
const assert = require('node:assert/strict');
const crypto = require('node:crypto');
const fs = require('node:fs');
const path = require('node:path');

const evidence = process.argv[2];
assert.ok(evidence && path.isAbsolute(evidence), 'pass an absolute isolated evidence directory');
const root = path.resolve(evidence);
assert.ok(fs.existsSync(path.join(root, 'raw', 'eval-gemma3-4b-taskb.jsonl')), 'raw answers are missing');

function hashFile(file) {
  const bytes = fs.readFileSync(file);
  return { bytes: bytes.length, sha256: crypto.createHash('sha256').update(bytes).digest('hex') };
}

function listFiles(folder) {
  if (!fs.existsSync(folder)) return [];
  return fs.readdirSync(folder, { withFileTypes: true }).flatMap((entry) => {
    const full = path.join(folder, entry.name);
    return entry.isDirectory() ? listFiles(full) : [full];
  });
}

const datasetFile = path.join(__dirname, 'eval-dataset.json');
const dataset = JSON.parse(fs.readFileSync(datasetFile, 'utf8')).items;
const answerFile = path.join(root, 'raw', 'eval-gemma3-4b-taskb.jsonl');
const answers = fs.readFileSync(answerFile, 'utf8').trim().split(/\r?\n/).map(JSON.parse);
const labelFile = path.join(root, 'raw', 'taskb-labels-66.json');
const labels = JSON.parse(fs.readFileSync(labelFile, 'utf8'));
const ids = dataset.map((item) => item.id);
assert.equal(new Set(ids).size, ids.length, 'dataset has duplicate IDs');
assert.deepEqual(answers.map((item) => item.id), ids, 'raw answers do not match the dataset');
assert.deepEqual(labels.map((item) => item.id), ids, 'review labels do not match the dataset');

const files = [datasetFile, ...listFiles(path.join(root, 'raw')), ...listFiles(path.join(root, 'originals'))];
const manifest = {
  baseline: '1584563',
  questionCount: ids.length,
  statusCounts: Object.fromEntries([...new Set(answers.map((item) => item.status))].map((status) =>
    [status, answers.filter((item) => item.status === status).length])),
  labelCounts: Object.fromEntries([...new Set(labels.map((item) => item.label))].map((label) =>
    [label, labels.filter((item) => item.label === label).length])),
  files: files.sort().map((file) => ({
    path: path.relative(root, file).replaceAll('\\', '/'),
    ...hashFile(file)
  }))
};
const output = path.join(root, 'phase0-manifest.json');
fs.writeFileSync(output, JSON.stringify(manifest, null, 2) + '\n');
console.log(`Frozen ${manifest.questionCount} questions and ${manifest.files.length} files at ${output}`);
